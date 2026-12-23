# Tasks

## 1. Vendoring and runner

- [x] 1.1 Download `lua5.1-tests.tar.gz` from https://www.lua.org/tests/, check its SHA-256 against `49e4ca6561f82ea605908c5041ab5fad66ed9930fa0686675bd51b02767f18ad`, and vendor its files under `tests/lua5.1-tests/` with `LICENSE` (Lua's MIT text), `README.md` and a hash manifest (design D1); verify `SuiteManifestTests` passes and fails after a one-byte edit in a scratch copy
- [x] 1.2 Write `OfficialSuite` (no xUnit, so the NativeAOT harness can compile it) and `OfficialSuiteTests`: one test per file and tier, `_U` and `all.lua`'s setup reproduced, the libraries and hermetic ports of D2; verify a file that raises fails its test with the error, and a passing file leaves nothing outside its temporary directory
- [x] 1.3 Implement the skip list with hashes, categories and in-memory blanking (D3); verify `SkipListTests`: a moved entry fails, a category outside the set fails, blanking that breaks compilation fails with a clear message, and the whole-file `internal` skips for `api.lua` and `code.lua` and the `standalone` skip for `main.lua` show their reasons (`checktable.lua`'s users run and pass without `testC`, so they aren't skipped)

## 2. Making the suite pass

- [x] 2.1 Run every file and triage each failure as a bug or a categorised skip (D3, D8); verify the triage list, with each bug's file and line, is in the PR description
- [x] 2.2 Fix the language and base-library failures (`constructs.lua`, `calls.lua`, `closure.lua`, `locals.lua`, `vararg.lua`, `nextvar.lua`, `events.lua`, `errors.lua`, `literals.lua`, `big.lua`, `verybig.lua`), each with a recorded conformance script; verify those files pass on every tier
- [x] 2.3 Fix the library failures (`strings.lua`, `pm.lua`, `sort.lua`, `math.lua`, `files.lua`, `attrib.lua`, `db.lua`), each with a recorded conformance script; verify those files pass on every tier
- [x] 2.4 Decide `gcinfo` and `newproxy` from `gc.lua`'s use (D4), implement them if needed, and get `gc.lua` passing with `gc` skips for `__gc`; verify `gc.lua` passes, `ReachabilityTests` is updated, and the decision is in the decision log

## 3. Memory budget

- [x] 3.1 Spike the three release strategies of D5 on a branch: charge points in tables, strings, threads, closures and library buffers, and each strategy's accounting; verify a decision-log entry with `ScriptBenchmarks` and `FrameWorkloadTests` costs (full job, engine R14), each strategy's results on the attack list, and the choice with open question 1's default
- [x] 3.2 Implement the chosen budget and `LuaEngineOptions.MaxMemory` (D5); verify `MemoryBudgetTests` for each charge point and the option's validation, and every allocation test and frame budget unchanged
- [x] 3.3 Write `MemoryAttackTests` with every attack of D6, inside `pcall`, coroutines and metamethods (testing R11); verify each ends in "not enough memory" with a usable engine, and the dropped-engine scenario; move enforcement.md's "memory attack tests" row to "Checked"

## 4. Hash flooding

- [x] 4.1 Build `spikes/hash-flooding/` with approaches (a)–(d) of D7 and its decision benchmark; verify `RESULTS.md` with honest-workload and attack numbers, and D-055 updated with the answer and its evidence (a fifth approach was chosen; its honest cost was measured on the product code with three alternating medium-job rounds, not a full job, because the machine was shared: D-082)
- [x] 4.2 Implement the chosen defence in the runtime's table code (engine R2, shared by every tier); verify `HashFloodingTests` (the crafted-keys and deterministic-order scenarios, across two processes) and `TableBenchmarks` before and after

## 5. Closing M2

- [x] 5.1 Run the suite and the whole conformance corpus through the NativeAOT harness, and add the suite to CI's `aot` job (D9); verify the harness output equals the JIT's and the job passes with no AOT or trim warnings
- [x] 5.2 Run the M2 benchmark set with a full job on the JIT and through the harness under NativeAOT, against MoonSharp, NLua and Lua-CSharp; verify `docs/benchmarks/m2.md` has time and allocations per script, names every script where looah is slower with its cause, and the suite's counts per tier and category
- [x] 5.3 Update enforcement.md (the official-suite, memory-attack and path-escape rows to "Checked"), `docs/embedding.md` (the full standard library and how to open each part), and CLAUDE.md's direction (M2 done); verify the samples run as tests and `openspec validate --all --strict` passes
- [x] 5.4 Verify the whole solution's tests pass on Linux and Windows in CI, the suite on every tier, and no file under `tests/lua5.1-tests/` differs from the manifest
