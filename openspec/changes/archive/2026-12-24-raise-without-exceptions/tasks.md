# Tasks

- [x] 1. Add `Raise` and the request kind, and unwind raised errors in `RunLoops` (D1, D2); verify `RaiseTests`: each case gives the same with a thrown and a raised error, including handlers, iterators, continuations, metamethods and the traceback
- [x] 2. Use it in `error`, `assert` and `coroutine.wrap`'s function; verify the conformance corpus and the official suite are unchanged
- [x] 3. Test that a caught error allocates nothing and makes no exception; verify in `RaiseTests` and in `Looah.StdLib.Tests`' `AllocationTests` for `error` and `assert`
- [x] 4. Benchmark `ScriptBenchmarks` before and after (engine R14); verify only `pcall_error` changes, and record it in D-084
- [x] 5. Update types-and-errors R5, D-028, D-083, `docs/embedding.md` and the enforcement table
