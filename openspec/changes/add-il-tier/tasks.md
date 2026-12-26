# Tasks

## 1. Runtime

- [ ] 1.1 Add the contract (`CompiledFunction`, `CompiledResult`, `LuaRuntimeCompiler`), `LuaEngineOptions.Compiler` and the counter and compiled code on `LuaProto` (design D1, D4, D8); verify `MemoryLayoutTests` still passes and the layer test lists the runtime's friend assemblies
- [ ] 1.2 Add the `Tiered` form of the loop: entering compiled code, counting calls and iterations (D2, D3); verify with a compiler that only records requests that thresholds, scaling by length and asking again work, and that the other two forms are unchanged
- [ ] 1.3 Add `CompiledOps` with a helper per instruction, sharing slow paths with the loop (D7), and the bound on nested compiled frames (D6)

## 2. Compiler

- [ ] 2.1 Emit every instruction, the entry `switch` and the exits (D1, D2, D7); verify a test compiles each opcode, and a data word after `SETLIST` isn't read as an instruction
- [ ] 2.2 Add `LuaIlCompiler`: compiling inline or in the background, the queue, the length limit and the limit on compiled code (D5); verify tests for each, and that dropped functions make room
- [ ] 2.3 Add the feature switch and the guard (D8)

## 3. Proof

- [ ] 3.1 Add the compiler to `Tier.All`, compiling at the first call and also at low thresholds; verify the corpus and the official suite pass on each
- [ ] 3.2 Run the interpreter's fixtures, metamethod, coroutine, collection, dead-slot, hook, containment and memory tests on the compiler as well; verify all pass
- [ ] 3.3 Add tests for moving between tiers: loops entered midway, yields through compiled frames, hooks set from compiled code, recursion on a 256 KB stack, errors through compiled frames, and no allocation in steady state
- [ ] 3.4 Run the NativeAOT harness with the guarded compiler; verify equal output, no warnings, and that the compiler isn't in the binary
- [ ] 3.5 Measure `ScriptBenchmarks` for the interpreter before and after, and for the compiler (engine R14); verify the interpreter is within noise, and record the numbers

## 4. Closing

- [ ] 4.1 Update `engine.md`, `enforcement.md`, `docs/embedding.md`, CLAUDE.md's description of the tiers, D-032, D-033, D-034 and D-042, and add a decision-log entry; verify the samples run as tests and `openspec validate add-il-tier --strict` passes
