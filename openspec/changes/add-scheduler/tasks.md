# Tasks

- [x] 1. Runtime: `LuaScheduler`, `LuaJob`, the thread's slot, `Tick`, `RunPending`, `Start`, `Stop`, `wait` as a library (D1–D3, D5, D7), pooled threads, and the memory holder (D8)
- [x] 2. Runtime: `Await` with stale wake-ups, `RunAsync` (D4, D6)
- [x] 3. `SchedulerTests`: the spike's cases and the spec's, with a zero-byte test, two engines, disposal, and tasks completed by the test itself rather than by delays
- [x] 4. Generator: task results of bound methods, static methods and modules; what can't be combined with one is refused; snapshot, compile-and-run and caching tests
- [x] 5. The NativeAOT harness runs jobs and awaits a method; verify its output matches the JIT's
- [x] 6. Benchmarks: a tick with 10,000 waiting jobs, a resume, an await; `coroutine.resume` before and after the new check; record in D-096
- [x] 7. D-096, D-028 and D-040, `docs/embedding.md` with a tested sample, the engine and enforcement tables
