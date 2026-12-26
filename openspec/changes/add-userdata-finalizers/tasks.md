# Tasks

- [x] 1. Runtime: the sentinel, its queue, and its charge and measurement (D1, D2, D7)
- [x] 2. Runtime: running handlers from `Collect`, `RunFinalizers`, the scheduler and a script that makes more; `CollectThen`; errors (D3, D4)
- [x] 3. Runtime: weak tables (D5)
- [x] 4. Library: `newproxy`, `collectgarbage`, files (D4, D6)
- [x] 5. Tests: the spec's scenarios, conformance scripts recorded from PUC-Rio, weak tables brought back, dropped engines, handlers that raise, make more or never end
- [x] 6. Take out the official suite's `__gc` skips
- [x] 7. The NativeAOT harness runs handlers; verify its output matches the JIT's
- [x] 8. Benchmarks before and after: scripts, object crossings, weak tables; the cost of a userdata with a `__gc`
- [x] 9. D-097 and the decisions it changes, `docs/embedding.md`, the engine and enforcement tables
