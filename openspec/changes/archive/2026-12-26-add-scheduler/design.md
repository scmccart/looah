# Design

## Context

The spike's scheduler (D-028) showed the model: 10,000 parked coroutines cost 8 ns per tick when none is due, and all Lua runs on the host's thread. The product has yields from host functions (`Yield(values, then)`, D-069), whose continuation has no state object, and pooled threads for `coroutine.wrap` (D-040).

## Decisions

### D1. The host pumps

`Tick(seconds)` advances the scheduler's own clock and resumes, in this order: jobs whose task is done, jobs whose time has come, and jobs that yielded in an earlier tick. `RunPending()` does only the first. The scheduler reads no clock (pure-core R1), so a replay with the same ticks is the same, tasks aside.

Each pump first looks at the tasks that jobs wait for, in the order they began to wait, and takes out the jobs whose task is done. A callback on the task would save that look, but it keeps a stopped job for as long as the task runs, and for a task with `RunContinuationsAsynchronously`, such as `RunAsync`'s own, it runs on the thread pool, too late for a tick that follows at once. The only thing another thread touches is a concurrent queue of jobs whose token was cancelled.

A job that yields or waits again during a tick isn't resumed again by the same tick. `wait(0)` is the next tick. So a tick ends if its jobs do.

`Tick` inside a job, or inside any Lua call, is an `InvalidOperationException`: jobs would nest.

### D2. A job is a thread with a slot

An internal field of `LuaThread` points to its job, so finding it neither needs a dictionary nor makes the thread visible. A job's thread is reused when it ends, as that of `coroutine.wrap` is, if no script has seen it.

A script can get a job's thread with `coroutine.running()`, and resume it from elsewhere while it waits. `wait` would then return early, and the timer would wake the job at some later yield. So only the scheduler resumes a job: `coroutine.resume` gives "cannot resume scheduled coroutine", as for one that is running.

What waits in a queue is the job, not its thread, so a stopped job's timer can't wake another job that has its thread by now.

### D3. Waiting needs a job

`wait`, or a call of an async method whose task isn't done, is a Lua error outside a job: "can only wait in a scheduled coroutine". This includes a coroutine that a job itself resumes. To let that yield pass through to the scheduler would change what `coroutine.resume` returns.

A task that is done already gives its result at once, anywhere, without a yield.

### D4. Awaiting a task

`Await<T, TMarshaler>(task)` stores the task in the job, yields, and names a static continuation, which converts the result. So an await allocates nothing. The wait counts once the coroutine has yielded with that continuation: a host function that asks for it and then throws leaves nothing asleep. A failed task raises its exception as a host function's would (D-061), so `pcall` catches it. A cancelled one raises its `TaskCanceledException`.

A generated function converts its arguments, calls the method, and returns `c.Await(…)`. The `context` it had is gone when the task ends, so the result is converted with that of the continuation. A `ValueTask` that isn't done becomes a `Task`. An operator that returns a task is refused (LUA005), as .NET code waits for its result.

### D5. Errors of a job

Nobody waits for a job that `Start` began. Its error goes to `HandlerError`, as a handler's does (D-093), and with no such option it is thrown from the `Tick` or `Start` that ran it. The other jobs keep their places and run at the next tick.

`RunAsync` gives the error to its task, and never to `HandlerError`.

### D6. The task of `RunAsync`

The result is converted on the host's thread, before the task is completed. Code after the host's `await` never runs inside `Tick`: it runs on the `SynchronizationContext` the host awaited on, or else on the thread pool, where it must not use the engine. `docs/embedding.md` says so.

### D7. Stopping

`Start` returns a `LuaJob` with `IsDone` and `Stop()`. A stopped job never runs again: its frames are dropped, and as in Lua 5.1 nothing in it runs for that. A job can be stopped by a function it calls, as when a creature's script removes the creature. It then goes on until it next waits, and ends there.

`RunAsync` takes a `CancellationToken` for the same. A token can be cancelled on any thread, so that only has the next pump stop the job. The task of a stopped job is cancelled.

Disposing the engine stops all jobs. A .NET task they waited for goes on, and its result is dropped.

### D8. Bounds

- Only the host starts jobs, so their number is the host's.
- A job is in one list at a time, and leaves it when it ends. Timers of stopped jobs are cleared for many at once, before they outnumber the live ones, but for a fixed few.
- The scheduler reports its jobs' threads to the memory limit, as a holder does. A result converted for `RunAsync` counts in its conversion, and so does that of an awaited task, which doesn't count before.
- A job's resumes count as calls from .NET do. A job inherits the count hook of the main thread as any coroutine does, when it starts, and those with the same hook share its countdown (D-075).

## Risks

- **A task that never completes** keeps its job for ever. The host sees it in `Count`, and can stop it.
- **A host that blocks on `RunAsync(…).Result`** on the pumping thread deadlocks, as with any single-threaded loop. Documented.
