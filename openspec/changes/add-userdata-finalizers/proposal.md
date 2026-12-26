# Proposal

## Why

Lua 5.1 runs a userdata's `__gc` metamethod once the userdata is garbage (§2.10.1). looah never does. A file that a script drops stays open until the engine is disposed, `newproxy(true)` with a `__gc`, a common 5.1 idiom for noticing that a table has died, does nothing, and six parts of the official suite are skipped.

## What Changes

- **A userdata's `__gc` runs** after .NET has collected the userdata, with the userdata as its argument, once. It runs on the engine's thread, never on .NET's finalizer thread.
- **It runs when** a script calls `collectgarbage`, when the host collects, pumps the scheduler or calls the new `LuaEngine.RunFinalizers()`, and when a script makes another userdata with a `__gc` while some wait.
- **`collectgarbage` raises a handler's error** in its caller, as 5.1's does. Elsewhere the error goes to `HandlerError`, or with none set to the code that was running.
- **Files close when they are dropped.** A script that has reached the open-file limit has .NET collect before `io.open` is refused.
- **A userdata with a `__gc` stays a key of weak tables** until its handler has run (§2.10.2).

**Milestone:** M3, 6 of 6.

**Out of scope:**
- `__gc` for tables (5.2)
- `__gc` for objects bound with `[LuaObject]`: a .NET object's life isn't Lua's
- running handlers when the engine is disposed

## Capabilities

### New Capabilities

- `userdata-finalizers`: when `__gc` handlers run, on what thread, and where their errors go.

### Modified Capabilities

- `base-library`: `collectgarbage` runs handlers.
- `io-library`: dropped files close.
- `weak-tables`: keys that wait for their handler.

## Impact

- Code: a sentinel object and its queue in `Looah.Runtime`, `LuaUserdata`, `WeakStore`, the interpreter's way out of its loop; `newproxy`, `collectgarbage` and `io` in `Looah.StdLib`.
- New public API: `LuaEngine.RunFinalizers()`, `LuaEngine.KeepForFinalizer(LuaUserdata)`, `LuaCallContext.CollectThen(LuaContinuation, bool raiseErrors = false)`.
- A userdata grows by 8 bytes.
- Decisions: D-097. It completes D-031, and changes D-073, D-077, D-079 and D-081.
