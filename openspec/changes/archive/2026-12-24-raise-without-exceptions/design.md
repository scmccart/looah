# Design

## Context

A .NET function can already return `LuaCallContext.Continue` after asking for a call (D-064) or a yield (D-069). For a yield, the loop leaves at the call instruction with every frame in place, because each call instruction tests `LuaEngine.Interrupted` once a host function returns. Governing rules: engine R1, R3, R5 and R14, types-and-errors R5 and R6.

## Goals / Non-Goals

**Goals:** no exception and no allocation for an error raised by a function and caught in the same loop; no new test on the path of a call that succeeds.

**Non-Goals:** status codes from the operations of the runtime. D-028 rejected them, as every operation that can fail would need a check, and that still holds.

## Decisions

### D1. An error is a third kind of request
`Raise` records the value and returns `Continue`. `RunHost`, which starts every request, looks for a protected frame from the top down to the loop's bottom (`FrameKind.Boundary`).
- **Found:** it sets `LuaThread.Leaving` and `LuaEngine.Interrupted`. The loop leaves as for a yield, and `RunLoops` unwinds with the code it uses for an exception.
- **Not found:** it throws a `LuaException`. The error then has .NET frames to pass, and everything from there on (outer handlers, the traceback, the host) is as before.
- **Alternative:** a separate sentinel to return, which would add a comparison to every host call.

### D2. The function's frame stays until the error is caught
An `xpcall` handler sees the same levels as for a thrown error, so tracebacks match.

### D3. Throwing stays valid
`throw new LuaException(value)`, `Error` and the `Check` functions work as before. They can be called from any depth in a host function, where returning can't.

## Risks

- A path out of the loop that forgets a raised error. → All of them pass `RunLoops`, and `RaiseTests` runs every case with a throwing and a raising function and compares.
