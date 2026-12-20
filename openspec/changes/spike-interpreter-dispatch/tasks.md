# Tasks

## 1. Scaffolding

- [ ] 1.1 Create `spikes/mini-vm/Spike.slnx` with the five projects from design D1 (`MiniVm.Frontend` multi-targeting netstandard2.0 and net10.0); verify `dotnet build -c Release` succeeds for both front-end targets
- [ ] 1.2 Add `RESULTS.md` with sections for front end portability, instruction formats, dispatch, frame models, competitors, AOT and recommendation; verify the headings exist

## 2. Front end and reference interpreter

- [ ] 2.1 Implement the subset lexer and parser (proposal's grammar list); verify `ParserTests` parse every corpus script and reject a malformed one with a position
- [ ] 2.2 Compile to the register IR (design D2) including closures/upvalues and numeric `for`; verify `CompilerTests` snapshot the IR for representative functions
- [ ] 2.3 Implement the first interpreter (register, packed 32-bit, big `switch`, non-reentrant) with a simple table and the chosen value layout; verify `ConformanceTests` pass on the corpus with expected output

## 3. Variants

- [ ] 3.1 Add struct-instruction encoding and the handler-table dispatch (`delegate*`); verify `ConformanceTests` pass on each variant
- [ ] 3.2 Add the stack-based lowering and interpreter; verify `ConformanceTests` pass
- [ ] 3.3 Add the reentrant frame model with a depth guard; verify `ConformanceTests` pass and a deep-recursion test fails cleanly with a Lua error rather than crashing, on both frame models

## 4. Benchmarks and conclusions

- [ ] 4.1 Write the benchmark scripts (`fib`, loops, closures, string building, `nbody`, `spectral-norm`) and run them across variants with `MemoryDiagnoser`, asserting zero steady-state allocations for `fib` and loops; record results in `RESULTS.md`
- [ ] 4.2 Add competitor adapters (MoonSharp, NLua, Lua-CSharp) running the same scripts per design D5; run and record ratios and setup notes in `RESULTS.md`
- [ ] 4.3 Run the programs in `MiniVm.AotHarness` under NativeAOT; verify the publish has no trim/AOT warnings and record AOT vs JIT timings and the `switch` codegen observation in `RESULTS.md`
- [ ] 4.4 Write the recommendation (instruction format, dispatch, frame model, max recursion depth, front-end portability to netstandard2.0) and the frame/register contract draft for the tiers in `RESULTS.md`; verify each claim cites a benchmark or test

## Workflow follow-up

- Land through a PR titled like `perf(vm): spike interpreter dispatch`.
- Keep `spikes/mini-vm/` until the dependent spikes are archived; archive this change once `RESULTS.md` is reviewed.
