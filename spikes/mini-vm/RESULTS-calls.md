# Spike results: interop calls and coroutines

Change: `openspec/changes/archive/2026-12-21-spike-interop-calls-and-coroutines`. Builds on `spikes/mini-vm` (D-017/D-018, D-021–D-024). Machine: i7-10875H, 32 GB, Windows 11, .NET SDK 10.0.405 / runtime 10.0.16, x64. Competitors: MoonSharp 2.0.0, NLua 1.7.9 (native Lua 5.4), Lua-CSharp 0.5.8.

**Recommendation:**
- **One interpreter loop entered from saved frame state.** Every entry to the loop (a host call, a resume, an error unwound to a `pcall`) starts from the thread's `CallInfo` array, which gives three features at once:
  - coroutines on their own small stacks, with no .NET threads and no captured .NET stack;
  - `pcall` as a VM frame, so Lua code can yield inside it;
  - continuations for .NET functions that yield.
- **What it costs:** up to 11% (Lua→Lua calls) on call-heavy scripts, nothing measurable elsewhere (see [Resumability](#what-resumability-costs)).
- **Call API, three layers over one mechanism:**
  - an untyped call over a slice of the running thread's stack;
  - a generic `Invoke<…>` that marshals arguments straight into that slice;
  - generated adapters for `[LuaContract]` interfaces and delegates.

  None of the three allocates per call. All are 2–6× faster than the competitors' call APIs, which allocate 120–864 B per call.
- **.NET functions take `ref LuaCallContext`** and return a result count, or `ctx.Yield(values, continuation, state)`. A callback that never yields pays nothing for the option: it is as fast as the plain native-function signature.
- **Async through a host-pumped scheduler.**
  - A `Task` completing anywhere only enqueues its coroutine. Lua runs inside `Tick`/`RunPending`, on the host's thread.
  - Generated glue turns an `async Task<T>` method into yield plus continuation.
  - Timers sit in a priority queue, so idle parked coroutines cost nothing per tick.
- **Errors are .NET exceptions inside the interpreter, caught at the loop boundary.**
  - A caught error costs about 2.6 µs. That is slower than native Lua (2.0 µs, through NLua), but faster than MoonSharp and Lua-CSharp.
  - A successful `pcall` costs about 78 ns, which is native speed.
  - Status codes are not worth the complexity at these numbers (see [Errors](#errors)).

## What was built

```
spikes/mini-vm/
  src/MiniVm.Runtime/
    Resumable.cs      the resumable interpreter (Variant.Resumable): packed words, one switch, non-reentrant
                      frames, entered from th.Frames[th.Depth]; Run() unwinds errors to pcall frames
    Engine.Calls.cs   BeginCall/LuaCall (rented stack slice), Call(span), Resume, NewCoroutine, the
                      coroutine library and pcall
    Objects.cs        LuaException(Value, traceback, inner), ContextFunction, LuaCallContext.Yield,
                      Continuation, PCallFunction, LuaThread coroutine state, CallInfo.Flags
  src/Interop.Calls/  LuaMarshal<T> (typeof-folded primitives + registered converters), LuaInvoke
                      (Invoke<…>/InvokeAction<…>), attributes, LuaScheduler (Task bridge, RunAsync, wait/Tick)
  src/Interop.Calls.Generators/   netstandard2.0 incremental generator: [LuaContract] adapters,
                      [LuaExport] → RegisterLua, async methods → Await (yield + continuation); LUAC001/LUAC002
  tests/Interop.Calls.Tests       42 tests: CallTests, ContractTests, CoroutineTests, ContinuationTests,
                      SchedulerTests, ErrorTests, GeneratorTests (3 snapshots, diagnostics, caching)
  bench/Interop.Calls.Benchmarks  CallStyles, ScriptCompetitors, Callbacks, Continuations,
                      ResumableOverhead, SchedulerTick; `check` (every engine computes the same results)
  bench/MiniVm.AotHarness         `calls` mode: 7 self-checks + the calls-bench scripts timed, with a checksum
  corpus/calls-bench  coroutine_pingpong, coroutine_create, pcall_ok, pcall_error, callback
```

The resumable variant also runs the whole dispatch conformance corpus (`ConformanceTests` covers every variant): 313 tests pass across the solution.

**Subset limits:**
- The mini compiler has no multiple-results calls (`f(g())` and `return g()` pass one value), no varargs and no `select`. The tests capture results into locals instead.
- The resumable interpreter does support "all results" frames, for host entry and coroutine bodies, which is what M1's multret needs.
- Generic `for` over a Lua iterator function is not supported, as before.

## Calling Lua from .NET (design D1)

`CallStyles`, ShortRun, one call of `add(a, b)` (1,000 per operation):

| Method | Mean | Ratio | Allocated |
| --- | ---: | ---: | ---: |
| mini-vm untyped `Call(fn, span, span)` | 74 ns | 1.00 | 0 |
| mini-vm `Invoke<double, double, double>` | 53 ns | 0.72 | 0 |
| mini-vm generated delegate adapter | 59 ns | 0.80 | 0 |
| MoonSharp `Script.Call` | 326 ns | 4.41 | 864 B |
| NLua `LuaFunction.Call` | 208 ns | 2.81 | 232 B |
| Lua-CSharp `CallAsync` | 168 ns | 2.26 | 120 B |

- **The typed path is the fastest.** Arguments marshal directly into the rented slots. The untyped span call copies its arguments in and its results out once more.
- **The adapter is `Invoke` plus a delegate call** (and, for interfaces, an `__index`-aware method lookup per call).
- **Zero allocation per call** is asserted in `CallTests.Typed_and_untyped_calls_allocate_nothing` and `ContractTests.Adapter_calls_allocate_nothing`.
- **How a call gets its slots:** `BeginCall` takes slots at `th.Top`. That's the first slot above whatever is running:
  - for a .NET callback called from Lua, just above its arguments;
  - otherwise, the thread's base.

  So .NET→Lua→.NET→Lua nesting works (`Calls_nest_through_dotnet_callbacks`). Results stay valid until the next call on that thread.
- **Marshalling:**
  - `LuaMarshal<T>` folds `typeof(T) == typeof(double)`-style tests per instantiation, so primitives compile to the conversion alone.
  - Other types go through a `LuaConverter<T>` registered once. A generated module initialiser would do this, or a `StaticConverter<T, TMarshaler>` over the generated-marshalers spike's static-abstract marshalers.
  - A failed conversion throws `LuaConversionException` (`number expected, got string`; `number 0.75 has no integer representation`).

**Generated adapters** (snapshots in `tests/Interop.Calls.Tests/Snapshots`):
- **Interfaces:** `[LuaContract] interface IEnemyAi` gives `IEnemyAiLua.Wrap(engine, obj)`.
  - Each method looks itself up through `Ops.Index`, so a class instance with an `__index` metatable works.
  - It is called as `obj:Method(...)`, or `obj.Method(...)` with `PassSelf = false`.
  - `[LuaName]` renames it on the Lua side.
- **Delegates:** `[LuaContract] delegate double Scorer(...)` gives `ScorerLua.Wrap(engine, fn)`, which returns the delegate. The one allocation is at wrap time.
- **Diagnostics:** properties, events, generic methods and ref/out parameters are LUAC001. Exports outside a static partial class are LUAC002.
- **Caching:** an unrelated edit leaves the pipeline cached (`GeneratorTests`).

## Coroutines (design D2)

- **Each coroutine owns its own stacks:** a `LuaThread` with a 48-slot value stack and an 8-frame `CallInfo` array, both of which grow on demand.
- **Resume** sets up frame 0, or delivers the resume values to the pending call, then runs the loop until the coroutine's frame 0 returns or it yields.
- **Yield** saves `pc` (already saved at every call) and returns from the loop.
- **Status** follows Lua 5.1: `suspended`/`running`/`normal`/`dead`. `CoroutineTests` covers values both ways, nesting with `normal` status, dead-coroutine errors, `wrap`, upvalues across suspension, and host-driven `Resume`.

`ScriptCompetitors`, ShortRun:

| Script | mini-vm | MoonSharp | NLua | Lua-CSharp |
| --- | ---: | ---: | ---: | ---: |
| coroutine_pingpong (100k resume/yield via `wrap`) | 18.3 ms | 53.2 ms (2.9×) | 144.9 ms (7.9×) | 37.5 ms (2.1×) |
| coroutine_create (10k created, resumed twice) | 6.2 ms, 18 MB | 1,240 ms (200×), 21 GB | 24.2 ms (3.9×) | 13.9 ms (2.3×), 10.7 MB |

- **One resume/yield round trip from Lua costs about 180 ns.**
  - **From the host** (`Continuations`, `Resume` directly), it is 100–126 ns and allocates nothing. `CoroutineTests.Resume_and_yield_allocate_nothing` asserts that.
  - **NLua's 7.9×** is the P/Invoke boundary plus its marshalling on every `wrap` call, not Lua's coroutines.
- **A coroutine allocates about 1.8 KB.** That's the stacks, the transfer and result buffers, and the closure. Pooling `LuaThread`s would remove most of it, but that is a later optimisation: 10k creations take 6 ms.

## Continuations and pcall (design D3)

- **The convention:** a `ContextFunction` gets `ref LuaCallContext` (arguments, a result span, the engine and thread). It returns a count, or `ctx.Yield(values, continuation, state)`.
- **On resume,** the VM calls the continuation in place of the .NET frame that yielded. Its arguments are the resume values, and its results become the original call's results.
- **A continuation may yield again.** `ContinuationTests` covers yield with and without a continuation, double yields, and errors thrown by a continuation.
- **`pcall` is a frame flag, not a .NET `try`.**
  - A protected Lua call pushes a frame marked `Protected`, whose status slot is the `pcall` slot.
  - `Run` catches the exception outside the loop, walks the frames down to the innermost protected one, writes `false, err`, and re-enters the loop at its caller.
  - Because nothing protected lives on the .NET stack, Lua can yield inside `pcall` and be resumed into it (`Lua_yields_inside_pcall_and_the_pcall_still_catches`).
- **A .NET function called directly by `pcall` may also yield.** The pending call records that it is protected, so an error from its continuation lands in the `pcall` slot (`A_dotnet_function_called_directly_by_pcall_may_yield`).
  - Lua 5.1 refuses this case at a C-call boundary; LuaJIT and Lua 5.2+ allow it. Allowing it fits the project's LuaJIT direction, and it's what makes `pcall(SomeAsyncApi)` work.
- **The limit:** yielding through a *nested synchronous* host call (.NET code that called Lua and waits for its result) raises `attempt to yield across a .NET call boundary`. Lua 5.1 has the same limit for C calls (`Yielding_across_a_nested_dotnet_call_is_an_error`).

**Cost.** Non-yielding callbacks pay nothing for the convention.

`Callbacks`, default job, 100k calls Lua→.NET:

| Callback | Mean |
| --- | ---: |
| `NativeFunction` on the dispatch spike's interpreter (SwitchPacked) | 5.20 ms |
| `NativeFunction` on the resumable interpreter | 4.98 ms |
| `ContextFunction` on the resumable interpreter | 4.59 ms |

- **`ContextFunction` is the fastest** of the three, because it writes results into a span with no clearing pass.
- **Versus the competitors** on the same `callback` script (ShortRun): mini-vm 5.4 ms, Lua-CSharp 7.9 ms (1.5×), MoonSharp 23.7 ms (4.5×), NLua 43.1 ms (8.1×). The competitors allocate 46–54 MB over 100k calls (MoonSharp, NLua).
- **Yielding** (`Continuations`, ShortRun, per resume):

  | How the coroutine yields | Per resume |
  | --- | ---: |
  | Lua `coroutine.yield` | 126 ns |
  | .NET yield without a continuation | 101 ns |
  | .NET yield with a continuation | 106 ns |

  A continuation adds one delegate call.

## What resumability costs

`ResumableOverhead`, default job, the dispatch corpus on the dispatch spike's loop (SwitchPacked) and on the resumable loop:

| Script | SwitchPacked | Resumable, `pcall` tested first | Resumable, closure tested first (kept) |
| --- | ---: | ---: | ---: |
| fib | 32.79 ms | 37.46 ms (+14%) | 36.27 ms (+11%) |
| spectral | 42.15 ms | 51.12 ms (+11%)\* | 46.97 ms (+11%) |
| closures | 17.54 ms | 18.96 ms (+6%)\* | 19.34 ms (+10%) |
| loops | 43.85 ms | 43.17 ms | 43.83 ms (0%) |
| nbody | 143.63 ms | 139.36 ms | 137.51 ms (−4%) |
| strings | 4.22 ms | 4.09 ms | 4.15 ms (−2%) |

\* against the SwitchPacked numbers from the same run (45.86 ms and 17.86 ms). The SwitchPacked column shows the second run's numbers. Run-to-run noise on this laptop is about ±5%.

- **The difference is confined to Lua→Lua calls.** On every call the resumable loop also stores the frame's flags and `th.Depth`, so an error can unwind and a yield can be resumed from the frame array. It must also tell `pcall` apart from an ordinary closure.
- **Fixing the order of tests:** the first version tested for `pcall` before testing for a closure, which put the type test on every call. Testing for the closure first removes it, but the gain was only 3 points on `fib`. The rest is the frame bookkeeping itself.
- **For M1:** narrow the gap by making `CallInfo` smaller, or by keeping `depth` in a local and publishing it only before operations that can throw or yield. If the IL tier compiles hot functions, interpreter call overhead matters less.
- **Elsewhere, the loops are the same code.** The other scripts are within noise.

### Nesting guard (found after merge by a security review)

**The problem:** every .NET-level re-entry nests the .NET stack. That means a host call into Lua (`InvokeAt`) or a resume (including `coroutine.resume` called from Lua). Untrusted code that recursively resumes fresh coroutines, or bounces through a callback that calls back into Lua, could therefore overflow it. A .NET stack overflow can't be caught, so it kills the host process.

**The fix:**
- **Both entries now check two limits:** a nesting counter, `MaxNativeNesting` = 200, like Lua 5.1's `LUAI_MAXCCALLS`, and `RuntimeHelpers.TryEnsureSufficientExecutionStack`. Either failing raises the Lua error `C stack overflow`.
- **The guard alone was not enough.** `Run` rethrew the escaping error from *inside* its `catch` block, so at each level the next exception dispatch ran on top of the previous one. The test still overflowed at about 116 levels.
- **`Run` now decides inside the `catch` but throws after leaving it.** M1 must keep this rule for every loop boundary.
- **Tests:** `ErrorTests.Unbounded_nested_resumes_fail_cleanly_instead_of_overflowing_the_stack` and `Unbounded_host_callback_recursion_fails_cleanly`.

## Async bridge and scheduler (design D4)

- **Lua awaiting .NET:**
  - `[LuaExport] static async Task<double> LoadAsync(string)` generates a `ContextFunction` that calls the method.
  - If the task is already complete, it returns the result with no yield, so it works outside a scheduler too.
  - Otherwise it parks the coroutine on the task and yields. The continuation returns `task.GetAwaiter().GetResult()`, so a faulted task is a Lua error that `pcall` can catch, carrying the original exception.
  - Parking only allocates the task's own continuation: the scheduler's callback is cached once per coroutine.
- **Host thread only:**
  - Task completions enqueue to a `ConcurrentQueue`; `RunPending`/`Tick` drain it on the caller's thread.
  - `SchedulerTests.Lua_resumes_only_on_the_host_thread` runs 4 coroutines × 5 awaits of a thread-pool `Task.Delay` and finds all 40 callbacks on the host thread.
  - A host with a `SynchronizationContext` can post `RunPending` to it. That was not needed for the spike.
- **.NET awaiting Lua:** `RunAsync(fn)` returns `Task<Value[]>` with the coroutine's return values, or its error as a `LuaException`.
- **Game loop:**
  - `wait(seconds)` parks on the scheduler's clock in a `PriorityQueue`.
  - A bare `coroutine.yield()` runs again next tick.
  - `Tick(dt)` resumes what is due, in this order: completed tasks, expired timers, then last tick's yielders.

`SchedulerTick`, ShortRun, one `Tick(0.25)` with N coroutines parked on `wait`, allocating nothing (also asserted in `Tick_resumes_parked_coroutines_without_allocating`):

| N parked | none due | a quarter due (N/4 resumes) |
| --- | ---: | ---: |
| 1,000 | 11 ns | 54 µs (217 ns per resume) |
| 10,000 | 8 ns | 916 µs (366 ns per resume) |

- **An idle parked coroutine costs nothing per tick:** the tick only peeks at the queue.
- **Each wake-up** costs one resume plus a heap pop and push (log N). At 10k parked with 2,500 waking per frame, that is under a millisecond of a 16 ms frame.

## Errors (design D5)

- **Lua→.NET:** an error that leaves Lua is a `LuaException`. Its `Value` is the error value (any Lua value: `error({ code = 42 })` arrives as a table).
  - It also carries `LuaTraceback`, the frames active when it was raised, innermost first.
  - The engine stays usable after an error at any depth.
- **.NET→Lua:** an exception thrown by a callback (native or context, called directly or under `pcall`) becomes a Lua error whose value is userdata wrapping the exception.
  - `tostring` gives the message.
  - `pcall` catches it.
  - When it reaches .NET again, including after `error(err)` rethrows it from Lua, the original exception is the `InnerException` (`ErrorTests`).
- **Cost** (`ScriptCompetitors`, ShortRun):

| Script | mini-vm | MoonSharp | NLua | Lua-CSharp |
| --- | ---: | ---: | ---: | ---: |
| pcall_ok (100k successful) | 7.8 ms | 59.0 ms (7.6×) | 7.8 ms (1.0×) | 22.5 ms (2.9×) |
| pcall_error (10k caught errors) | 25.6 ms, 5.1 MB | 41.9 ms (1.6×) | 20.5 ms (0.8×) | 131.9 ms (5.2×) |

- **A caught error costs about 2.6 µs and 512 B** (the exception), against 2.0 µs for native Lua's `longjmp` behind NLua.
- **Status codes are not worth it:** the alternative the design named (status codes inside the interpreter, exceptions only at the boundary) would gain at most the remaining ~0.6 µs per error, and it would put a check after every operation that can fail. Scripts that throw thousands of errors per frame are not the workload.
- **Revisit** if profiles of real mods show `error`-driven control flow.

## NativeAOT

`bench/MiniVm.AotHarness`, `calls` mode, published with `dotnet publish -c Release -r win-x64`:

- **The publish is clean:** no trim or AOT warnings. The generated adapters and `[LuaExport]` glue are plain code, and nothing reflective runs.
- **All 7 self-checks pass on both builds:** coroutines with `pcall` inside, both adapter kinds, `wait`/`Tick`, the async bridge with a thread-pool task, inner-exception preservation with traceback, and `pcall` of a yielding .NET function. The checksum is `1C49527926820C33` in both.

Stopwatch medians of 7 runs. These numbers are indicative only; the BDN figures above are the measurements:

| Script | JIT | NativeAOT |
| --- | ---: | ---: |
| coroutine_pingpong | 34.86 ms | 23.03 ms |
| coroutine_create | 7.99 ms | 7.65 ms |
| pcall_ok | 8.62 ms | 9.53 ms |
| pcall_error | 44.56 ms | 13.94 ms |
| callback | 7.34 ms | 6.21 ms |

- **Exceptions are much cheaper under NativeAOT:** about 1.4 µs per caught error, against 2.6 µs under the JIT (BDN). This also helps the case for keeping exceptions.

## Contract for the IL tier

What compiled code must keep so interpreted and compiled frames mix:
1. **Frames live in the thread's `CallInfo` array**, not on the .NET stack, whenever compiled code can yield or be unwound by `pcall`. A compiled function that never yields or calls `pcall` may keep its locals in .NET locals, but it must spill to its frame before any call that can yield.
2. **Errors are .NET exceptions** carrying a Lua value. Compiled code must not catch them except to spill state. `pcall` stays a frame flag that the outer loop's catch resolves.
3. **.NET calls use one convention:** `ContextFunction` (`ref LuaCallContext`), with yields expressed as continuations. Compiled callers treat a yield marker as "return to the loop".
4. **A function that can yield** (it calls `coroutine.yield`, or an unknown function, inside a coroutine) is either left to the interpreter, or lowered as a state machine that resumes from `pc` in its frame. The interpreter fallback is always correct.
