# Tasks

## 1. Setup

- [ ] 1.1 Add `RESULTS-coverage.md` to `spikes/generated-marshalers/` with a coverage matrix table (shape, supported how, diagnostic) and sections for overloads, generics, collections, spans/ref/params, events, identity/lifetime, AOT and recommendation; verify headings exist

## 2. Methods

- [ ] 2.1 Generate overload dispatch by arity and tag order with `LUA1xx` ambiguity diagnostics (design D1); verify `OverloadTests` pick the expected overload for each Lua type and a generator test reports an ambiguous pair
- [ ] 2.2 Support `ref`/`out` as extra returns, `params` as varargs and optional parameters as defaults (design D4); verify `ParameterShapeTests`
- [ ] 2.3 Support `Span<T>`/`ReadOnlySpan<T>` parameters via pooled buffers with copy-back for `Span<T>`; verify `SpanTests` and a benchmark asserting zero steady-state allocations
- [ ] 2.4 Support registered generic instantiations and open-generic diagnostics (design D2); verify `GenericTests` call two instantiations from Lua and a generator test reports an unregistered one

## 3. Types, collections and events

- [ ] 3.1 Expose static members, constructors and enums as class tables; verify `ClassTableTests` construct an object, read a static and use an enum from Lua
- [ ] 3.2 Generate collection copy and view marshalers with iteration (design D3); verify `CollectionTests` for indexing (1-based), `#`, iteration in a generic `for`, and writes through a view
- [ ] 3.3 Pass Lua functions as .NET delegates and subscribe/unsubscribe events (using the calls spike's adapters or a recorded stub); verify `EventTests` that a handler fires and unsubscribing the same Lua function stops it

## 4. Identity and lifetime

- [ ] 4.1 Add the identity cache with per-type opt-out (design D5); verify `IdentityTests` (`rawequal` for the same object, metatable state preserved) and benchmark cache vs no cache
- [ ] 4.2 Add `__gc` via a finalizer queue pumped on the host thread, and the cycle-collection test; verify `LifetimeTests` pass with forced collection

## 5. Conclusions

- [ ] 5.1 Run the benchmarks (overload dispatch, collection copy vs view, spans, identity) against hand-written code; record in `RESULTS-coverage.md`
- [ ] 5.2 Extend the AOT smoke app with every new sample; verify `dotnet publish` has no trim/AOT warnings and checksums match JIT
- [ ] 5.3 Fill the coverage matrix and recommendations (overload rules, generics policy, collection defaults, identity/lifetime model, diagnostics list) in `RESULTS-coverage.md`; verify every row cites a test

## Workflow follow-up

- Land through a PR titled like `test(interop): spike interop type coverage`.
- Archive once `RESULTS-coverage.md` is reviewed.
