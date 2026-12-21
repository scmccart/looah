# Tasks

## 1. Setup

- [x] 1.1 Add `Tables`, `Tables.Tests` and `Tables.Benchmarks` projects to `spikes/mini-vm/Spike.slnx` and a `RESULTS-tables.md` with sections for layouts, semantics, metatable fast paths, weak tables, AOT and recommendation; verify the solution builds
- [x] 1.2 Record PUC-Rio 5.1 reference outputs for the border and traversal cases as fixtures, with the regeneration script; verify fixture files exist and the script is documented in `RESULTS-tables.md`
  - `spikes/mini-vm/tools/puc-lua.ps1` builds PUC-Rio 5.1.5 and wrote `corpus/tables/*.puc` (run by hand, since the automated session was not permitted to download and build it). The traversal and metatables fixtures equal the existing `.expected` files.

## 2. Layouts and semantics

- [x] 2.1 Define `ITableOps<TTable>` and implement layout A (array + `Dictionary`); verify `TableSemanticsTests` (design D2) pass on it
- [x] 2.2 Implement layout B (Lua-style node array); verify `TableSemanticsTests` pass
- [x] 2.3 Implement layout C (open addressing with stored hashes); verify `TableSemanticsTests` pass
- [x] 2.4 Make the mini-vm interpreter generic over `ITableOps` and verify the mini-vm `ConformanceTests` pass with each layout

## 3. Metatables and weak tables

- [x] 3.1 Add metatable flag caching and invalidation (design D3); verify tests that adding `__index` after a cached miss is observed, and OOP-chain scripts give correct results
- [x] 3.2 Implement `__mode` `k`, `v` and `kv` (design D4); verify `WeakTableTests` show entries cleared after their referent becomes unreachable and a Lua↔.NET cycle is collected

## 4. Benchmarks and conclusions

- [x] 4.1 Run the table benchmarks (array, hash, globals, OOP chains with/without cache, iteration, `binary-trees`) across layouts with `MemoryDiagnoser`, asserting no steady-state allocations for get/set on existing keys; record in `RESULTS-tables.md`
- [x] 4.2 Run the same scripts on the competitors and under the NativeAOT harness; verify the publish has no trim/AOT warnings and record ratios in `RESULTS-tables.md`
- [x] 4.3 Write the recommendation (layout, metatable caching, weak tables, requirements on the value type and on generated table views); verify every claim cites a benchmark or test

## Workflow follow-up

- Land through a PR titled `test(runtime): spike table layout` (spike PRs use `test`, not `perf`, so release notes stay empty).
- Archive once `RESULTS-tables.md` is reviewed.
