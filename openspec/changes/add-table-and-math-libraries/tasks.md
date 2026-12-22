# Tasks

## 1. Shared contracts

- [x] 1.1 Add `LuaRandom` (seeding, `NextDouble`, `SaveState`/`RestoreState`), `LuaEngine.Random` and `LuaEngineOptions.RandomSeed` with validation to the Runtime (design D5); verify `RandomTests`: two engines with one seed agree, draws in one don't move the other, save and restore repeat a sequence, a wrong state length throws
- [x] 1.2 Add `LuaLibraries.Table` and `LuaLibraries.Math`; verify `LibraryTests` shows each installs on its own and a second engine gets its own tables

## 2. Table library

- [x] 2.1 Implement `insert`, `remove`, `maxn`, `getn`, `setn`, `foreach` and `foreachi` with raw access (D1, D3); verify recorded `tests/conformance/table/functions.lua` covering edges, argument errors and the `__index`/`__len` cases, and a yield inside `foreach` failing with the boundary message
- [x] 2.2 Implement `concat` with the measured, capped build (D4); verify recorded `concat.lua` and the huge-join scenario
- [x] 2.3 Implement `sort` as PUC-Rio's quicksort, with bounds checks and the comparator called through `LuaCallContext.Call` (D2, D3); verify recorded `sort.lua` (ties over 1,000 records, comparator call order printed, the invalid-order and comparison errors), `SortSafetyTests` (erroring and table-changing comparators keep the elements and the engine usable), and the yield scenario
- [x] 2.4 Add `sort`'s fast path for all-number and all-string arrays (D2); verify `SortDifferentialTests` gives the same order and comparator counts through both paths for 10,000 random arrays (as done, D-072: the general path is a host comparator calling `LessThan`; comparator counts are compared between it and a Lua comparator, since the inline path's count isn't observable through the public API)

## 3. Math library

- [x] 3.1 Implement every §5.6 function and `math.mod` (D6); verify recorded `tests/conformance/math/functions.lua` including signed zeros, infinities, NaN (printed as `nan`, D-049) and argument errors
- [x] 3.2 Implement the generator's algorithm and `random`/`randomseed` on it (D5); verify `RandomSequenceTests` against the first 1,000 values recorded from LuaJIT 2.1 for each seed of open question 1 (with `tools/record-luajit.sh` from `add-luajit-extensions` task 1.1, brought forward if needed), and the range and error scenarios; record the outcome of open questions 1 and 2 in a decision-log entry

## 4. Proof and closing

- [x] 4.1 Write `AllocationTests` for the warm table and math calls in the specs; verify zero bytes
- [x] 4.2 Replace the benchmark's hand-made `math` table with `LuaLibraries.Math`, add `sort` of 100,000 numbers, of 100,000 strings and with a Lua comparator, and `concat`/`insert`-heavy scripts to `ScriptBenchmarks`; verify a full-job result against MoonSharp, NLua and Lua-CSharp, recorded in the decision-log entry
- [x] 4.3 Benchmark `nbody` and `spectral` with `System.Math` and with a correctly rounded managed `sin`/`cos`/`exp`/`log` prototype (open question 3); verify the numbers and the decision are in the decision log (as done, D-072: both scripts use only `sqrt`, which is exact everywhere, so a per-function microbenchmark against an fdlibm-style prototype replaced them; a correctly rounded one wasn't built)
- [x] 4.4 Add both libraries to `LuaLibraries.Safe`, unskip the conformance scripts that needed only `table` or `math`, and update `docs/embedding.md` (seeding and saving the generator) and the enforcement table; verify `ReachabilityTests`, the whole corpus on the JIT and the NativeAOT harness
