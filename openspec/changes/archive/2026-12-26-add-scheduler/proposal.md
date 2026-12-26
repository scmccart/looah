# Proposal

## Why

Game scripts wait: for two seconds, for the next frame, for a level to load. In Lua that is a coroutine, but somebody must resume it, at the right time and on the right thread. Today each host writes that itself. A host's `async` method can't be called from a script at all: its result is a `Task`, which has no conversion.

## What Changes

- **`LuaScheduler`** runs Lua functions as coroutines, called jobs. The host calls `Tick(seconds)` once per frame, or `RunPending()` if it has no clock. Lua runs only inside these calls and `Start`, on the host's thread.
- **`wait(seconds)`** for scripts, which the host opts into with `engine.Open(scheduler)`. A plain `coroutine.yield()` in a job waits for the next tick.
- **Scripts await .NET.** A bound method that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` looks like any other function to scripts. Its job sleeps until the task is done, and then gets the result, or the exception as a Lua error. Host functions written by hand do the same with `context.Await(task)`.
- **.NET awaits scripts.** `RunAsync<T>(function)` gives a `Task<T>` for a job's result.
- **Jobs can be stopped,** by the host, and all of them are when the engine is disposed.

**Milestone:** M3, 5 of 6, third part.

**Out of scope:**
- contracts (D-095) whose members return a `Task`
- starting jobs from scripts. A host that wants that can offer a function that calls `Start`, with its own limit.
- `IAsyncEnumerable<T>`, and cancelling a .NET task when its job is stopped

## Capabilities

### New Capabilities

- `scheduler`: coroutines that the host drives, which wait for time and for .NET tasks.

### Modified Capabilities

None.

## Impact

- Code: `LuaScheduler`, `LuaJob` and `LuaCallContext.Await` in `Looah.Runtime`; task results in `Looah.Generators`.
- A `Task` result of a bound method was LUA001, and now binds.
- Decisions: D-096. It builds D-028, and the pooled job threads of D-040.
