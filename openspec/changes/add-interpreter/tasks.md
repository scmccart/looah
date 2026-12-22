# Tasks

## 1. Shared contracts

- [x] 1.1 Define `LuaThread`, `CallInfo` with its frame kinds, `LuaClosure`, upvalues, the runtime prototype loaded from `Proto`, `LuaCallContext` and `LuaUserdata` (design D1, D5); verify the solution builds and the names in `engine.md` match the types
- [x] 1.2 Implement `LuaEngine`, `LuaEngineOptions` and `Load` with environments and refusal of binary chunks; verify `EngineLoadTests` covers the loading scenarios of `host-engine-api`

## 2. Execution

- [x] 2.1 Implement the loop for moves, constants, globals, upvalues, table access, arithmetic, comparison, jumps and numeric `for` on raw values, with each operation in a shared helper; verify `ExecutionTests` for operators and loops
- [x] 2.2 Implement calls, varargs, open results, closures, generic `for` and returns; verify `CallTests` covers adjustment and expansion, and `ClosureTests` covers capture per iteration
- [x] 2.3 Implement tail calls by frame replacement (D-042); verify ten million mutual tail calls complete under default limits
- [x] 2.4 Implement host calls in both directions with `bad argument` helpers; verify `HostCallTests` covers calling and registering, including zero allocation

## 3. Metatables

- [x] 3.1 Implement metamethod frames and their completion (D2) for `__index`, `__newindex` and `__call`; verify `MetatableTests` for chains, `self`, late changes and the endless chain
- [x] 3.2 Implement arithmetic, `__concat`, `__len`, `__unm`, `__eq`, `__lt` and `__le`, and type metatables; verify every `metatables` scenario, and a test that forces a metamethod at each instruction that allows one

## 4. Errors

- [x] 4.1 Implement protected frames, unwinding, handlers and the wrapping of host exceptions (D3); verify `ErrorTests` covers every `lua-errors` scenario on catching, including an injected internal fault
- [x] 4.2 Implement positions and variable names in messages; verify a corpus of at least 80 failing snippets matches messages recorded from PUC-Rio
- [x] 4.3 Implement tracebacks; verify against recorded PUC-Rio text for nested, tail, host and main-chunk frames

## 5. Containment and memory

- [x] 5.1 Enforce call depth, stack size and nesting limits (D6); verify `ContainmentTests` runs every `script-containment` scenario on a 256 KB thread
- [x] 5.2 Implement and measure dead-slot clearing (D4); verify a weak-table test shows objects referenced only by dead slots are collected, and record the choice in D-024
- [x] 5.3 Implement checked mode; verify `CheckedModeTests`

## 6. Proof

- [x] 6.1 Add the NativeAOT harness and its CI job; verify CI publishes it with no warnings and its output equals the JIT's
- [x] 6.2 Benchmark the spike's scripts with a full job against the spike's resumable interpreter, MoonSharp, NLua and Lua-CSharp; verify the 10% gate, and that results are recorded and D-017, D-018 and D-025 updated
- [x] 6.3 Update the enforcement table and write a short host guide, `docs/embedding.md`; verify its code samples compile and run as tests
