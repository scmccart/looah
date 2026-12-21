# Tasks

## 1. Setup

- [x] 1.1 Add a `Flyweights.Benchmarks` project (BenchmarkDotNet plus the frame harness, and a NativeAOT publish profile) to `spikes/mini-vm/Spike.slnx`, add `Microsoft.Extensions.ObjectPool` to the central package versions, and create `RESULTS-flyweights.md` with sections for workloads, candidates, pooling, AOT, competitors and recommendation; verify the solution builds with no warnings
- [x] 1.2 Write `corpus/frames/` scripts (`particles`, `ui`, `ai`, `events`, `interop`) with `init`/`frame` and a final checksum, plus `closure_identity.lua`, and record their PUC-Rio output with `spikes/mini-vm/tools/puc-lua.ps1`; verify the scripts run on mini-vm and give PUC-Rio's checksums (the `interop` script uses the host API and is checked against mini-vm with all options off)
- [x] 1.3 Implement the frame harness (design D1); verify it reports bytes per frame, p50/p99/max frame time, collection counts, pauses and peak heap for one script

## 2. Candidates

- [x] 2.1 Add `EngineOptions` flags (design D2), all off by default; verify the whole mini-vm test suite passes unchanged
- [x] 2.2 Implement F1 table shapes with one-way fallback to layout B (design D3); verify `TableSemanticsTests`, the conformance corpus and the PUC-Rio oracle pass with `TableShapes` on
- [x] 2.3 Implement F2 string flyweights (design D4); verify the conformance corpus passes with them on, and a test shows the cache is bounded and an evicted string is collected (as built: a bounded strong cache, design "As built")
- [x] 2.4 Check closure identity against PUC-Rio (design D5); implement F3 only if PUC-Rio's output permits it, and otherwise record the rejection with the fixture as evidence
- [x] 2.5 Implement F4 coroutine pooling with `ObjectPool` and `FreeList` (design D6); verify tests show a reused thread carries no upvalues, stack values, status or `HostData`, and that a coroutine Lua can still reach is never pooled
- [x] 2.6 F5 buffer pooling: steady-state calls already allocate nothing (D-027), so there is no per-call buffer to pool; measure renting and returning a buffer with `ArrayPool`, `ObjectPool` and a free list instead, and verify the call and interop tests still pass

## 3. Measurements and conclusions

- [x] 3.1 Run the frame harness on every script and configuration (5 repetitions each), plus BenchmarkDotNet `MemoryDiagnoser` runs for each candidate's own operation (shaped field read, intern lookup, pool rent and return); record in `RESULTS-flyweights.md`
- [x] 3.2 Run the frame harness published as NativeAOT and the frame scripts on MoonSharp, Lua-CSharp and NLua; verify the publish has no trim or AOT warnings and record the results
- [x] 3.3 Write the recommendation: adopt or reject each candidate with its conditions, the pooling primitive, per-workload allocation budgets for M1, and what the interop measurements mean for D-030's copy analyzer; verify every claim cites a measurement or test, and add the decisions to `docs/spikes/decision-log.md`

## Workflow follow-up

- Land through a PR titled `test(runtime): spike allocation flyweights and pooling`.
- Archive once `RESULTS-flyweights.md` is reviewed.
