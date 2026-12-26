# Interop type coverage: results

Spike `spike-interop-type-coverage` (`openspec/changes/archive/2026-12-21-spike-interop-type-coverage`). It extends the
generated-marshalers spike (`RESULTS.md`) from plain properties and same-arity methods to the method and
type shapes real .NET APIs use. The code was beside the original spike's, in history at 9bf284a:

- `src/Generators/` gains overload ranking, parameter modes, generic closure, class tables, events and
  delegates, collection views, identity and `__gc` (`Analysis.cs`, `Emitter.cs`, `Models.cs`).
- `src/Runtime/Coverage.cs` is the runtime support: span/params pooling, `LuaIdentity`, `LuaFinalizers`,
  `LuaDelegates<T>`, `LuaListView<T>`/`LuaDictView<T>`, the new attributes.
- `src/Samples/Coverage.cs` has one sample type per area, and `tests/Marshalers.Tests/Coverage/CoverageTests.cs`
  the tests named below.

Everything runs on the spike's stand-in `LuaValue`/`LuaTable` substrate, so costs are relative.

## Coverage matrix

| .NET shape | Supported how | Diagnostic | Test |
| --- | --- | --- | --- |
| Overloads, different arity | `switch` on argument count | — | `OverloadTests.Argument_count_selects_first` |
| Overloads, same arity, different Lua type | tag tests in specificity order | `LUA003` if two can't be told apart | `OverloadTests.*`, `GeneratorTests.Coverage_diagnostics_LUA003_LUA102_LUA103` |
| `int` vs `long` vs `double` | exact-fit tests: int32 range, ±2^53 integers, any number | `LUA003` for `float`+`double`, `int`+`short` | `OverloadTests.Numbers_go_to_the_narrowest_type_that_holds_them_exactly` |
| `char` vs `string` | one-character strings go to `char` | — | `OverloadTests.One_character_strings_prefer_char` |
| shape vs collection vs `LuaTable` | tried in that order; a failed shape/collection conversion falls through | `LUA003` for two shapes | `OverloadTests.Tables_try_shape_then_collection_then_LuaTable` |
| `out` parameters | extra results after the return value | — | `ParameterShapeTests.Out_parameters_follow_the_return_value` |
| `ref` parameters | take an argument, return the final value as an extra result | — | `ParameterShapeTests.Ref_parameters_take_an_argument_and_return_its_final_value` |
| `params T[]` | remaining arguments into a new array (the callee may keep it) | — | `ParameterShapeTests.Params_take_the_remaining_arguments` |
| `params ReadOnlySpan<T>` | remaining arguments into a pooled buffer | `LUA103` for `params Span<T>` and other params collections | `ParameterShapeTests.Params_take_the_remaining_arguments` |
| optional parameters | missing or `nil` argument gets the metadata default | `LUA003` if it collides with another overload | `ParameterShapeTests.Missing_or_nil_optional_arguments_get_their_defaults` |
| `ReadOnlySpan<T>` | table array part into a pooled buffer | — | `SpanTests.ReadOnlySpan_reads_the_array_part` |
| `Span<T>` | pooled buffer, copied back into the table after the call | — | `SpanTests.Span_writes_back_into_the_table` |
| generic methods | one stub per `[LuaGeneric(typeof(...))]`, chosen by a leading type argument (name or class table) | `LUA102` with no registration | `GenericTests.*` |
| constructors | `Class.new(...)` on the class table, overloaded like methods | — | `ClassTableTests.Constructors_are_overloaded_by_arity` |
| static methods and properties | functions on the class table; properties through its metatable | — | `ClassTableTests.Static_methods_and_properties` |
| enums (`[LuaEnum]`) | `ColorLua.LuaClass`: a table of names to values | — | `ClassTableTests.Enums_are_tables_of_names` |
| `List<T>`, `T[]`, `Dictionary<string,T>` | copied to and from tables (default) | — | `CollectionTests.Copies_are_snapshots` |
| the same with `[LuaCollectionView]` | live userdata view: 1-based `[]`, `#`, append at `#v+1`, `:iter()` | — | `CollectionTests.List_views_are_live_and_one_based`, `List_views_iterate_with_generic_for`, `Dictionary_views_read_write_remove_and_iterate` |
| `IList<T>`, `IDictionary<string,T>` | always views (no concrete type to copy into) | — | `CollectionTests.Interface_collections_cross_as_views_both_ways` |
| delegate parameters and properties | a Lua function becomes a delegate, cached per function and type | — | `EventTests.Lua_functions_become_delegates` |
| delegates returned to Lua | wrapped as a Lua function converting its arguments | — | `EventTests.Delegates_become_Lua_functions` |
| events | `add_<name>`/`remove_<name>` methods; the cache makes `remove` find the same delegate | — | `EventTests.Subscribing_and_unsubscribing_the_same_function` |
| object identity | `ConditionalWeakTable` maps each object to one userdata | — | `IdentityTests.*` |
| value-like objects | `[LuaObject(Identity = false)]`: a fresh userdata per crossing | — | `IdentityTests.Value_like_types_opt_out` |
| `__gc` | finalizer only enqueues; `LuaFinalizers.Run()` calls the handler on the host thread | — | `LifetimeTests.Gc_runs_on_the_host_thread_when_pumped` |
| Lua table ↔ .NET object cycles | collected by the .NET GC like anything else | — | `LifetimeTests.A_table_object_cycle_is_collected` |

Not covered, and left to M1: generic *types* opened from Lua (always closed at compile time here), `in`
parameters beyond treating them as by-value, indexers (`this[...]`), nested types, operator overloads other
than the existing metamethods, and `IEnumerable<T>` streaming without a copy.

## Overloads

**Rules (design D1, as built):**

1. Group the overloads by the argument counts each accepts. Optional parameters widen the range downward;
   `params` makes it unbounded. `out` parameters take no argument.
2. Within one argument count, try the overloads in order of specificity, comparing parameters left to right:
   - numbers: `int` (and `short`, `byte`, numeric enums), then `long`, then `float`/`double`;
   - strings: `char` (one-character strings), then `string`;
   - tables: a table shape, then a collection, then `LuaTable`;
   - fixed-arity overloads before `params` ones.
3. The first overload whose tag tests pass is called. A shape or collection argument whose conversion fails
   falls through to the next candidate, so `f({1, "two"})` reaches `f(LuaTable)`.
4. Nothing matches: `bad argument to 'f': no overload takes (number, string); candidates: f(int); f(int, int); ...`.
5. Two overloads that accept the same tags at some argument count are `LUA003` at build time.

**Deviations from the design:**

- `float` and `double` are one tag class, so a `float`+`double` pair is ambiguous (`LUA003`). D1 ordered `float`
  before `double`, but every Lua number fits a `float` by rounding, so trying it first would silently lose
  precision and make the `double` overload unreachable.
- `char` is tried before `string`, not after: a `string` overload accepts one-character strings too, so trying it
  first would make `char` unreachable.
- A hash-only table converts to an empty list (the list marshaler reads only the array part), so it goes to a
  collection overload before `LuaTable`. Real hosts with both will want the preferred-overload attribute the
  design lists as a mitigation; it is not built here.

**Cost:** `f(0.5)` on a 12-overload group, called directly (`CoverageBenchmarks`, ShortRun):

| Method | Mean | Allocated |
| --- | ---: | ---: |
| hand-written single stub | 2.3 ns | 0 |
| generated, 12 overloads | 30.7 ns | 0 |
| generated, through `obj:f()` (`__index` lookup too) | 65.5 ns | 0 |

The 28 ns gap is the linear walk past the `int`, `char`, `string`, `bool`, shape and userdata tests. A switch on
the Lua type first, then refined tests, would cut most of it. That's worth doing in M1, but not urgent:
single-overload methods (most APIs) generate no tests at all.

## Generics

Generic methods are closed at build time (design D2). Each `[LuaGeneric(typeof(int))]` produces one stub;
the stubs share the method's Lua name and take the type argument first, as a name (`"int"`, `"string"`, a simple
type name) or a class table (`__type`). Selection is one more tag test, so the same overload machinery
handles it. An unregistered type gets the "no overload takes" error listing the registered ones. A generic
method with no registration is `LUA102`.

`Generic_Generated` costs 21 ns against 13 ns hand-written (one string compare on the type name, plus the shared
stub overhead). No `MakeGenericMethod`, so NativeAOT sees every instantiation.

## Collections

Copy stays the default (design D3): tables are what Lua code expects, and a copy can't be mutated behind the
host's back. `[LuaCollectionView]` opts a member into a live view, and interface types (`IList<T>`,
`IDictionary<string, T>`) are always views because there is no concrete type to copy into.

Views are userdata with one metatable per closed element type (`LuaListView<T, TElem>`), where `TElem` is a
generated `ILuaElement<T>` struct, so the generic code needs no reflection. Lists are 1-based, append only at
`#v + 1` (anything further is an error), and iterate with `for i, v in v:iter() do`: a stateless iterator that
allocates nothing. Dictionary views iterate with a cursor (one allocation per loop), because a
`Dictionary` enumerator can't resume from a key. Views are identity-cached like any object, so the same list is
the same userdata every time.

The original spike's copy-vs-view benchmarks (`TableShapeBenchmarks`) still apply to shapes. For collections,
`Span_HandCopy` below shows the cost of copying into a fresh array.

## Spans, ref/out, params, optionals

- `ref`/`out` values come back as extra results in parameter order, after the return value, the way
  `string.find` returns several values. A caller asking for fewer results gets them truncated, not an error.
- `params T[]` allocates the array, because the callee may keep it. `params ReadOnlySpan<T>` and span parameters
  rent from `ArrayPool<T>.Shared` and return the buffer in a `finally`. `Span<T>` copies its contents back into
  the table first.
- An optional parameter gets its compile-time default when the argument is missing or `nil`, the usual Lua
  idiom for "skip this one".

| Method | Mean | Allocated |
| --- | ---: | ---: |
| `divmod`, hand-written | 14.8 ns | 0 |
| `divmod`, generated (`out`) | 25.0 ns | 0 |
| `sum(1, 2, 3)`, generated (`params double[]`) | 21.2 ns | 48 B |
| `total`, hand-written loop over the table | 15.1 ns | 0 |
| `total`, hand-written copy to a new array | 40.4 ns | 152 B |
| `total`, generated (`ReadOnlySpan<double>`, 16 elements) | 54.6 ns | 0 |
| `scale`, generated (`Span<double>` with copy-back) | 107.0 ns | 0 |

The span path is zero-allocation in steady state (asserted in `SpanTests.Span_calls_allocate_nothing_in_steady_state`)
but slower than a fresh array at 16 elements. Each element goes through `TryFromLua` with error tracking, and
the pool's rent/return costs about 15 ns. M1 should give the element converters a fast path for primitive
element types (a direct number read over the array part). The allocation-free property is the one that
matters for games.

## Events and delegates

A Lua function passed where a delegate is expected becomes a delegate that calls it through `LuaOps.Call`.
`LuaDelegates<TDelegate>` caches one per function and delegate type (weak on the function), so
`remove_damaged(fn)` finds the delegate `add_damaged(fn)` added. Events surface as `add_<name>`/`remove_<name>`,
mirroring the .NET accessors. A delegate going to Lua (a property returning `Func<int, int>`) becomes a Lua
function that converts its arguments. Raising a .NET event into one Lua handler costs 27 ns.

Delegate invocation here uses the stand-in `LuaOps.Call`. With the mini-vm's calling convention it would go
through the calls spike's `LuaEngine.Call` (D-027) instead, with the same shape.

## Identity and lifetime

**Identity (design D5):** `LuaIdentity.Wrap` looks the object up in a `ConditionalWeakTable<object,
LuaUserData>` before creating a userdata. The same object is then always the same userdata, so `rawequal`
holds, a metatable set on it survives, and views compare equal. The table holds the userdata only while the
object lives (`IdentityTests.The_cache_does_not_keep_objects_alive`).

There is one cache per wrapper: each generated object or view type, and each closed collection view. The
same object can cross under two wrappers with different metatables (a `[LuaView]` and another view, or a list
under two element converters). A single shared cache would hand the second wrapper the first one's userdata,
exposing members it hides (`IdentityTests.Each_wrapper_has_its_own_cache`; found by security review). In M1
the caches also belong to the Lua state, so userdata never crosses between states.

| Method | Mean | Allocated |
| --- | ---: | ---: |
| new userdata per crossing | 7.7 ns | 32 B |
| identity cache hit | 11.1 ns | 0 |
| `Identity = false` | 8.6 ns | 32 B |

The cache costs about 3.5 ns per crossing and saves an allocation, so it stays on by default. Opting out is for
value-like objects created per crossing, where the cache would only fill up.

**`__gc`:** a type with a `Gc` metamethod crosses as `LuaGcUserData`, whose finalizer only enqueues it. The host
calls `LuaFinalizers.Run()` on its own thread (the scheduler's `Tick` is the natural place), which runs each
handler with the userdata. The handler never runs on the finalizer thread
(`LifetimeTests.Gc_runs_on_the_host_thread_when_pumped`). Order and timing are unspecified, as in Lua 5.1. A
table ↔ object cycle collects normally, since the whole Lua heap is .NET objects
(`LifetimeTests.A_table_object_cycle_is_collected`).

## AOT

`bench/Marshalers.AotSmoke` calls every new sample: overloads, ref/out/params/optional, spans, generics, a class
table, an enum, a list view, an event subscribe/raise/unsubscribe, a delegate returned to Lua, identity and the
finalizer queue. `dotnet publish -r win-x64` (NativeAOT) produces no trim or AOT warnings. The JIT and native
binaries print the same checksum (`24A500CD25988E2A`). One runtime change was needed: `LuaDelegates<T>` stores
`object` in its `ConditionalWeakTable`, because the table's value type carries a trimming annotation a
delegate type parameter can't satisfy (IL2091).

## Recommendation

- **Overload rules:** keep the generation-time ranking above, switching on the Lua type before the refined tests,
  and add a `[LuaPreferred]` attribute for the cases ranking gets wrong. Report ambiguity at build time
  (`LUA003`); never score overloads at runtime.
- **Generics policy:** closed instantiations only, registered with `[LuaGeneric]`, selected by a leading type
  argument. No runtime generic instantiation, ever (it breaks AOT).
- **Collection defaults:** copy by default; views by opt-in and for interface types. Views need a fast path for
  primitive elements.
- **Parameter shapes:** `ref`/`out` as extra results, pooled spans and `params ReadOnlySpan<T>`, allocated
  `params T[]`, `nil` means "use the default".
- **Identity and lifetime:** identity cache on by default, per-type opt-out; `__gc` through a queue pumped by
  the host; no special cycle handling.
- **Diagnostics:** `LUA001` unsupported type, `LUA002` not partial, `LUA003` ambiguous overloads (now
  arity-range aware), `LUA004`–`LUA007` as before, `LUA102` unregistered generic method, `LUA103` unsupported
  parameter shape.
