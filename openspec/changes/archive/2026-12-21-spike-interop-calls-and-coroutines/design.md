# Design

## Context

See proposal.md (Why). The mini VM gives one interpreter loop per coroutine and keeps frames in a managed stack array. That's the property that makes yield and resume a stack switch rather than a thread switch.

## Goals / Non-Goals

**Goals:**
- A call API that allocates nothing per call on the typed paths.
- Coroutines with no threads, including yielding from inside .NET functions and from inside `pcall`.
- An async bridge that works for game loops (no thread pool, runs on the host's thread) as well as for ordinary `async` code.

**Non-Goals:**
- A polished public API. Names are provisional.

## Decisions

### D1. Calling Lua from .NET

- **Untyped:** the caller rents a slice of the coroutine's Lua stack for arguments and results, so nothing is allocated. Results are read from the slice before the next call.
- **Generic `Invoke<…>`:** arguments are marshalled into the rented slice through the marshalers' static abstract interfaces, so calls specialise per type.
- **Generated typed adapters:** `[LuaContract]` on a `partial interface` or `delegate` generates a sealed class that holds the Lua function (or a table of functions, for interfaces) and implements each member as marshal → call → unmarshal.

All three run on AOT, because the generator decides every type at compile time.

*Alternative:* create the delegate with `Delegate.CreateDelegate` or with expression trees at runtime. Rejected because those break under NativeAOT.

### D2. Coroutines on separate stacks

- **A coroutine object** owns a Lua stack, a frame stack and a status.
- **`resume`** runs the interpreter loop on the coroutine's stacks until it returns or yields.
- **`yield` from Lua** saves `pc` in the frame and returns from the loop to the resumer.
- **Resuming** re-enters the loop at the saved frame.

The cost is a loop entry and exit; no .NET stack is captured.

### D3. Yielding across .NET frames: continuations

A .NET function called from Lua can't suspend its own .NET stack, so the API makes yielding explicit.
- **The signature:** a .NET function exposed to Lua has the form `int Fn(LuaCallContext ctx)`. To yield, it returns `ctx.Yield(values, continuation)`, where the continuation is a static delegate or function pointer plus a small state value. When the coroutine resumes, the VM calls the continuation instead of returning into the original .NET frame.
- **`pcall`** is implemented in the VM as a special frame, not as a .NET try/catch around a nested loop, so Lua code inside it can yield.
- **Nested loops:** .NET code that calls Lua and needs its result *synchronously* starts a nested loop. Yielding through that nested loop is an error ("attempt to yield across a .NET call boundary"), matching Lua 5.1's limit for C calls. The continuation API is the documented way around it.

The spike measures the cost of the continuation path, and checks that ordinary non-yielding callbacks pay nothing for it.

### D4. Async bridge

- **Lua awaiting a `Task`:** a .NET function `await(task)` yields with a continuation. The scheduler resumes the coroutine when the task completes, on the host's thread: either through a `SynchronizationContext` the host supplies, or by the host pumping `scheduler.RunPending()` each frame.
- **.NET awaiting a Lua coroutine:** an awaitable that completes when the coroutine finishes, or yields a value, depending on the API.
- **Game-loop scheduler:** coroutines parked on a predicate or timer, checked by `scheduler.Tick(dt)`. Measure the cost per tick for 1,000 to 10,000 parked coroutines.

### D5. Errors

- **Lua errors in .NET:** a Lua error that reaches .NET becomes a `LuaException` holding the error value and a Lua traceback.
- **.NET exceptions in Lua:** a .NET exception thrown in a callback becomes a Lua error value wrapping the exception. `pcall` catches it, and rethrowing it in .NET keeps the original exception as the inner exception.
- **Throwing:** the interpreter raises errors with one exception type, caught at the loop boundary. Measure the cost of `pcall`/`error` round trips, since exceptions are slow in .NET.

### D6. AOT, allocations and tiers

- **AOT:** no runtime code generation; typed adapters are source-generated. The mini VM's AOT harness runs the coroutine and adapter tests.
- **Allocations:** typed and untyped calls allocate nothing per call. Creating a coroutine allocates its stacks (pooling is an option, measured). Resume and yield allocate nothing.
- **Tiers:** the continuation and `pcall`-frame model is the contract the IL tier must keep.

## Risks / Trade-offs

- **[The continuation API is awkward to write by hand]** → Have the generator write continuations for `async` .NET methods exposed to Lua: an `async Task<T>` method becomes a yield plus a continuation. The spike tests one such generated method.
- **[Exceptions for Lua errors are slow]** → Measure. If `error`/`pcall`-heavy scripts suffer, record the cost of an alternative: status codes inside the interpreter, exceptions only at the boundary.

## Migration Plan

None. Removed with `spikes/mini-vm/` after M1.

## Open Questions

None.
