# Proposal

## Why

With the IR, values and tables in place, looah can run Lua. The interpreter is the tier every platform has and the reference every later tier is compared with, so its frame contract, error behaviour and limits are what the IL and build-time tiers must match.

This is the fourth of the six M1 changes.

## What Changes

- An engine that loads chunks and runs them on the resumable interpreter (D-017, D-025), with closures, varargs, multiple results and proper tail calls (D-042).
- All Lua 5.1 metamethods, and function environments.
- Errors with PUC-Rio's messages and tracebacks, and protected calls.
- A host API to create an engine, load and call Lua functions, and register .NET functions that don't yield.
- Limits on call depth, stack size and .NET nesting.
- NativeAOT publishing in CI, and interpreter benchmarks against the competitors.

**Out of scope:**
- Lua's own functions, `pcall` included: `add-base-library`. This change provides the engine operations they use.
- Coroutines, yielding, and typed or generated calls: `add-coroutines-and-host-calls` and M3.
- Debug hooks and stopping a script that never ends: M2, with the `debug` library, since both need the same check in the loop. Until then a host can't interrupt a runaway loop.
- Compiled tiers: M4.

## Capabilities

### New Capabilities
- `lua-execution`: what running a chunk does: operators, control flow, functions, closures and tail calls.
- `metatables`: which operations consult metamethods, and in what order.
- `lua-errors`: error values, messages, positions, tracebacks and protected calls.
- `host-engine-api`: creating an engine and moving values and calls between .NET and Lua.
- `script-containment`: limits that keep an untrusted script from ending the host process.

### Modified Capabilities

None.

## Impact

- Milestone: M1. Depends on the first three changes.
- Code: `src/Looah.Runtime`, `tests/Looah.Runtime.Tests`, `bench/`, a NativeAOT harness and a CI job for it.
- Public API: `LuaEngine`, `LuaEngineOptions`, `LuaFunction`, `LuaCallContext`, `LuaUserdata`.
- Decision log: D-017, D-018 and D-025 are rechecked on the full language.
