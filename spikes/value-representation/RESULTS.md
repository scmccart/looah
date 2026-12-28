# Value representation spike: results

Change: `openspec/changes/archive/2026-12-21-spike-value-representation`. The spike's code was removed once the product had replaced it, and is in history at 1d086ba; this file is what carries forward.

**Machine and runtime.** Intel Core i7-10875H (8 cores, 16 threads), 32 GB, Windows 11 Pro 10.0.26300; .NET SDK 10.0.405, runtime 10.0.16, x64 RyuJIT (x86-64-v3); BenchmarkDotNet 0.15.8. NativeAOT figures come from `bench/Values.AotHarness`, published with `dotnet publish -c Release -r win-x64`.

**How to read the numbers.** Micro-benchmarks use BenchmarkDotNet's ShortRun job (3 iterations), so their error bars are wide: treat differences under ~30% as noise. The workloads use the default (full) job. Rerun everything, from a checkout of 1d086ba, with:

```sh
cd bench/Values.Benchmarks && dotnet run -c Release -- --filter '*'
cd bench/Values.AotHarness && dotnet run -c Release                 # JIT (not tiered up: see AOT)
dotnet publish -c Release -r win-x64 -o out && out/Values.AotHarness  # NativeAOT
```

## Candidates

| Layout | Size | Shape | How the type is found |
| --- | ---: | --- | --- |
| A | 16 B | `{object? Ref; double Num}` | `Ref`: null is nil; shared sentinel objects mark number, true, false, integer |
| B | 24 B | `{LuaType Tag; double Num; object? Ref}` | explicit tag byte |
| C | 16 B | `{object? Ref; ulong Bits}` | scalars NaN-boxed in `Bits`, stored XOR a key so all-zero (`default`) is nil; `Ref` non-null only for references |
| D | 8 B | `object?` | boxed `double` (with a small-integer cache), `bool` and references |

Sizes are asserted by `ValueLayoutTests` (each subclass's `Size` test). All four pass the same shared test class: nil default, number round-trips including -0 and NaN, booleans, references, truthiness, strings compared by content, key equality and hashing (119 tests in all).

## Layouts: micro-benchmarks (JIT, ShortRun, µs per call)

| Benchmark | A | B | C | D |
| --- | ---: | ---: | ---: | ---: |
| Arith (type-checked add) | 16.2 | **9.9** | 12.1 | 38.5 (96 KB alloc) |
| Copy (register move) | 18.9 | 11.9 | **11.6** | 16.0 |
| Dispatch (switch on type) | 20.7 | 24.5 | **20.3** | 24.7 |
| Truthy | **2.4** | 5.4 | 5.2 | 2.5 |
| StoreLoad (array of values) | 13.0 | 8.7 | **7.9** | 32.8 (72 KB alloc) |
| Hashing (as table keys) | 44.8 | 31.6 | **27.9** | 32.6 |

NativeAOT (`Values.AotHarness`, median of 31, µs):

| Benchmark | A | B | C | D |
| --- | ---: | ---: | ---: | ---: |
| Arith | 16.1 | **10.0** | 12.1 | 29.1 (96 KB) |
| Copy | **10.9** | 15.0 | 15.0 | 12.1 |
| Dispatch | 32.5 | **23.6** | 33.4 | 45.6 |
| Truthy | 5.1 | 5.7 | **3.6** | 4.3 |
| StoreLoad | 13.1 | 7.9 | **7.2** | 27.2 (72 KB) |
| Hashing | 67.5 | 68.2 | 65.0 | **59.1** |

**Why A loses stores: the GC write barrier.** A marks a number by storing a sentinel *object* in `Ref`, so every number written into an array or a heap-allocated register file is a reference store and goes through `CORINFO_HELP_ASSIGN_REF`. B and C store a constant null `Ref` for scalars, and the JIT drops the barrier. From `DOTNET_JitDisasm=StoreLoad` (FullOpts):

```
Ops`1[ValueA]:StoreLoad   call CORINFO_HELP_ASSIGN_REF  (x2)
Ops`1[ValueB]:StoreLoad   no barrier
Ops`1[ValueC]:StoreLoad   no barrier
Ops`1[ValueD]:StoreLoad   CORINFO_HELP_NEWSFAST (box) + CORINFO_HELP_ASSIGN_REF + UNBOX
```

A VM's registers live in a heap array, so this cost lands on every arithmetic result. D boxes every non-cached number: it allocates in Arith and StoreLoad and is slowest on arithmetic.

## Strings: micro-benchmarks (JIT, ShortRun, ns per call)

| Benchmark | Latin-1 `string` | UTF-16 `string` | ByteString | Interned | Hybrid |
| --- | ---: | ---: | ---: | ---: | ---: |
| Concat | **11,511** (56 KB) | 14,120 (53 KB) | 25,906 (75 KB) | 39,823 (**0 B**) | 29,294 (108 KB) |
| Hash | 7,595 | 7,572 | 809 | **463** | 1,240 |
| Compare | 3,010 | 3,608 | 4,855 | **1,343** | 6,550 |
| AsKey | 12,678 | 12,778 | 7,143 | **6,116** | 8,154 |
| .NET round trip | 218 | **1.6** | 179 | 219 | 149 |

**Accuracy gate (`LuaStringTests`).** Lua strings are byte strings. Every representation except UTF-16 passes: all 256 byte values round-trip, `#"é" == 2`, embedded `\0` survives, concat and equality are by bytes. UTF-16 `string` fails (`#"é" == 1`); it's in the table only to show what accuracy costs, and is ruled out.

Hash and compare are where the byte representations win: `string.GetHashCode` hashes every char each time (randomised, not cached), while ByteString caches its hash and Interned compares by reference. Interned pays at concat time, because the result has to be looked up in the intern table (by span, through `Dictionary.GetAlternateLookup<ReadOnlySpan<byte>>`, so a hit allocates nothing).

## Synthetic workloads (JIT, full job)

**Layouts.** 200k ops over a 256-register file: 60% type-checked arithmetic, 20% table set/get with number or string keys, 20% string concat into a register.

| Layout | Mean | Median | Gen0/1k ops | Allocated |
| --- | ---: | ---: | ---: | ---: |
| A | 9.67 ms | 9.14 ms | 156 | 1.34 MB |
| B | 9.58 ms | 9.11 ms | 156 | 1.34 MB |
| C | 9.74 ms | 9.26 ms | 156 | 1.34 MB |
| D | 11.90 ms | 11.31 ms | 266 | 2.17 MB |

A, B and C are within noise of each other: `Dictionary`, `Random` and `string.Concat` dominate this workload, so it separates only D (+24% time, +62% allocation). The 1.34 MB is the concatenated strings, the same for every layout. The interpreter-dispatch spike reruns the comparison inside a real dispatch loop.

**Strings.** 100k ops: concat (keeping results ≤ 40 bytes), table set, table get.

| Representation | Mean | Median | Gen0 | Gen1 | Allocated |
| --- | ---: | ---: | ---: | ---: | ---: |
| Latin-1 `string` | 5.87 ms | 5.65 ms | 219 | 23 | 1.75 MB |
| ByteString | 7.00 ms | 6.74 ms | 297 | 31 | 2.38 MB |
| Interned | 6.06 ms | 5.75 ms | **0** | **0** | **23 KB** |
| Hybrid | 7.38 ms | 7.14 ms | 422 | 78 | 3.40 MB |

## GC and memory

- Only D allocates on the value path (boxing): 96 KB per Arith call, 72 KB per StoreLoad call, and +0.8 MB on the synthetic workload. That alone rules it out for game hosts, where gen0 pauses show.
- A, B and C allocate nothing in any micro-benchmark.
- Strings: once warmed up, Interned is allocation-free on a workload that repeats strings (23 KB against 1.75–3.4 MB for the others), with zero gen0 collections against 219–422. Strings that are created once and dropped would grow its table instead; see the recommendation.
- Per-value memory: 16 B for A and C, 24 B for B (+50% for registers, table array parts and upvalues, and four values per cache line against 2.67).

## Lua 5.4 readiness (integer subtype)

`IValueOps` has `FromInt64`/`IsInt64`/`AsInt64`, and `Integer_subtype_fits_for_5_4_readiness` checks every layout's round trip, type tag and equality for edge values (see its `InlineData`).

| Layout | How an integer fits | Size change |
| --- | --- | --- |
| A | `IntTag` sentinel in `Ref`, raw bits in `Num` | none (but the store barrier as for numbers) |
| B | `LuaType.Integer` tag, raw bits in `Num` | none |
| C | `IntTag` sentinel in `Ref`, raw bits in `Bits` (a NaN payload holds 51 bits, not 64) | none; in a 5.4 mode, `IsNumber` would also have to check `Ref`. Integers are created rarely compared with doubles, so the sentinel store costs little; the extra check on every type test is the real cost |
| D | boxed `long` | none (allocates) |

None of the layouts rules 5.4 out, which is what the project needs (5.4 is out of scope but must stay possible).

## AOT

- `dotnet publish -c Release -r win-x64` of `Values.AotHarness` (`PublishAot`, `TreatWarningsAsErrors`) produces **no trim or AOT warnings**.
- The JIT and NativeAOT runs print the same checksum (`-5033221005454702912`), which combines every benchmark's result. String hashes are left out of it because .NET randomises them per process.
- The NativeAOT medians are close to BenchmarkDotNet's tier-1 JIT figures. For example Arith: A 16.1 against 16.2, B 10.0 against 9.9, C 12.1 against 12.1. On the synthetic workload NativeAOT was slightly faster: A 8.64, B 8.19, C 8.36, D 10.51 ms. The ranking is the same: the layout choice doesn't depend on the back end.
- The harness's own JIT run isn't tiered up (5 warm-up calls is too few for tier-1 with OSR), so its JIT column runs about 3× slow and isn't used; BenchmarkDotNet supplies the JIT figures.

## Recommendation

**Value layout: C**, a 16-byte NaN-boxed `{object? Ref; ulong Bits}` with an XOR key so that `default` is nil.

- It matches B's speed on scalar stores, StoreLoad and Copy, and both pay no write barrier (micro tables, disassembly above). A pays a barrier on every number store.
- It is two-thirds of B's size (16 against 24 B), which matters for register files, table array parts and cache use (asserted sizes).
- `default(Value)` is nil, so new arrays and table slots need no initialisation (`Default_is_nil`).
- Keep B as the fallback. It is the simplest and has the fastest arithmetic in both JIT and AOT (Arith 9.9 against 12.1 µs). If the dispatch spike shows C's decode cost in a real loop, B is the swap; the static-abstract `IValueOps` shape makes that a type-argument change in spike code.

**The code shape the VM and compiled tiers should expect** (design D5, from the C disassembly):

- *Type check (number):* `(Bits ^ Key) <= TagBase`, i.e. one `xor` and one unsigned compare with a 64-bit immediate; no memory beyond the value itself.
- *Number load:* `xor` with the key, then `vmovq` to an XMM register.
- *Number store:* canonicalise NaN (`vucomisd` with a rarely taken branch), `xor` with the key, then two plain stores (`Ref` = null, `Bits`), no barrier.
- *Reference load:* read `Ref` (non-null means reference); a `RefTag` in `Bits` keeps `IsNumber` bits-only.
- *Truthiness:* `Bits != 0 && Decoded != FalseTag`.

**String representation: interned byte strings for short strings, plain byte strings for long ones.**

- Bytes are required for accuracy (`LuaStringTests`), which rules out the UTF-16 `string`.
- Latin-1-in-`string` is accurate and fastest at concat, but hashes are uncached and slow (7.6 µs against 0.46 µs), it allocates on the workload, and every .NET boundary crossing would need re-encoding anyway.
- Interning gives reference equality, a cached hash, and a zero-allocation steady state (string workload, 23 KB against 1.75 MB), which is what table keys and field names need.
- Interning every string would let a script grow the table with one-off long strings. Follow Lua 5.2+'s split: intern strings up to about 40 bytes, keep longer ones as uninterned byte strings with a lazily cached hash. Equality then compares by reference for short strings and by length, hash and bytes for long ones. The workload's ≤ 40-byte cut-off was chosen to model this.

**Requirements this puts on the rest of the design:**

- *Tables:* key hashing and equality go through the value (`ValueRules.RefHash`/`RefEquals`). Number keys hash -0 as 0 (`Equality_and_hashing_as_table_keys`). With interned short strings, string-key lookup can compare by reference first. The table-layout spike should measure an array part of 16-byte values.
- *VM:* registers are a `Value[]` (or a span over one) of 16-byte structs passed by `in`/`ref readonly`, never copied through `object`. Arithmetic fast paths test both operands with the bits-only check before falling back to metamethods.
- *Interop:* the generated marshalers' stand-in value should move to layout C. A .NET `string` crossing into Lua costs a UTF-8 encode plus an intern lookup (179–219 ns in `DotNetRoundTrip`); hot paths should pass interned keys that were looked up once (static caches in the generated code, as the marshalers spike does).
