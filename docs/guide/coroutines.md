# Coroutines and jobs

## Run coroutines

A coroutine is a `LuaThread`. The host makes one from a function, resumes it, and reads what it yielded or
returned; `LuaResumeResult` says which, or carries the error, so no exception is thrown. A game resumes its scripts
once a frame. Coroutines need no .NET threads, and a resume and yield allocate nothing.

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
LuaFunction script = engine.LoadOrThrow("for i = 1, 3 do coroutine.yield(i * 10) end return 'done'", "@steps.lua");
LuaThread thread = engine.CreateThread(script);
Span<LuaValue> results = new LuaValue[1];
while (thread.Status == LuaThreadStatus.Suspended)
{
    LuaResumeResult r = thread.Resume([], results);
    Console.WriteLine($"{r.Kind} {results[0]}"); // Yielded 10, Yielded 20, Yielded 30, Completed done
}
```

A coroutine may yield anywhere in Lua code, including inside `pcall`, metamethods and `for` iterators, which PUC-Rio
5.1 refuses. It can't yield through .NET code that is waiting for Lua to return, such as a host function's `c.Call`, or
`load` waiting for its reader function: that raises "attempt to yield across a .NET call boundary", which a script can catch.

A host function can yield too, and continue when the coroutine is resumed. `c.Yield(values, then)` returns the marker
the function must return; `then` runs in its place with the resume's values as the last `count` values pushed. Values
pushed before the yield are still there, so they can carry its state.

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.SetGlobal("ask", engine.CreateFunction("ask", static (ref LuaCallContext c) =>
    c.Yield([c[0]], static (ref LuaCallContext c, bool succeeded, int count) =>
        c.Return(c.Pushed(count)[0]))));
LuaFunction script = engine.LoadOrThrow("return 'hello, ' .. ask('name?')", "@greet.lua");
LuaThread thread = engine.CreateThread(script);
Span<LuaValue> results = new LuaValue[1];
thread.Resume([], results);
Console.WriteLine(results[0]); // name?
thread.Resume([engine.CreateString("Ada")], results);
Console.WriteLine(results[0]); // hello, Ada
```

## Jobs that wait for time and for .NET

A `LuaScheduler` runs functions as jobs: coroutines that sleep until a time comes or a .NET task is done. A method that
returns a task needs nothing else. The script calls it like any other, and goes on with its result:

```csharp
[LuaModule("world")]
public partial class World(Func<string, Task<int>> load)
{
    [LuaMember]
    public Task<int> LoadLevel(string name) => load(name); // or an async method
}
```

```csharp
var file = new TaskCompletionSource<int>();
var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
var scheduler = new LuaScheduler(engine);
engine.Open(new World(name => file.Task), scheduler);
LuaFunction script = engine.LoadOrThrow(
    """
    local enemies = world.load_level("forest") -- until the task is done
    wait(2)                                    -- until two seconds have passed
    return enemies
    """,
    "@intro.lua");
Task<int> intro = scheduler.RunAsync<int>(script);
scheduler.Tick(0.5);  // once a frame, with the time since the last one
file.SetResult(3);    // any thread may complete a task
scheduler.Tick(0.5);  // now the script goes on, and sleeps
Console.WriteLine(intro.IsCompleted); // False
scheduler.Tick(2);
Console.WriteLine(intro.Result); // 3
```

- **Lua runs only when you pump it:** in `Start` and `RunAsync` until the job first waits, and then in `Tick` and
  `RunPending`, on the thread that calls them. Each of these looks at the tasks that jobs wait for, so it sees all that
  were completed before it, on any thread.
- **`Tick(seconds)` is the only clock.** Pass 0, or don't call it, while the game is paused. `RunPending()` resumes the jobs
  whose task is done, and lets no time pass. Seconds are added up as `double`s, so ten ticks of 0.1 are a little less than
  1, and `wait(1)` then takes eleven.
- **`wait(seconds)` is there if you open the scheduler as a library.** `wait()` lasts until the next tick, and so does a
  `coroutine.yield()` in a job. Tasks can be awaited without it.
- **`Start` is for a job whose result you don't need.** Its error goes to `HandlerError`, and with none set is thrown by the
  call that ran the job. The other jobs stay due.
- **`RunAsync` gives a task.** It fails with the job's error, and is cancelled if you stop the job. Code after your `await`
  of it runs outside `Tick`: on your synchronization context, or else on the thread pool, where it must not use the engine.
  Blocking on the task (`Result`, `Wait()`) on the thread that ticks waits for ever.
- **An exception that no script can catch,** such as a `LuaTimeLimitException`, ends the job that was running. The call that ran
  the job throws it, `Tick` for example, and the task of `RunAsync` fails with it too. A job that awaits that task is stopped by
  it as well.
- **`LuaJob.Stop()` ends a job** without running it again, and a running one when it next waits. A cancellation token given
  to `RunAsync` does so at the next pump. The .NET task a job waits for isn't cancelled.
- **A failed or cancelled task is an error in the script,** which `pcall` catches.
- **Only jobs can wait.** In other code, and in a coroutine that a job made, a method whose task isn't done yet raises "can
  only wait in a scheduled coroutine". The method has been called by then. Only the host starts jobs, unless you give
  scripts a function that calls `Start`. A script can't resume a job.
- **Nor can a job wait while .NET waits for it:** in a comparison function of `table.sort`, a function that `string.gsub`
  calls, an error handler of `xpcall`, or a callback. An operator can't return a task, which is a build error.
- **An async method starts on the engine's thread,** but after its first `await` may be on another. From there it must not
  use the engine, a callback the script passed, or a view of a script's table. A method that returns a task can't have
  `ref`, `out` or `Span` parameters.
- **By hand,** a function returns `c.Await(task)`.
- **A method of a script's table can be a job too,** through an interface whose
  [methods return tasks](tables.md#methods-that-take-time).
- **A job counts against `MaxMemory`** until it ends, and one whose task never completes doesn't end. Stop those that you no
  longer need, or dispose the scheduler or the engine, which stops all.
- **A [time limit](untrusted-scripts.md#a-time-limit) is for each `Tick`,** `RunPending`, `Start` and `RunAsync`, and the jobs that one of them
  runs share it. Whichever job is running when the time is up is stopped, though others used the time. The jobs that weren't
  reached stay due.
- **Set the hook of an [instruction budget](untrusted-scripts.md#an-instruction-budget) before you start jobs.** A job has the hook that the
  main thread had when it started. To renew the budget, set the same function and count again on the main thread: all jobs share it.
