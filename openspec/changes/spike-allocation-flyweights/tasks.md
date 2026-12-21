# Tasks

## 1. Setup

- [ ] 1.1 Add a `Flyweights.Benchmarks` project (BenchmarkDotNet plus the frame harness, and a NativeAOT publish profile) to `spikes/mini-vm/Spike.slnx`, add `Microsoft.Extensions.ObjectPool` to the central package versions, and create `RESULTS-flyweights.md` with sections for workloads, candidates, pooling, AOT, competitors and recommendation; verify the solution builds with no warnings
- [ ] 1.2 Write `corpus/frames/` scripts (`particles`, `ui`, `ai`, `events`, `interop`) with `init`/`frame` and a final checksum, plus `closure_identity.lua`, and record their PUC-Rio output with `spikes/mini-vm/tools/puc-lua.ps1`; verify the scripts run on mini-vm and give PUC-Rio's checksums (the `interop` script uses the host API and is checked against mini-vm with all options off)
- [ ] 1.3 Implement the frame harness (design D1); verify it reports bytes per frame, p50/p99/max frame time, collection counts, pauses and peak heap for one script

## 2. Candidates

- [ ] 2.1 Add `EngineOptions` flags (design D2), all off by default; verify the whole mini-vm test suite passes unchanged
- [ ] 2.2 Implement F1 table shapes with one-way fallback to layout B (design D3); verify `TableSemanticsTests`, the conformance corpus and the PUC-Rio oracle pass with `TableShapes` on
- [ ] 2.3 Implement F2 string flyweights (design D4); verify the conformance corpus passes with them on, and a test shows an interned string is collected once unreferenced
- [ ] 2.4 Check closure identity against PUC-Rio (design D5); implement F3 only if PUC-Rio's output permits it, and otherwise record the rejection with the fixture as evidence
- [ ] 2.5 Implement F4 coroutine pooling with `ObjectPool` and `FreeList` (design D6); verify tests show a reused thread carries no upvalues, stack values, status or `HostData`, and that a coroutine Lua can still reach is never pooled
- [ ] 2.6 Implement F5 buffer pooling with both pools; verify the call and interop tests pass and steady-state calls still allocate nothing

## 3. Measurements and conclusions

- [ ] 3.1 Run the frame harness on every script and configuration (5 repetitions each), plus BenchmarkDotNet `MemoryDiagnoser` runs for each candidate's own operation (shaped field read, intern lookup, pool rent and return); record in `RESULTS-flyweights.md`
- [ ] 3.2 Run the frame harness published as NativeAOT and the frame scripts on MoonSharp, Lua-CSharp and NLua; verify the publish has no trim or AOT warnings and record the results
- [ ] 3.3 Write the recommendation: adopt or reject each candidate with its conditions, the pooling primitive, per-workload allocation budgets for M1, and what the interop measurements mean for D-030's copy analyzer; verify every claim cites a measurement or test, and add the decisions to `docs/spikes/decision-log.md`

## Workflow follow-up

- Land through a PR titled `test(runtime): spike allocation flyweights and pooling`.
- Archive once `RESULTS-flyweights.md` is reviewed.
