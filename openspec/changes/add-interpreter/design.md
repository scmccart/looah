# Design

## Context

Builds on D-017 (packed register code, one `switch`), D-018 and D-025 (frames in a `CallInfo` array, loop entered from saved state), D-042 (tail calls) and D-019 (PUC-Rio's messages). The mini-vm's `Resumable.cs` is the starting point for ideas. It lacks varargs, open results, most metamethods, environments, line numbers and variable names, and costs up to 11% on call-heavy scripts compared with the simplest loop.

Layer: Runtime only, no new reference. All of `docs/architecture/engine.md` applies, plus types-and-errors R5 and R6. Later tiers reuse the frame contract and helpers defined here (engine R1, R2).

## Goals / Non-Goals

**Goals:**
- A frame contract complete enough that coroutines and compiled tiers add no fields to it.
- Helpers for each operation that a compiled tier can call or inline.

**Non-Goals:**
- Inline caches and superinstructions.
- A public plug-in point for tiers. The IL tier gets access in M4.

## Decisions

### D1. Frames and calls
A `LuaThread` owns `LuaValue[]` and `CallInfo[]`. `CallInfo` holds the closure, base, saved `pc`, expected results, tail-call count and a small `kind` that says what to do with the results when the callee returns. The loop keeps `pc`, base, code and constants in locals and saves `pc` before anything that can throw, call or yield.
- **Varargs:** extra arguments stay below the frame's base, as in Lua 5.1, so `...` costs no allocation.
- **Open results:** the thread's `Top` marks the end of a variable-length list, valid only until the instruction that consumes it, which the IR verifier checks.
- **Call cost:** both of D-025's proposals are tried: a smaller `CallInfo`, and publishing the depth only before operations that can throw.

### D2. Metamethods run as frames
When an operation needs a Lua metamethod, the interpreter pushes a frame for it with a `kind` such as "store in A", "negate and test" or "discard", and carries on in the same loop. Returning finishes the interrupted instruction.
- **Why:** no .NET recursion (engine R3), so deep `__index` functions meet the ordinary call limit. It also makes yielding inside a metamethod possible later.
- **Alternative:** a nested loop per metamethod: simpler, but it recurses and can't yield.
- **Concat chains** keep their progress in registers, not in .NET locals.

### D3. Errors
Lua errors are `LuaException`, thrown by helpers kept out of line. The loop's `catch` finds the innermost protected frame, closes upvalues, clears dead slots and continues there. It rethrows only after leaving the `catch` block, as D-025 requires.
- **What is caught:** `LuaException`, exceptions thrown by host functions (wrapped at the call site), and the overflow errors. Anything else passes through (types-and-errors R6), `OutOfMemoryException` included.
- **Names in messages:** found on demand, by reading the bytecode back from the failing instruction to what loaded the register, plus the prototype's debug names. Nothing is recorded while code runs correctly.
- **Tracebacks** are built when an error leaves the engine or reaches a handler, before frames are dropped, so errors caught without a handler don't pay for them.

### D4. Dead slots
Returning clears the slots above the caller's live registers, up to the highest slot the callee used. This is measured against clearing only at a safepoint (when a collection is requested, and every N calls). If clearing on return costs more than 3% on `fib`, the safepoint is used. Both satisfy engine R10.

### D5. Host API
```csharp
var engine = new LuaEngine(new LuaEngineOptions { MaxCallDepth = 200_000 });
engine.Globals["spawn"] = engine.CreateFunction("spawn", static (ref LuaCallContext ctx) => { … return 1; });
LuaLoadResult loaded = engine.Load(source, "@mod.lua");      // Loaded(function) or Rejected(diagnostic)
LuaValue r = engine.Call(function, arg1, arg2);               // params ReadOnlySpan<LuaValue>, first result
int n = engine.Call(function, args, results);                 // spans; returns the full count
LuaCallResult p = engine.TryCall(function, args, results);    // completed with a count, or failed with an error
```
- One convention for .NET functions from the start: `ref LuaCallContext` (D-026). Yielding is added to the context later without changing the delegate.
- `LuaLoadResult` is a closed class hierarchy. `LuaCallResult` is a struct with a kind, since calls must not allocate.
- **Environments** belong to closures. `Load` takes one, defaulting to the globals.
- **Metatable of a type:** `engine.SetTypeMetatable(LuaType, LuaTable?)`.

### D6. Limits
`LuaEngineOptions` sets call depth (200,000), stack slots per thread (16 million, as in the spike), .NET nesting (200) and string length. Every .NET re-entry increments the nesting count and calls `TryEnsureSufficientExecutionStack`. Error handlers get a small reserve of depth, so a handler can run after a stack overflow.

### D7. Proof on NativeAOT and speed
CI publishes a harness for linux-x64 with warnings as errors and compares its output with the JIT's. Benchmarks use the spike's scripts against MoonSharp, NLua and Lua-CSharp. The harness registers library functions the scripts need, such as `math.sqrt`.

### D8. Failures
- Diagnostics: rejected source, from the front end.
- Lua errors: everything a script does wrong, including reaching a limit.
- Host misuse: a negative limit, use after dispose, a second thread in checked mode. These throw .NET exceptions.

## Risks / Trade-offs

- [Metamethod frames complicate every instruction that can call one] → One table of frame kinds with one completion routine; a test forces a metamethod at every instruction that allows one.
- [Name lookup by reading bytecode is subtle] → Compare messages with PUC-Rio over a recorded corpus.
- [The full language may be slower than the spike's subset] → Gate: no spike script more than 10% slower than the spike's resumable interpreter, or the cause is explained and logged.
- [A runaway loop can't be stopped yet] → Stated in the proposal and the API docs. M2's hook check will have to be measured on the dispatch loop.
- [Memory held by a script isn't limited] → As in PUC-Rio. Documented.
