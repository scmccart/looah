# Tasks

## 1. Setup

- [x] 1.1 Add `IlTier`, `IlTier.Tests` and `IlTier.Benchmarks` to `spikes/mini-vm/Spike.slnx`, and `RESULTS-iltier.md` with sections for speedup, compile cost, mixed calls, yields, tier-up policy, gating, and contract requirements; verify the solution builds

## 2. Compiler

- [x] 2.1 Translate the register bytecode to `DynamicMethod` IL with the shared-stack register variant (design D1a); verify `ConformanceTests` pass with every function compiled at first call
- [x] 2.2 Add the IL-locals register variant (design D1b) with write-back before calls/yields/errors; verify `ConformanceTests` pass on it
- [x] 2.3 Implement mixed calls through the closure entry point (design D2); verify tests for compiled→interpreted and interpreted→compiled recursion, and benchmark crossing overhead; record in `RESULTS-iltier.md`

## 3. Yields, tier-up and gating

- [x] 3.1 Implement yield across compiled frames resuming in the interpreter (design D3); verify `TierYieldTests` where a compiled function's callee yields and resumption completes correctly in the interpreter, for both register variants
- [x] 3.2 Add call and back-edge counters with inline vs background compilation (design D4); verify a test that a hot function gets compiled at the threshold and results are unchanged, and record warm-up curves and compile costs in `RESULTS-iltier.md`
- [x] 3.3 Gate the tier behind `[FeatureSwitchDefinition]` and `[RequiresDynamicCode]` (design D5); verify the NativeAOT publish has no warnings, the trimmed output contains no `IlTier` types, and the AOT harness runs interpreter-only with correct results

## 4. Benchmarks and conclusions

- [x] 4.1 Add the four-mode differential run of the conformance corpus (design D6); verify identical outputs across modes
- [x] 4.2 Benchmark interpreter vs tiered vs always-compiled (both variants) on the mini-vm scripts, plus competitors, with `MemoryDiagnoser`, asserting zero steady-state allocations in compiled `fib` and loops; record in `RESULTS-iltier.md`
- [x] 4.3 Write the recommendation (register variant, yield strategy, tier-up policy, gating) and the requirements on the M1 register/frame/call contract in `RESULTS-iltier.md`; verify every claim cites a benchmark or test

## Workflow follow-up

- Land through a PR titled `test(vm): spike tiered IL compiler` (spikes land as `test`, D-002).
- Archive once `RESULTS-iltier.md` is reviewed.
