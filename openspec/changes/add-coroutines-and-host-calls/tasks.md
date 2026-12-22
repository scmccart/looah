# Tasks

## 1. Shared contracts

- [ ] 1.1 Add thread states, `LuaResumeResult`, `ctx.Yield` with continuations, and the public thread API (design D1, D3, D6); verify it builds and `ThreadStateTests` covers every status

## 2. Suspension

- [ ] 2.1 Implement resume and yield for Lua functions, with the nesting limit and the .NET boundary check (D1, D2); verify `CoroutineTests` covers passing values, invalid resumes, errors, nested resumes and yields across a host call
- [ ] 2.2 Implement yields inside `pcall`, `xpcall`, metamethods and iterators; verify the test that yields at every instruction and metamethod kind gives the same output as without yields
- [ ] 2.3 Implement yielding host functions and their continuations (D3); verify `YieldingFunctionTests` covers every `yielding-host-functions` scenario
- [ ] 2.4 Verify dropped coroutines are collected and 100,000 suspended ones stay under 2 KB each (`CoroutineMemoryTests`)

## 3. Library

- [ ] 3.1 Implement the `coroutine` library and add it to the safe set; verify recorded conformance scripts match, with D2's differences marked by reason, and the reachability list is updated
- [ ] 3.2 Implement reuse of finished threads (D4); verify `ThreadReuseTests` keeps references by every route and that a reused thread shows nothing of its past

## 4. Typed calls

- [x] 4.1 Implement `LuaConvert<T>` for the built-in types and the engine registry (D5); verify `ConversionTests` covers range, nil, enum and unregistered types under the JIT and NativeAOT
- [x] 4.2 Implement `Invoke` for up to eight arguments and up to three results; verify `InvokeTests` covers every `host-calls` scenario, including zero allocation

## 5. Closing M1

- [ ] 5.1 Port the frame workloads as allocation tests against D-041's budgets; verify they pass, or the changed budget is explained in the log
- [ ] 5.2 Run the full benchmark set with a full job on the JIT, and the harness on NativeAOT; verify `docs/benchmarks/m1.md` has time and allocation against MoonSharp, NLua and Lua-CSharp, and names every script where looah is slower
- [ ] 5.3 Extend `docs/embedding.md` with coroutines, yielding functions and typed calls, and update D-026, D-027, D-040, D-041 and the enforcement table; verify samples run as tests
- [ ] 5.4 Verify the whole corpus passes under the JIT and NativeAOT, and that CI covers both

## Workflow follow-up

- Remove `spikes/value-representation` in a separate change once nothing uses it. `spikes/mini-vm` stays until M4, which still needs its IL-tier and build-time compiler work, and `spikes/generated-marshalers` until M3.
