# Generated marshalers spike: results

Change: `openspec/changes/archive/2026-12-21-spike-generated-marshalers`. The code was removed when M3 replaced it, and is in history at 9bf284a; this file is what carries forward.

**Machine and runtime.** Intel Core i7-10875H (8 cores, 16 threads), 32 GB, Windows 11 Pro 10.0.26300; .NET SDK 10.0.405, runtime 10.0.16, x64 RyuJIT; BenchmarkDotNet 0.15.8, `ShortRun` job (3 iterations) with `MemoryDiagnoser`. ShortRun error bars are wide: differences under ~30% are noise unless the allocation columns differ. Generators compile against Roslyn 5.0.0 (D-011).

```sh
dotnet test --solution Spike.slnx -c Release                          # 114 tests
cd bench/Marshalers.Benchmarks && dotnet run -c Release -- --filter '*'
cd bench/Marshalers.AotSmoke && dotnet run -c Release && dotnet publish -c Release -r win-x64
```

**What was compared.** Every scenario exists three times: hand-written (`src/Samples/HandWritten`, written first), generated (`src/Generators`, from the attributes on `src/Samples`), and reflection (`src/Reflection`, run-time discovery from the same attributes with per-type metadata caching). The same test classes run against all three (`ShapeTests`, `MarshalerTests`, `ObjectTests` and their `HandWritten*`/`Generated*`/`Reflection*` subclasses), so the benchmarks compare implementations that are known to agree.

The substrate is a stand-in (design D2): a 16-byte `LuaValue` shaped like layout A from the value spike, a `LuaTable` with array and hash parts, and the span call convention `int LuaCallback(ReadOnlySpan<LuaValue> args, Span<LuaValue> results)`.

## Table shapes

`[LuaTable]` on a class, struct or positional record generates `ILuaShape<T>` (`static ToLua` / `static TryFromLua(in LuaValue, out T, ref MarshalError)`) that copies between the object and a table. `[LuaTableView]` on a struct with partial properties generates a live view over a table.

Supported and tested (`ShapeTests`): primitives, enums (by number, or by name with `[LuaEnumAsName]`), nullable value and reference types, nested shapes, arrays, `List<T>`, `Dictionary<string, T>`, `required` and `init` members, positional-record constructors, naming policies (assembly or per type) with `[LuaName]` overrides, and the unknown-keys policies (ignore, error, or capture into a `[LuaExtra] LuaTable`). Failures report a key path (`Inventory[2].Count: expected number, got string`) built only on the failure path; success passes `ref MarshalError` and never touches it.

| PlayerConfig (11 members, 3 items) | Mean | Allocated |
| --- | ---: | ---: |
| ToLua, hand-written | 646 ns | 2,448 B |
| ToLua, generated | 710 ns | 2,448 B |
| ToLua, reflection | 14,167 ns | 3,304 B |
| FromLua, hand-written | 495 ns | 664 B |
| FromLua, generated | 560 ns | 664 B |
| FromLua, reflection | 15,357 ns | 2,560 B |

Generated matches hand-written: same allocations to the byte, time within noise. Reflection is 22–28× slower and allocates more (boxing, argument arrays).

**Copy or view.**

| Read | Mean | Allocated |
| --- | ---: | ---: |
| One field, copy whole shape | 512 ns | 664 B |
| One field, generated view | 15 ns | 0 |
| One field, hand-written view | 15 ns | 0 |
| One field, reflection view | 198 ns | 24 B |
| Six fields (incl. nested), generated view | 110 ns | 0 |
| Six fields, hand-written view | 108 ns | 0 |
| Same field 100×, generated view | 1,583 ns | 0 |
| Same field 100×, copy once then read | 505 ns | 664 B |

A view costs one hash lookup plus a conversion per read (~15 ns here) and allocates nothing; a copy costs about as much as 30–35 view reads and allocates the object graph. So **views for tables that are read sparsely or written back (config callbacks, per-frame state), copies for data that is read many times or kept** (manifests, loaded definitions). Both are worth generating.

**Naming policy.** Applying the policy at generation time costs nothing at run time: keys are `static readonly LuaValue` fields built once. With an interning core, those fields are where the interned key objects would live.

## Precise marshalers

`ILuaMarshaler<T>` with static abstract `ToLua`/`TryFromLua`, attached per member (`[LuaMarshal(typeof(M))]`) or for the whole assembly (`[assembly: LuaMarshaler(typeof(M))]`). Samples: `decimal` and `long` as strings, `Guid`, `DateTime` as ISO 8601 UTC, enum by name, `Vector3` as `{x, y, z}`. A marshaler can produce a table (Vector3), so it composes with shapes.

| Transaction (8 members, 6 via marshalers) | Mean | Allocated |
| --- | ---: | ---: |
| ToLua, hand-written | 382 ns | 1,248 B |
| ToLua, generated | 386 ns | 1,248 B |
| ToLua, reflection | 10,346 ns | 3,345 B |
| FromLua, hand-written | 533 ns | 96 B |
| FromLua, generated | 505 ns | 96 B |
| FromLua, reflection | 12,666 ns | 3,049 B |
| 2 members, static abstract, ToLua / FromLua | 205 / 128 ns | 672 / 96 B |
| 2 members, instance interface, ToLua / FromLua | 199 / 141 ns | 672 / 96 B |

Static abstract and instance-interface marshalers perform the same once the JIT devirtualises the sealed instances held in `static readonly` fields. Static abstract still wins on design: there is no instance to construct or register, and the generator calls the concrete type directly (D-014).

**Default numeric rules confirmed** (`NumericRuleTests`, design D4):
- `int`, `short` and `byte` accept only exact integers in range; `1.5`, NaN, ±∞ and out-of-range values fail with a message saying which.
- `long` is exact only within ±2^53. Reading a larger number fails, and writing a `long` beyond 2^53 throws rather than rounding silently. Hosts that need full 64-bit values use a string marshaler (`Int64AsStringMarshaler`).
- Strings are never coerced to numbers, or numbers to strings: Lua's own coercion is for Lua code, and silent coercion at the boundary hides bugs.

## Lua-facing objects

`[LuaObject]` on a type we own exposes only `[LuaMember]` members (opt-in, so `SecretKey` and `Log` stay unreachable); `[LuaView(typeof(T))]` describes a foreign type through static methods, with `[LuaProperty]` getters and setters. Both generate a lazily built metatable with `__index`, `__newindex`, method stubs cached as `LuaFunction` instances, and `[LuaMetamethod]` entries (`__tostring`, `__eq`, `__lt`, `__add`, `__sub`, `__len`, `__call` tested). Overloads dispatch on arity, then on Lua type tags; overloads the tags can't tell apart are a compile-time error, LUA003 (D-029). Tests: `ObjectTests` (×3), `DispatchStrategyTests`.

| Through the metatable | Hand-written | Generated | Reflection |
| --- | ---: | ---: | ---: |
| Get `hp` | 21 ns | 27 ns | 283 ns (72 B) |
| Set `hp` | 26 ns | 26 ns | 296 ns (72 B) |
| Call `heal(1)` | 53 ns | 51 ns | 136 ns (88 B) |
| Call `taunt(1)` (same-arity overload by tag) | 135 ns (64 B) | 163 ns (64 B) | 429 ns (520 B) |
| `#obj` (`__len`) | 16 ns | 23 ns | 1,471 ns (88 B) |
| `a - b` (`__sub`, view) | n/a | 26 ns | 3,095 ns (104 B) |

Generated is on a par with hand-written: the get and `__len` gaps are within ShortRun noise, and allocations are identical (the 64 B in `taunt` is the returned string). Reflection allocates on every access and is 10–150× slower. Its metamethods are especially slow because each call rediscovers parameter types and boxes.

## `__index` dispatch

Three strategies were generated behind `[LuaObject(Dispatch = …)]`: a `switch` on the key string; a `FrozenDictionary<string, int>` slot lookup; and a reference-equality dictionary for interned keys that falls back to the content switch. All of them map a key to a slot, then `switch` on the slot.

| Members | switch | frozen | interned | reflection (`Dictionary`) |
| ---: | ---: | ---: | ---: | ---: |
| 4 | 29 / 30 ns | 30 / 39 ns | 31 / 32 ns | 257 / 305 ns |
| 16 | 31 / 25 ns | 31 / 38 ns | 32 / 36 ns | 268 / 317 ns |
| 64 | 30 / 30 ns | 35 / 36 ns | 33 / 36 ns | 284 / 299 ns |

Each cell is mean ns per read with interned / non-interned key strings, measured through `LuaOps.Index`, so it includes the userdata → metatable → `__index` call.

All three generated strategies cost the same within noise at every width. The key-to-slot step is a few nanoseconds inside a ~30 ns index path dominated by the metatable lookup and the callback call. Roslyn already compiles a large string `switch` into a length-and-character jump followed by one comparison, so it doesn't degrade at 64 members. Interning buys nothing measurable here.

**Recommendation:** use the string `switch`. It is the simplest and has no startup cost (no frozen-dictionary construction) and no dependency on the core interning strings. Spend the effort on the index path itself: a VM that caches the `__index` handler per metatable, or recognises generated userdata and calls a typed accessor without going through `LuaFunction` and spans, saves more than any key-matching strategy. Interning still matters for table keys in general (value spike D-010), not for generated dispatch.

## Generator incrementality

The generator uses `ForAttributeWithMetadataName` for each attribute, with models that hold no symbols (records with an `EquatableArray<T>`). Assembly-level context comes from one `CompilationProvider.Select`: the assembly `[LuaMarshaler]`s plus the collected `[LuaView]` targets, used to resolve member types the analysis left unresolved.

- `Unrelated_edit_leaves_outputs_cached`: after an edit to an unrelated file, every shape step and every output step reports `Cached` or `Unchanged`.
- `Generated_shape_matches_the_snapshot` pins the emitted code for a representative shape (`tests/Marshalers.Tests/Snapshots`).
- Diagnostics are tested: LUA001 (unsupported member type, naming the fixes), LUA002 (not partial, or nested), LUA003 (ambiguous overloads). Also defined: LUA004 (`[LuaExtra]` misuse), LUA005 (no usable constructor), LUA006 (instance metamethod), LUA007 (bad `[LuaProperty]` signature).
- Known staleness: a member's classification (for example, whether its type is `[LuaTable]`) is read when the declaring type is analysed. Adding `[LuaTable]` to a member type in another file doesn't re-run the declaring type's transform until that file changes. This is acceptable for a spike; a product generator should key the resolution on the set of attributed type names, the way views already are.
- A known gap from D-013: an `init`-only optional member that is missing gets `default(T)`, not its initializer.

## AOT

- `bench/Marshalers.AotSmoke` exercises every generated sample: all shapes, both views, the marshalers, `Player`, `MonsterView`, and all three dispatch strategies. `dotnet publish -c Release -r win-x64` (`PublishAot`, warnings as errors) produces **no trim or AOT warnings**.
- `dotnet run` and the native binary print the same checksum (`5EDB309EDAE68AB8`).
- The generated code uses no reflection, `MakeGenericType` or dynamic code. Collections use concrete generic instantiations known at compile time.
- The reflection baseline is annotated `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]` and isn't referenced by AotSmoke.

## Requirements on the core (for M1)

**What depends on the stand-in.** Absolute numbers depend on its 16-byte `LuaValue` (layout A: sentinel-object tags, so number stores pay a write barrier). The value spike chose layout C (D-009), which changes the cost of creating and testing values but not the ratios between hand-written, generated and reflection code, or the copy-versus-view break-even, since all three implementations use the same value operations. The dispatch finding (key matching is noise next to the index path) holds as long as `__index` goes through a generic function call.

What the generated code needs from the real runtime:

1. **Value contents:** `LuaValue` must carry userdata whose payload is a .NET object reference plus a metatable reference, so `TryFromLua` for objects is a type test on `Target` with no lookup table. Strings must convert to and from .NET `string` cheaply for keys and members (D-010: interned byte strings, so generated code should cache the converted key values in static fields, as it does now).
2. **Table API:** `Get`/`Set` by `in LuaValue` key, indexers by `int` and `string`, `Length`, a sized constructor (`new LuaTable(arrayCapacity, hashCapacity)`, which the generated `ToLua` uses so it never rehashes), a span over the array part, and an allocation-free struct enumerator over hash entries (used for unknown-key checks and dictionaries).
3. **Metatables:** per-type metatables built once and shared by every instance. Userdata carries a metatable reference. Metamethod handlers are ordinary `LuaFunction`s, so the VM's metamethod paths need nothing interop-specific.
4. **Key interning and hashing:** generated code holds its keys as static `LuaValue`s, so an interning core makes key lookups compare by reference for free. Generated dispatch doesn't rely on interning.
5. **Calling convention:** `int Callback(ReadOnlySpan<LuaValue> args, Span<LuaValue> results)` was enough for methods, overloads and every metamethod tested, with no allocation for up to 8 arguments (`ArgBuffer`, an inline array). The VM should pass a span over its register window and accept results in a caller-provided span. That is what lets the generated stubs run allocation-free (`Method_Generated`: 0 B).
6. **Errors:** conversion failures surface as `LuaRuntimeException` with a key path (`bad argument #1 to 'heal': expected number, got string`). The real VM should map these to Lua errors with position information.

## Conclusions

| Question | Answer |
| --- | --- |
| Can generated marshalers match hand-written code? | Yes: same allocations to the byte, time within noise, in every scenario (shapes, marshalers, objects, views). |
| How much does reflection cost? | 10–150× slower and allocating on every call. It isn't AOT-safe without annotations, and it isn't needed. |
| Copy or view for tables? | Both: views for sparse access and write-through (≈15 ns per field, 0 B), copies for repeated reads (break-even ≈ 30–35 reads). |
| Static abstract or instance marshalers? | Static abstract: equal speed, no registration, and the generator calls concrete types directly. |
| `__index` dispatch strategy? | String `switch`; the strategies are indistinguishable and the index path itself is where the time goes. |
| Does it work under NativeAOT? | Yes: no warnings, matching checksum. |
