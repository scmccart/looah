# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is benchmark results and a recommendation for M1.

## Why

Interop runs in both directions. The generated-marshalers spike covers Lua calling .NET. This spike covers .NET calling Lua, and the hardest interaction: coroutines. Games drive scripts from .NET (update hooks, event handlers, AI behaviours) and want coroutine-style scripts ("wait 2 seconds, then …") that work with `async` code and game loops.

The calling convention, the frame model and the coroutine design are tied together. If they're designed separately, the calling convention gets retrofitted later.

**The questions:**
- How should .NET call Lua functions: an untyped call with span arguments, or generated typed delegates? And at what cost per call?
- How do coroutines work on the non-reentrant VM, including yielding from inside a .NET function called by Lua?
- How do Lua coroutines and .NET `Task`/`async` connect?

## What Changes

A throwaway spike in `spikes/mini-vm/`, as an `Interop.Calls` project with tests and benchmarks.

- **.NET → Lua calls, three ways:**
  - an untyped `LuaFunction.Call(ReadOnlySpan<Value> args, Span<Value> results)`;
  - a generic `Invoke<T1, TResult>` using the marshalers from the generated-marshalers spike;
  - source-generated typed delegates. An attribute on a `partial` delegate or interface, for example `interface IEnemyAI { void Update(double dt); }`, produces an adapter that calls a Lua function or table.

  Measures per-call overhead and allocations against the competitors' equivalents.
- **Coroutines:**
  - `coroutine.create`, `resume`, `yield`, `status` and `wrap` on the mini VM's non-reentrant frames, each coroutine with its own Lua stack;
  - the cost of create, resume and yield.
- **Yielding across .NET frames.** A .NET function called from Lua can yield the coroutine. That needs a continuation-style API, like the idea behind Lua 5.2's `lua_callk`, designed here from scratch. LuaJIT also allows yielding across `pcall`, so `pcall` must support it.
- **Bridging to async:**
  - a Lua coroutine awaiting a .NET `Task` (yield to a scheduler, resume on completion);
  - .NET awaiting a Lua coroutine through an awaitable;
  - a host-driven scheduler for game loops (resume when the condition holds, once per frame), with no thread pool involved.
- **Errors across the boundary:** Lua errors surface to .NET as a typed exception carrying the Lua value. .NET exceptions surface to Lua as errors that `pcall` can catch. Stack unwinding through mixed frames.
- **`RESULTS-calls.md`** with the numbers and a recommended call API, coroutine model, continuation API and async bridge, as input for the call convention in M1.

**Out of scope:**
- Real threads running Lua concurrently.
- `debug` library hooks.
- The IL tier. The tiering spike settles compiled code and yields, using the model chosen here.

**Ordering:** builds on `spike-interpreter-dispatch` and its non-reentrant frame model. It reuses marshalers from `spike-generated-marshalers` where available, or simple hand-written conversions otherwise.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New, isolated code:** `spikes/mini-vm/Interop.Calls*` plus a small generator for typed delegates. Not released.
- **Feeds M1:** the call convention, the coroutine and continuation model, the async bridge and the error model.
