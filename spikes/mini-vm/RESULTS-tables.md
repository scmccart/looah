# Spike results: table layout

Change: `openspec/changes/archive/2026-12-21-spike-table-layout`. Builds on `spikes/mini-vm` (D-017/D-018). Machine: i7-10875H, 32 GB, Windows 11, .NET SDK 10.0.405 / runtime 10.0.16, x64.

**Recommendation:**
- **Layout:** use **layout B**, a Lua-5.1-style array part plus a node array with chained scatter. On time, all three layouts tie within noise on every workload except `binary_trees`, where B is fastest in the full run. B allocates about half as much as the `Dictionary` baseline on hash-heavy and allocation-heavy workloads. It also has the simplest correct `next`: a removed key keeps its node until rehash.
- **Specialisation:** don't specialise the interpreter per layout. A sealed layout reached through a virtual call costs nothing measurable.
- **Metatables:** cache `__index`/`__newindex` (present or absent) on the metatable, and clear the cache on any raw write to a table used as a metatable.
- **Weak tables:** build them on `DependentHandle`.
- **What doesn't help:** none of these is where table time goes. String-key hashing and `Value.Equals` dominate, and the M1 lever there is D-010's interned strings with a precomputed hash.

## What was built

```
spikes/mini-vm/
  src/MiniVm.Runtime/Tables/
    LuaTable.cs      abstract base: raw Get/Set/Length/Next, metatable + metamethod cache, weak mode,
                     Lua 5.1 array-size rule (ComputeArraySize) and unbound border search
    DictTable.cs     layout A: dense array part (count is the border) + Dictionary<Value,Value>,
                     next via a cached enumerator
    NodeTable.cs     layout B: array part sized at rehash + power-of-two node array, Brent's variation,
                     downward free pointer, dead keys kept for next
    OpenTable.cs     layout C: array part sized at rehash + linear probing over {Key, Val, Hash} entries,
                     tombstones reused on the same probe path, load <= 3/4
    WeakStore.cs     __mode k / v / kv on DependentHandle (ephemerons for weak keys)
    TableOps.cs      ITableOps (static abstract) + DictOps/NodeOps/OpenOps/AnyOps structs
  tests/MiniVm.Tables.Tests      111 tests (semantics, conformance per layout, metatable cache,
                                 weak tables, allocations)
  bench/MiniVm.Tables.Benchmarks Layouts, LayoutsFull, MetaCache, WeakTables, TableCompetitors; `check`
  corpus/tables         borders.lua, traversal.lua (+ .expected), metatables.lua (+ .expected), each with a PUC-Rio .puc
  corpus/tables-bench   array, hash_str, hash_num, globals, oop, iterate, binary_trees (+ nbody)
  tools/puc-lua.ps1     builds PUC-Rio Lua 5.1.5 from lua.org source and writes corpus/tables/*.puc
                        (run from anywhere: pwsh spikes/mini-vm/tools/puc-lua.ps1)
```

The layouts live in `MiniVm.Runtime` rather than in a separate `Tables` project, unlike the task list says: the interpreter has to be generic over them, and `Value` lives in the runtime.

**Changes to the mini-vm:**
- **Front end:** it gained method calls (`a:b()`, `function a:b()`, emitting `SELF`) and generic `for` (`TFORLOOP`, native iterators only) for the OOP and iteration workloads. Only the switch interpreter runs them; the stack lowering skips any function that uses them.
- **Stdlib:** it gained `next`, `pairs`, `ipairs`, `rawget`, `rawset`, `rawequal`, `getmetatable`, `assert`, `collectgarbage`, `table.insert` and `table.remove`.
- **Interpreter:** `SwitchInterpreter` gained a fourth type argument, `TOps : struct, ITableOps`. Each layout gets its own instantiation; `AnyOps` goes through virtual calls.
- **Constants:** string constants are interned, so key comparison usually succeeds on reference equality.
- **Hashing:** `Value.GetHashCode` is now well mixed for power-of-two tables. Integer-valued numbers hash by their integer, so `1`, `1.0` and `±0` agree, and strings use a Lua-5.1-style sampled hash instead of .NET's Marvin hash. The earlier code reduced small integers to hashes whose low bits were all zero.
- **Existing tests:** the dispatch suite (145 tests) still passes. `LuaEngine` now defaults to layout B, which the later spikes build on.

## Semantics (the gate, design D2)

Every layout passes all of these (`TableSemanticsTests`, `LayoutConformanceTests`):

| Check | Test |
| --- | --- |
| `#t` is a valid border in 20 cases (holes, constructors with nil, clearing from the end, sparse, mixed, 1000-element) | `Every_border_is_valid` |
| traversal output (assigning and clearing existing keys mid-`pairs`, `next` loops, float/`-0` keys, array↔hash migration, `table.insert`/`remove`, `ipairs`, boolean/table/function keys, churn) equals `traversal.expected` | `Script_output_matches_expected` |
| `metatables.lua` (1- and 2-level `__index` classes, late `__index`, `__newindex` tables, `rawget`/`rawset`, patching a class method) equals `metatables.expected` | same |
| both `.expected` files equal PUC-Rio 5.1.5's output (`.puc`, D-019); they were first built from MoonSharp and hand checks | `Expected_output_matches_PUC_Rio` |
| nil key / NaN key raise `table index is nil` / `table index is NaN`; reading them gives nil | `Nil_and_NaN_keys_raise_and_read_as_nil` |
| `t[3.0]` is `t[3]`, `t[-0]` is `t[0]` | `Integer_valued_floats_and_negative_zero_share_a_slot` |
| `next` with a key not in the table raises `invalid key to 'next'` | `Next_with_a_key_not_in_the_table_raises` |
| a C#-level traversal that sets or clears every key it visits sees each key once | `Traversal_survives_assigning_and_clearing_existing_keys` |
| 20 × 2,000 random set/clear operations on int, fractional and string keys agree with a model dictionary: values, border validity and `next` enumeration, across every resize | `Random_operations_agree_with_a_model` |
| the 10 mini-vm conformance scripts pass on each layout, specialised and through `AnyOps` | `Conformance_script_matches_expected` |
| every table workload gives the same checksum on every layout and on MoonSharp | `Table_benchmarks_give_the_same_checksum_on_every_layout`, `..._match_MoonSharp` |

These checks caught one bug during development: layout A's `next` lost its place when clearing the last array element moved the border below the current key. It now resumes from the border.

**Exact borders.** Lua 5.1 leaves the border of a table with holes unspecified. `Border_agreement_with_the_reference_is_reported` compares each layout's choice with PUC-Rio 5.1.5 (`corpus/tables/borders.puc`):

| Layout | Equal to PUC-Rio 5.1.5 | Differs on |
| --- | --- | --- |
| A Dictionary | 17/20 | `ctor_hole` 2 vs 4, `ctor_first_nil` 0 vs 3, `sparse124` 2 vs 4: A's array part holds only the dense prefix, so constructors with holes are not presized |
| B Node | 20/20 | |
| C Open | 20/20 | |

B and C follow Lua 5.1's own rules: the constructor presizes the array part, and the border is found by binary search in the array, then by unbound search. So `{1, 2, nil, 4}` gives 4, as PUC-Rio 5.1 does. All borders are valid on every layout. (Before the PUC fixtures existed, MoonSharp stood in as the reference; it agreed with A on 15 and with B and C on 12. MoonSharp's table is not a 5.1 table.)

**Fixtures:** `spikes/mini-vm/tools/puc-lua.ps1` downloads lua-5.1.5.tar.gz from lua.org, checks its SHA-256, builds it with MSVC (Visual Studio Build Tools, C++ workload) and writes `corpus/tables/*.puc`. Lua is not needed at test time: the `.puc` files are committed. `spikes/mini-vm/tools/luajit.ps1` records LuaJIT 2.1's output the same way (`*.luajit`). The automated session was not allowed to download and build PUC-Rio, so the fixtures were generated by hand.

## Layouts: performance

**Exploratory pass** (`Layouts`, ShortRun, one op = one `bench()` call). `NodeVirtual` is layout B with the interpreter going through `AnyOps` (virtual calls) instead of its own instantiation.

| Script | Dictionary (A) | Node (B) | Open (C) | NodeVirtual | Allocated per op, A / B / C |
| --- | ---: | ---: | ---: | ---: | --- |
| array | 10.56 ms | 12.01 ms | 10.74 ms | 10.63 ms | 10.5 MB each |
| hash_str | 21.45 ms | 21.26 ms | 20.43 ms | 21.50 ms | 6.77 / 3.28 / 6.56 MB |
| hash_num | 19.39 ms | 20.48 ms | 20.84 ms | 19.85 ms | 6.77 / 3.28 / 6.56 MB |
| globals | 15.71 ms | 12.58 ms | 17.28 ms | 16.31 ms | 0 |
| oop | 49.19 ms | 43.78 ms | 43.93 ms | 39.36 ms | ~1 KB (setup only) |
| iterate | 6.34 ms | 7.52 ms | 6.62 ms | 6.47 ms | 0 |
| binary_trees | 129.4 ms | 108.3 ms | 118.7 ms | 118.8 ms | 132.0 / 83.5 / 83.5 MB |
| nbody | 157.8 ms | 152.1 ms | 159.0 ms | 155.9 ms | ~3 KB (setup only) |

ShortRun's error bars are 5–15% here, so most rows tie. **The deciding run** (`LayoutsFull`, default job) covered the four workloads where the pass hinted at a gap:

| Script | Dictionary (A) | Node (B) | Open (C) |
| --- | ---: | ---: | ---: |
| binary_trees | 139.9 ± 17.6 ms | **120.2 ± 9.1 ms** | 123.5 ± 11.3 ms |
| globals | 15.00 ± 1.34 ms | **13.84 ± 1.08 ms** | 15.28 ± 1.23 ms |
| hash_str | **20.32 ± 2.07 ms** | 21.14 ± 1.85 ms | 20.55 ± 1.83 ms |
| oop | 50.72 ± 5.51 ms | **47.03 ± 4.37 ms** | 49.04 ± 5.47 ms |

**Reading:**
- **Time:** B is best or tied everywhere. The only clear gap is `binary_trees`: about 15% faster than A, which allocates 58% more per small table (a `Value[]` plus a lazily created `Dictionary`, against B's array part alone). Elsewhere the spread is smaller than the noise.
- **Memory:** a B node is 40 bytes (key, value, next); A pays the `Dictionary` overhead (buckets, entries, the object), and C keeps load ≤ 3/4. So on the hash workloads, B allocates 3.28 MB against A's 6.77 MB and C's 6.56 MB.
- **Specialisation:** it buys nothing. `NodeVirtual` matches `Node`, and beats it on `oop` in this pass. A sealed class's virtual `Get` is a well-predicted indirect call next to the hashing and the `Value.Equals` around it. So M1 can keep one interpreter instantiation and a plain table class without a measurable loss.
- **Where the time goes:** mostly not in the layout. Each string-key lookup recomputes the string's hash (a .NET `string` can't cache it) and compares keys through `Value.Equals`. `nbody` is about 150 ms on every layout, against NLua's 56 ms below. The lever is D-010's interned byte strings with a precomputed hash and reference-equality compare, which would turn a field lookup into a load, a mask and a pointer compare. That was not built here; the proposal made the string-key inline cache conditional on interned strings, and the mini-vm still uses .NET strings.

## Metatable fast paths (design D3)

Each table used as a metatable caches its `__index` and `__newindex` values in fields, present or absent, with flag bits saying which are valid. Any raw write to such a table clears the flags. That is simpler than checking for `__`-prefixed keys, and safe for a table that changes from absent to present to changed. The interpreter's `SetTable` fast path does a raw set when the table has no metatable. Otherwise `Ops.NewIndex` consults the cached `__newindex`.

`MetaCache` (ShortRun, `oop`: one- and two-level `__index` method calls plus field writes on instances):

| Layout | Cache off | Cache on | Gain |
| --- | ---: | ---: | ---: |
| Dictionary | 57.18 ms | 45.84 ms | 20% |
| Node | 50.65 ms | 47.59 ms | 6% |
| Open | 54.84 ms | 45.71 ms | 17% |

Without the cache, a method call does an extra string-key hash lookup of `"__index"` per chain level, and an instance field write does one for `"__newindex"`. The cache never allocates, and it is not observable: `MetatableCacheTests` cover adding `__index` after cached misses (from Lua and from the host), `rawset` on a metatable, and `metatables.lua` with the cache on and off, on every layout. `Field_updates_and_method_calls_from_Lua_do_not_allocate` shows method calls and instance writes through the cache allocate 0 bytes.

## Weak tables (design D4)

`WeakStore` holds a weak table's contents once `setmetatable` sees `__mode`:
- **Weak keys (`k`):** a `DependentHandle(key, value)`. It is an ephemeron, so a value that refers to its own key does not keep the key alive (`A_value_referring_to_its_weak_key_does_not_keep_it_alive`).
- **Weak values (`v`):** a `DependentHandle(value, null)`.
- **Both (`kv`):** an entry dies when either side does.
- **What stays strong:** numbers, booleans and strings are values in Lua's rules, so they are never cleared.
- **Clearing:** collected entries read as absent at once; slots are reclaimed at the next rehash.
- **`next`:** a removed entry keeps its key, so `next` resumes after it.
- **Finalizer:** the store has one, which frees its handles.

`WeakTableTests` force a full collection and pass on every layout for `k`, `v`, `kv`, the ephemeron, a Lua script, and removal during traversal. Writing them found one bug: string values in a `kv` table were being stored as the ephemeron's dependent and read back as `true`.

| `WeakTables` (1,000 table keys, ShortRun) | Mean | Ratio | Allocated |
| --- | ---: | ---: | ---: |
| strong get ×1000 | 10.6 µs | 1.00 | 0 |
| weak-key get ×1000 | 22.9 µs | 2.2 | 0 |
| weak-value get ×1000 | 14.8 µs | 1.4 | 0 |
| strong insert ×1000 (new table) | 64.7 µs | 6.1 | 82 KB |
| weak-key insert ×1000 (new table) | 330.3 µs | 31 | 230 KB |

Lookups cost 1.4–2.2× a strong table, because a handle's `Target` is an extra indirection. Inserts cost about 5× strong ones, because each allocates a GC handle; that's acceptable for caches, which is what weak tables are for. Weak mode stays off every hot path: weak tables keep their layout's parts empty, so the interpreter's fast path misses and falls into `Ops`, which checks `Weak`.

**Cycles with .NET objects need nothing special.** A Lua table holding a .NET object that holds the table is collected (`A_cycle_between_a_Lua_table_and_a_dotnet_object_is_collected`): the whole Lua heap is managed. This is an input for the interop type-coverage spike.

**Finding: stale stack slots keep garbage alive.** The interpreter leaves values in thread-stack slots above the live frames: returned frames and spent temporaries. The .NET GC sees the whole `Value[]`. A Lua script that drops the last reference to a weak table's key and calls `collectgarbage()` still found the entry (306 instead of 204 in `Weak_table_works_from_Lua` without its `ClearStaleStack` step). PUC-Rio clears the stack above `top` during collection. M1 must do the equivalent: clear slots on frame return, or clear above the top at a safepoint before `collectgarbage` and periodically. Without it, objects referenced only from dead slots live until those slots are overwritten, which is visible to weak tables and `__gc` (when it lands).

## Competitors

`TableCompetitors` (ShortRun; mini-vm on layout B, `SwitchPacked`; ratio to mini-vm):

| Script | mini-vm | MoonSharp | NLua (native Lua 5.4) | Lua-CSharp |
| --- | ---: | ---: | ---: | ---: |
| array | 9.83 ms | 20.4× | 0.48× | 1.44× |
| hash_str | 19.61 ms | 4.8× | 0.52× | 1.07× |
| hash_num | 23.36 ms | 4.5× | 0.53× | 1.77× |
| globals | 12.56 ms | 4.0× | 0.36× | 1.32× |
| oop | 44.02 ms | 3.9× | 0.46× | 1.52× |
| iterate | 7.31 ms | 5.8× | 0.87× | 1.87× |
| binary_trees | 112.1 ms | 6.4× | 1.59× | 1.96× |
| nbody | 151.7 ms | 5.0× | 0.37× | 1.38× |

- **Managed engines:** mini-vm beats both on every table workload. MoonSharp allocates 86 MB–1.26 GB per op, against mini-vm's 0–83 MB.
- **NLua:** native PUC Lua is still 2–3× faster on field access and globals, which is the string-hashing gap above.
- **`binary_trees`:** mini-vm beats native Lua here (0.63× its time). .NET's gen0 allocator outruns Lua's malloc plus incremental GC for small short-lived tables.

## AOT

The `MiniVm.AotHarness tables` mode runs each table workload on each layout with a Stopwatch. The NativeAOT publish (`dotnet publish -c Release -r win-x64`) reports **no trim or AOT warnings**. The result checksum is `F25F5F8874ED9D11` under both JIT and NativeAOT.

| Script (median ms) | JIT A / B / C | NativeAOT A / B / C |
| --- | --- | --- |
| array | 17.2 / 14.4 / 15.9 | 9.96 / 9.87 / 10.7 |
| hash_str | 22.4 / 37.9 / 23.9 | 22.5 / 21.2 / 19.6 |
| hash_num | 19.9 / 26.6 / 25.4 | 21.5 / 20.8 / 28.1 |
| globals | 17.9 / 15.0 / 15.3 | 23.6 / 19.0 / 17.4 |
| oop | 48.9 / 63.0 / 51.2 | 68.4 / 50.3 / 53.1 |
| iterate | 10.7 / 11.4 / 11.9 | 6.05 / 7.07 / 7.03 |
| binary_trees | 127.8 / 112.3 / 114.1 | 142.9 / 102.1 / 107.3 |
| nbody | 153.7 / 136.7 / 152.2 | 224.9 / 161.1 / 147.4 |

These are single Stopwatch runs (median of 9 after 3 warm-ups). Under the JIT, some cells are still at tier 0 or in OSR, so trust the BenchmarkDotNet tables for ranking. The table shows that every layout runs correctly under AOT, at roughly JIT speed.

## Recommendation for M1

1. **Table layout: B**, a Lua-5.1-style hybrid.
   - An array part sized by the "more than half used" rule at rehash, plus a power-of-two node array with chained scatter, Brent's move-the-intruder and a downward free pointer.
   - Removal leaves dead keys in place until rehash, which makes `next` correct under assignment and clearing without extra machinery.
   - It is the fastest or tied on every workload and allocates about half of A's memory on hash-heavy workloads (`Layouts`, `LayoutsFull`). It picks PUC-Rio 5.1.5's border in all 20 border cases.
2. **One table class, no per-layout interpreter instantiation.** Specialisation measured as zero gain (`NodeVirtual` row).
3. **Metamethod cache.** Cache `__index`/`__newindex` (value or absence) on the metatable, cleared by any raw write to a table that is a metatable (`MetaCache`: 6–20%; `MetatableCacheTests`). Extend the same mechanism to the other metamethods M1 adds (`__eq`, `__len`, arithmetic) as flag bits.
4. **Weak tables:** a separate `DependentHandle` store selected at `setmetatable`, off the hot path (`WeakTables`, `WeakTableTests`).
5. **Requirements on the value type (feeds D-009/D-010):**
   - `GetHashCode` must be well mixed for power-of-two masks, and integer-valued numbers must hash like the integer.
   - String keys need a precomputed hash and reference equality to close the gap to native Lua. The interned byte strings of D-010 must carry their hash.
   - `Value` needs raw access to its bits for the weak store; this spike added `RawBits`/`FromRaw`.
6. **Requirements on generated table views (marshalers spike, D-016):**
   - **Raw access:** views read and write through raw `Get`/`Set` with `Value` keys, and rely on the metatable cache for `__index` views. A generated view's metatable is never written after creation, so its cached `__index` stays valid forever.
   - **Copying marshalers:** these build tables through `NewTable(narr, nhash)` hints, which B uses to presize both parts (the constructor path).
7. **VM obligation found here:** clear dead stack slots (on return, or at a safepoint before collection), or garbage referenced only from them stays alive (`Weak_table_works_from_Lua`).
8. **Still open:**
   - The interned-string field-access path is not built yet; this spike predicts it is the next big gain for `nbody`-style code.
