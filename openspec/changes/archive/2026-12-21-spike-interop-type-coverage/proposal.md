# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is test results, benchmarks and a recommendation for M1.

## Why

The generated-marshalers spike proves the core idea on simple types. Real hosts expose real .NET APIs: overloaded methods, generics, collections, `Span<T>`, `ref`/`out` parameters, `params`, optional parameters, events, and objects whose identity matters. If any of these can't be generated without reflection, or is clumsy from Lua, the interop design has to change. Better to find out before M1 than during M4.

**The question:** how does generated interop handle the full range of everyday .NET API shapes, under NativeAOT and without reflection? And how should .NET object identity and lifetime look from Lua?

## What Changes

A throwaway spike that extends `spikes/generated-marshalers/` with more samples, generator support and tests.

- **Overloads:** choosing between methods by argument count and the runtime Lua type of each argument, with an order of preference decided when the code is generated (number → `int` vs `double` vs `float`, string vs `char`, table vs collection vs a table shape). Ambiguities are reported as generator diagnostics, not at runtime.
- **Generics:**
  - closed generic types and methods used in exposed signatures;
  - generic methods that Lua calls with a type argument, through explicit attribute registration of the instantiations allowed (open generics would need runtime code generation);
  - a diagnostic for open-generic exposure.
- **Collections:**
  - `List<T>`, arrays, `Dictionary<K,V>`, `IEnumerable<T>`, `IReadOnlyList<T>`;
  - two ways to expose them: copy to a table, or a live userdata view supporting indexing, `#`, and iteration through a generated `__index`/`__len` plus a `pairs`-compatible iterator function. Lua 5.1 has no `__pairs`; LuaJIT's 5.2 compatibility mode does.
- **`Span<T>` and `ReadOnlySpan<T>` parameters:** filled from a Lua table into a pooled buffer for the call, with no per-call heap allocation in the steady state. Returning spans is a diagnostic.
- **`ref`/`out` parameters** map to extra Lua return values (as `out` → multiple returns). `params T[]` maps to Lua varargs. Optional parameters and defaults map to missing arguments.
- **Events and delegates:**
  - passing a Lua function where a `.NET` delegate is expected, through generated adapters from the calls spike;
  - subscribing and unsubscribing to events from Lua, with a way to unsubscribe the same Lua function.
- **Identity and lifetime:**
  - the same .NET object passed twice gives the same userdata, so `rawequal` holds and its metatable state survives, via a weak cache (`ConditionalWeakTable`), with its cost measured against always making a new userdata;
  - `__gc` on userdata (5.1 semantics) through finalization or a GC-driven queue, run on the host thread;
  - a check that cycles between Lua and .NET objects are collected, since both heaps are managed.
- **Static members, constructors and enums** exposed as Lua tables (a type's "class table").
- **Benchmarks:** overload dispatch, collection copy vs view, `Span` parameters, identity-cache lookups, with `MemoryDiagnoser`, against hand-written code.
- **`RESULTS-coverage.md`:** a coverage matrix (shape → supported how / diagnostic), numbers, and recommendations for M1.

**Out of scope:**
- Full CLR reflection-style exposure of arbitrary assemblies.
- Operator overloading beyond the metamethods in the marshalers spike.
- Async methods (the calls spike covers them).

**Ordering:** builds on `spike-generated-marshalers` (its generator and stand-in), and on `spike-interop-calls-and-coroutines` for delegate adapters where available. Without them it stubs delegate passing and records the gap.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **Extends the spike code:** `spikes/generated-marshalers/` gains more samples, generator support and tests. Not released.
- **Feeds M1:** the interop contract's coverage, the overload rules, the identity and lifetime model, and the list of diagnostics.
