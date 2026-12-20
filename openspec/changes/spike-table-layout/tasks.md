# Tasks

## 1. Setup

- [ ] 1.1 Add `Tables`, `Tables.Tests` and `Tables.Benchmarks` projects to `spikes/mini-vm/Spike.slnx` and a `RESULTS-tables.md` with sections for layouts, semantics, metatable fast paths, weak tables, AOT and recommendation; verify the solution builds
- [ ] 1.2 Record PUC-Rio 5.1 reference outputs for the border and traversal cases as fixtures, with the regeneration script; verify fixture files exist and the script is documented in `RESULTS-tables.md`

## 2. Layouts and semantics

- [ ] 2.1 Define `ITableOps<TTable>` and implement layout A (array + `Dictionary`); verify `TableSemanticsTests` (design D2) pass on it
- [ ] 2.2 Implement layout B (Lua-style node array); verify `TableSemanticsTests` pass
- [ ] 2.3 Implement layout C (open addressing with stored hashes); verify `TableSemanticsTests` pass
- [ ] 2.4 Make the mini-vm interpreter generic over `ITableOps` and verify the mini-vm `ConformanceTests` pass with each layout

## 3. Metatables and weak tables

- [ ] 3.1 Add metatable flag caching and invalidation (design D3); verify tests that adding `__index` after a cached miss is observed, and OOP-chain scripts give correct results
- [ ] 3.2 Implement `__mode` `k`, `v` and `kv` (design D4); verify `WeakTableTests` show entries cleared after their referent becomes unreachable and a Lua↔.NET cycle is collected

## 4. Benchmarks and conclusions

- [ ] 4.1 Run the table benchmarks (array, hash, globals, OOP chains with/without cache, iteration, `binary-trees`) across layouts with `MemoryDiagnoser`, asserting no steady-state allocations for get/set on existing keys; record in `RESULTS-tables.md`
- [ ] 4.2 Run the same scripts on the competitors and under the NativeAOT harness; verify the publish has no trim/AOT warnings and record ratios in `RESULTS-tables.md`
- [ ] 4.3 Write the recommendation (layout, metatable caching, weak tables, requirements on the value type and on generated table views); verify every claim cites a benchmark or test

## Workflow follow-up

- Land through a PR titled like `perf(runtime): spike table layout`.
- Archive once `RESULTS-tables.md` is reviewed.
