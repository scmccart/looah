# Design

## Context

The interpreter already keeps all state in frames, runs metamethods as frames, and has "call, then continue" for host functions (`add-interpreter` D1 and D2, `add-base-library` D2). This change adds suspension. It builds on D-025, D-026, D-027, D-040, D-041 and D-043; D-028's scheduler waits for M3.

Layers: Runtime, and StdLib for the `coroutine` table. Rules: engine R1, R3, R5, R8 and R10; host-ports R9. Only the interpreter tier exists, but suspension uses nothing beyond the shared frame, so later tiers inherit it.

## Goals / Non-Goals

**Goals:**
- Suspension with no change to the frame contract.
- A public yield and resume API that M3's scheduler can be built on without internals.

**Non-Goals:**
- Resuming on several .NET threads. An engine is still used by one thread at a time.

## Decisions

### D1. A coroutine is a `LuaThread` with its own small stacks
Stacks start small (32 values and 4 frames) and grow as needed. `resume` enters the loop for that thread as a nested .NET call, counted toward the nesting limit. `yield` saves the frame and returns from the loop.
- **Alternative:** switch threads inside one loop, so that resumes don't nest. It saves .NET stack, but errors and host calls would have to unwind across threads inside the loop, for a depth no real script needs.

### D2. Yielding is allowed everywhere except across .NET frames
Metamethods, iterators, `pcall` and `xpcall` are frames, so they suspend like any function. Only a .NET function that called Lua synchronously blocks a yield; a per-thread count of such calls decides.
- **Difference from PUC-Rio 5.1:** it raises "attempt to yield across metamethod/C-call boundary" in these cases. LuaJIT 2.1 allows a yield inside `pcall` (checked), and D-026 already chose that behaviour. Conformance scripts that depend on PUC-Rio's refusal are marked with this reason.
- **`coroutine.create` with a host function:** PUC-Rio refuses it and LuaJIT accepts it (checked). looah accepts it, since yielding host functions make it useful.

### D3. Yielding host functions
`ctx.Yield(values, continuation, state)` returns a marker that the function must return. The continuation has the same shape plus the state object, and runs in the host function's frame. Static lambdas and a caller-supplied state avoid allocation.
- **Misuse:** returning without the marker after calling `Yield` throws `InvalidOperationException`.
- **As built (D-069):** `ctx.Yield(values, then)` has no state argument, and `then` is `CallThen`'s `LuaContinuation`. Values the function pushed before yielding stay on its frame and carry its state, so nothing boxes and frames need no extra field.

### D4. Reuse of finished threads
Threads made by `coroutine.wrap` return to a free list (up to 64) when they end, after their slots are cleared and upvalues closed (D-040). A thread that Lua or the host could still hold is never reused: one from `coroutine.create`, one returned by `coroutine.running`, or one made through the host API.
- The two 16-value buffers are inline arrays (D-043).
- **As built (D-069):** the runtime makes `wrap`'s function (`LuaEngine.CreateCoroutineFunction`), so StdLib needs no way to recycle a thread. A thread becomes "visible", and is never reused, when code reads `LuaCallContext.Thread` while it runs, which is what `coroutine.running` does. Threads start with 32 slots and 4 frames, and need no inline buffers.

### D5. Typed calls
`function.Invoke<T1, …, TResult>(…)` writes converted arguments straight into rented stack slots (D-027). `LuaConvert<T>` holds the conversion: built-in types are resolved by `typeof(T) ==` checks that the JIT and the AOT compiler fold; others come from a registry on the engine.
- **Tuples:** two and three results convert to value tuples.
- **Enums:** converted through their underlying type with `Unsafe.As` after a size check, with no reflection.
- **Alternative:** `params object[]`, which boxes (120–864 B per call in the competitors).
- **As built (D-068):** the calls are `LuaEngine.Invoke<…>(function, …)`, since a `LuaFunction` doesn't know its engine. Each argument count from 0 to 8 has a no-result form and one-, two- and three-result forms. Host types use a `LuaConverter<T>` registered with `LuaEngine.RegisterConversion<T>`. Conversions are strict: nothing converts across Lua types.

### D6. Host resume result
`thread.Resume(args, results)` returns a struct, `LuaResumeResult`, with a kind (yielded, completed or failed), a count and the error. It allocates nothing.

### D7. Failures
- Lua errors: bad resumes, yields across .NET, and arguments from a script that don't convert.
- A result that doesn't convert throws `LuaException`, because the script returned the wrong thing.
- A type with no conversion throws `InvalidOperationException`, because the host left it out.

### D8. Closing the milestone
The spike's frame workloads (`particles`, `ui`, `ai`, `events`) run as allocation tests against D-041's budgets and as benchmarks. One report, `docs/benchmarks/m1.md`, covers scripts, calls, coroutines and frame workloads, on the JIT and NativeAOT, against the three competitors.

## Risks / Trade-offs

- [Suspending in the middle of every kind of instruction] → A test forces a yield inside each metamethod kind and iterator, on each instruction that allows one, and compares with the same script without yields.
- [Reusing a thread that is still referenced would corrupt a script] → A flag is set whenever a thread becomes visible, and a stress test keeps references by every route.
- [Generic instantiations grow the NativeAOT binary] → Measure the harness size for typical signatures and record it.
- [D-041's 152 B record budget was set with the spike's table class] → If the combined table is larger, the budget and its reason are updated in the log, not silently.
