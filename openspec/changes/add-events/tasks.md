# Tasks

- [x] 1. Runtime: `LuaHandler`, the map of handlers, `HandlerError` (D1, D4), with tests of a handler written by hand
- [x] 2. Runtime: the list of subscriptions, counting them, and `Dispose` (D3, D5); tests of memory, dead objects and a reload
- [x] 3. Reader and resolver: events, delegate conversions, the sender (D2, D6, D7); a refusal test per failure case
- [x] 4. Writer: handler classes, `add_` and `remove_`; a snapshot and a caching test
- [x] 5. `GeneratedEventTests`: scripts against each kind of event and callback, errors, nested raises, containment, and zero-byte raises
- [ ] 6. The NativeAOT harness subscribes, raises and removes; verify its output matches the JIT's
- [ ] 7. Benchmark raising into one handler, adding and removing, and what existed before and after; record in D-093
- [ ] 8. D-093, D-030, `docs/embedding.md` with a tested sample, the engine and enforcement tables
