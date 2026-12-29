# Proposal

## Why

A script's behaviour often takes more than one frame: a quest waits for the player, a door opens after two seconds. .NET can await such a function with `LuaScheduler.RunAsync`, but not through a `[LuaContract]` interface, whose members can't return a task. The host then has to declare a `LuaFunction` property, convert the arguments and pass the table itself.

## What Changes

- **Methods of a `[LuaContract]` interface may return `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>`.** The script's function runs as a job, so it can wait, and the task has its result.
- **`RegisterContract` takes the scheduler** that runs those jobs. Registering an interface that has such methods without one is an error at once.
- **Fixed: jobs that start jobs** could escape a time limit, and overflow the stack when one was stopped.

**Out of scope:** a `CancellationToken` parameter, a scheduler for each object, `IAsyncEnumerable`.

## Capabilities

### New Capabilities

None.

### Modified Capabilities
- `generated-contracts`: methods that return tasks.
- `scheduler`: limits hold for jobs that start jobs.

## Impact

- **Changed:** `Looah.Runtime`, `Looah.Generators`, tests, the NativeAOT harness, the guide, the agent plugin and `docs/api.md`.
- **Existing contracts:** the same generated code as before. A body of the interface now runs a due count hook.
