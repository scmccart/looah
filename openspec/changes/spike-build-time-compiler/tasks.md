# Tasks

## 1. Setup

- [x] 1.1 Add `BuildTime.Generator` (netstandard2.0, packing the mini-vm front end), `BuildTime.Sample` (net10.0 host with `.lua` AdditionalFiles, `PublishAot`), `BuildTime.Tests` and `BuildTime.Benchmarks` to `spikes/mini-vm/Spike.slnx`, and `RESULTS-buildtime.md` with sections for speedup, build/IDE cost, integration, typed facade, binary size and recommendation; verify the solution builds

## 2. Generator

- [x] 2.1 Implement the pipeline from `.lua` AdditionalFiles to an equatable IR model with `LUA2xx` syntax diagnostics (design D1); verify generator tests via `CSharpGeneratorDriver` for a valid chunk, a syntax error with file/line, and `Cached` steps after an unrelated edit
- [x] 2.2 Lower the IR to C# (design D2) and register chunks via `[ModuleInitializer]`; verify `ConformanceTests` pass with every corpus script compiled at build time

## 3. Integration

- [x] 3.1 Implement resolver precedence (mods → compiled → interpreted) and mixed calls (design D3); verify `ResolverTests` that a runtime-supplied override replaces a compiled module and compiled↔interpreted calls work
- [x] 3.2 Embed bytecode and resume generated frames in the interpreter after a yield; verify `BuildTimeYieldTests` and record binary-size overhead in `RESULTS-buildtime.md`
- [x] 3.3 Generate the typed module facade from LuaLS annotations (design D4); verify a test calls a Lua module through the typed facade and an unannotated function gets an informational diagnostic; record whether it is worth keeping in `RESULTS-buildtime.md`

## 4. Measurements and conclusions

- [x] 4.1 Run the differential corpus (compiled vs interpreted); verify identical outputs
- [x] 4.2 Benchmark build-time compiled vs interpreter vs IL tier (JIT), and compiled vs interpreter under NativeAOT, with `MemoryDiagnoser`, asserting zero steady-state allocations; record in `RESULTS-buildtime.md`
- [x] 4.3 Measure clean/incremental build time and single-file regeneration time for the 50-file sample (design D5), and front-end parse speed on netstandard2.0 vs net10.0; record in `RESULTS-buildtime.md`
- [x] 4.4 Verify the NativeAOT publish of `BuildTime.Sample` has no trim/AOT warnings; write the go/no-go recommendation and its requirements on the M1 front end in `RESULTS-buildtime.md`, each claim citing a benchmark or test

## Workflow follow-up

- Land through a PR titled `test(generators): spike build-time Lua compiler` (spikes land as `test`, D-002).
- Archive once `RESULTS-buildtime.md` is reviewed.
