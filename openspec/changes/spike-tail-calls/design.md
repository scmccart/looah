# Design

## Context

- The mini-vm compiler lowers `return f(x)` to `CALL` then `RETURN`, so a tail call costs a frame like any other call.
- Lua→Lua calls in the non-reentrant interpreters push a `CallInfo` and continue the same loop (D-018). The reentrant variants make one .NET call per Lua call.
- The compiled tiers run a function as `CompiledFunction(LuaEngine, LuaThread) → bool` (returned, or a callee yielded). A compiled caller calls a compiled callee directly as a .NET call (`TierOps.CallClosure`) while the .NET stack has room, and falls back to the interpreter when it doesn't.
- PUC-Rio 5.1 is the oracle (D-019). Its `OP_TAILCALL` reuses the frame, keeps a count of tail calls for tracebacks, and prints `(tail call): ?` in tracebacks.

## Goals / Non-Goals

**Goals:**
- Unbounded tail calls on every back end, with the same results and tracebacks as PUC-Rio.
- A measured cost for the trampoline on ordinary, non-tail call code.
- A `CompiledFunction` contract for M1 that every tier can implement.

**Non-Goals:**
- Making non-tail recursion deeper (D-018's frame limit stays).
- Tail calls through metamethods (`__call` is in scope only as the callee of a tail call).

## Decisions

### D1. What counts as a tail call

`return f(args)`, `return o:m(args)` and `return f(...)` are tail calls. `return (f(x))`, `return f(x), 1` and `return x + f(y)` are not. The compiler emits `TAILCALL A B` with `RETURN A 0` after it, matching PUC-Rio's shape so the IR stays a one-to-one map of 5.1's.

### D2. Interpreters: replace the frame

- Close upvalues at the frame's base, then move the callee and its arguments to the frame's function slot.
- If the callee is a Lua closure, reset the `CallInfo` (closure, base, pc, varargs) in place and continue. The frame's expected result count and its protected flag are kept, so a tail call under `pcall` stays protected.
- If the callee is a .NET function, call it and return its results as `RETURN` would.
- A `__call` callee is resolved first, as for `CALL`.
- Each `CallInfo` counts the tail calls that replaced it, for tracebacks (D5).
- The reentrant variants loop: a tail call to a Lua closure replaces the frame and jumps to the top of the same .NET method.

### D3. Compiled tiers: a trampoline

- `CompiledFunction` returns an outcome: `Returned`, `Yielded` or `TailCall`. For `TailCall` the function has already replaced its frame with the callee's, as in D2, and returned without running it.
- The caller (`TierOps.Call*`, and the interpreter where it enters compiled code) loops: while the outcome is `TailCall`, it runs the frame's new closure, compiled or interpreted.
- Two cheaper options are measured against it:
  - **(a)** functions containing `TAILCALL` aren't compiled;
  - **(b)** compiled code makes a direct .NET call when the stack has room, and returns `TailCall` only past a depth.
- The contract change is the main output. The build-time compiler implements the same outcome, since it shares the contract (D-035).

### D4. Coroutines and errors

- A tail-called function that yields leaves one frame where the original function was, so resume continues in the callee.
- An error in a tail-called function unwinds as if the replaced function had raised it. `pcall` and the error model (D-028) need no change beyond keeping the protected flag (D2).

### D5. Tracebacks

PUC-Rio prints one `(tail call): ?` line per tail call: `a` tail-calling `b` tail-calling `c`, which raises, shows `c` and then two `(tail call)` lines (checked on 5.1.5). Fixtures record PUC-Rio's traceback for a chain of tail calls ending in an error, and every back end must produce the same text.

### D6. Measurement

- BenchmarkDotNet, the default job for close comparisons (D-003), on `fib`, `closures` and a new `tailcalls` bench script, with and without the change, on `SwitchPacked`, `Resumable` and the IL tier.
- For the IL tier, the trampoline against options (a) and (b).
- Allocations must stay at zero for steady-state calls (D-027).

## As built (deviations found while applying)

- **Out of the spike's subset:** mini-vm has no varargs and no `__call`, so `return f(...)` and a `__call` callee aren't tested. Its calls also return fixed result counts, so the scripts put multiple results in locals before printing them.
- **D1:** the parser now keeps a `ParenExpr` around a parenthesized call. The compiler emits `TAILCALL A B 0` followed by `RETURN A 0`. `RETURN` with B = 0 means "as many results as the frame wants", which a non-Lua callee has left at R(A).
- **D2:** a Lua callee replaces the frame through one shared helper (`Ops.ReplaceFrame`). Any other callee is an ordinary call for the frame's result count. The resumable variant re-encodes the instruction as `CALL` for that count, so `pcall`, context functions and yields reuse the call path unchanged. A frame that wants all results (a host or coroutine entry) gets them through `LuaThread.TailResults`. Limitation: `return pcall(f)` in such a frame passes on only the status.
- **D3:** `CompiledFunction` returns `CompiledResult { Returned = 0, Yielded = 1, TailCall = 2 }`, so the IL tier's existing return constants are unchanged. `TierOps.RunCompiled` is the trampoline, and every place that ran a compiled function now goes through it. Options (a) and (b) are `TierOptions.TailCalls` values (`Interpret`, `DirectCall`), for measurement only.
- **D5:** mini-vm's traceback has no line numbers, so tests compare its shape (Lua frames and `(tail call)` lines in order, C frames left out) with PUC-Rio's fixture, in the interpreter and every IL tier mode. LuaJIT 2.1 prints no `(tail call)` lines and puts addresses in tracebacks, so it has no traceback fixture.
- **D6:** the benchmark chains are 100,000 calls deep, inside the frame limit, so the same script also runs on `main`, where every tail call pushes a frame.
- The handler-table and stack variants never supported method calls (`SELF`), so `method.lua` skips them.

## Risks / Trade-offs

- **[The trampoline slows every compiled call]** → The extra outcome is checked only after a call returns, and (b) keeps direct calls for shallow stacks. Both are measured.
- **[Tracebacks lose the replaced frames]** → That's Lua 5.1's behaviour too; the count of tail calls keeps the `(tail call)` marker.
- **[`TAILCALL` changes the IR every tier reads]** → All tiers are in one solution and the differential tests run every one of them.

## Migration Plan

None. Removed with `spikes/mini-vm/` after M1.
