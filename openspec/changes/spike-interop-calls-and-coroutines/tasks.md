# Tasks

## 1. Setup

- [ ] 1.1 Add `Interop.Calls`, `Interop.Calls.Generators` (netstandard2.0), `Interop.Calls.Tests` and `Interop.Calls.Benchmarks` to `spikes/mini-vm/Spike.slnx`, and `RESULTS-calls.md` with sections for call APIs, coroutines, continuations, async bridge, errors, AOT and recommendation; verify the solution builds

## 2. Calling Lua from .NET

- [ ] 2.1 Implement the untyped span-based call over a rented stack slice (design D1); verify `CallTests` for argument/result counts, multiple returns, and zero allocations per call
- [ ] 2.2 Implement generic `Invoke<…>` over static-abstract marshalers; verify `CallTests` for typed arguments and conversion errors
- [ ] 2.3 Generate typed adapters for `[LuaContract]` interfaces and delegates; verify `ContractTests` call Lua functions and tables through the adapter and the generator test snapshots its output
- [ ] 2.4 Benchmark the three call styles vs competitors' equivalents with `MemoryDiagnoser`; record in `RESULTS-calls.md`

## 3. Coroutines and continuations

- [ ] 3.1 Implement `coroutine.create/resume/yield/status/wrap` on separate stacks (design D2); verify `CoroutineTests` covering nested coroutines, dead-coroutine errors, values passed through resume/yield
- [ ] 3.2 Implement `LuaCallContext.Yield` with continuations and `pcall` as a VM frame (design D3); verify tests that a .NET callback yields and resumes into its continuation, Lua yields inside `pcall`, and yielding across a nested synchronous call raises the documented error
- [ ] 3.3 Generate a continuation from one `async Task<T>` .NET method exposed to Lua; verify a Lua coroutine calling it suspends until the task completes and receives the result
- [ ] 3.4 Benchmark create/resume/yield and the continuation path, confirming non-yielding callbacks pay nothing extra; record in `RESULTS-calls.md`

## 4. Async bridge and errors

- [ ] 4.1 Implement the scheduler: Lua awaiting `Task`, .NET awaiting a coroutine, and the game-loop `Tick(dt)` scheduler (design D4); verify `SchedulerTests` show resumption on the host thread only, and benchmark `Tick` with 1,000 and 10,000 parked coroutines; record in `RESULTS-calls.md`
- [ ] 4.2 Implement the error model (design D5); verify `ErrorTests` for Lua→.NET `LuaException` with traceback, .NET exception caught by `pcall`, and inner-exception preservation; benchmark `pcall`/`error` round trips and record in `RESULTS-calls.md`

## 5. Conclusions

- [ ] 5.1 Run coroutine, adapter and scheduler tests in the NativeAOT harness; verify the publish has no trim/AOT warnings and results match JIT
- [ ] 5.2 Write the recommendation in `RESULTS-calls.md`: call API, coroutine model, continuation API, async bridge, error model, and the contract the IL tier must keep; verify every claim cites a benchmark or test

## Workflow follow-up

- Land through a PR titled like `test(interop): spike calls and coroutines`.
- Archive once `RESULTS-calls.md` is reviewed.
