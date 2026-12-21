# Tasks

## 1. Front end and fixtures

- [ ] 1.1 Write `corpus/tailcalls/` scripts (deep self and mutual tail recursion, a tail-called method, varargs, a .NET callee, `__call`, a tail call inside a yielding coroutine and under `pcall`, the non-tail cases from design D1, and a traceback through tail calls), and record PUC-Rio output with `spikes/mini-vm/tools/puc-lua.ps1`; verify the scripts fail on mini-vm today as expected (stack overflow at depth)
- [ ] 1.2 Emit `TAILCALL` for the cases in design D1; verify a compiler test shows which returns become tail calls and that the existing corpus still passes

## 2. Back ends

- [ ] 2.1 Implement frame replacement in the non-reentrant interpreters (design D2); verify the tail-call corpus matches PUC-Rio on `SwitchPacked`, `SwitchStruct`, `HandlerTable`, `Stack` and `Resumable`
- [ ] 2.2 Implement the loop in the reentrant variants; verify the corpus matches PUC-Rio on both
- [ ] 2.3 Implement the `TailCall` outcome and the trampoline in the IL tier (design D3); verify the corpus matches PUC-Rio with every function compiled at its first call, and the tier's existing tests pass
- [ ] 2.4 Implement the same outcome in the build-time compiler; verify the corpus matches PUC-Rio on generated code, including resuming a yielded tail-called frame in the interpreter
- [ ] 2.5 Count tail calls per frame and print `(tail call)` in tracebacks (design D5); verify the traceback fixture matches on every back end

## 3. Measurements and conclusions

- [ ] 3.1 Run the benchmarks in design D6 (before and after, and the IL tier's options a and b); verify steady-state calls still allocate nothing, and record the results in `RESULTS-tailcalls.md`
- [ ] 3.2 Run the tail-call corpus in the NativeAOT harness; verify the publish has no trim or AOT warnings and the results match the JIT
- [ ] 3.3 Write the recommendation, including the M1 `CompiledFunction` contract; verify every claim cites a measurement or test, and add the decisions to `docs/spikes/decision-log.md`

## Workflow follow-up

- Land through a PR titled `test(vm): spike proper tail calls`.
- Archive once `RESULTS-tailcalls.md` is reviewed.
