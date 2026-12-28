# Coroutines and jobs

## Jobs: scripts that wait

A `LuaScheduler` runs functions as jobs. In a job, `wait(seconds)` sleeps, and a bound method that returns a `Task` looks like an ordinary call:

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

- **Call `Tick(seconds)` once a frame.** It is the only clock: pass 0 while the game is paused. Lua runs only inside `Start`, `RunAsync`, `Tick`
  and `RunPending`, on the thread that calls them.
- **Open the scheduler** as a library to give scripts `wait`. Tasks can be awaited without it.
- **`Start(function)`** is for a job without a result. Its errors go to `HandlerError`. **`RunAsync<T>`** gives a task.
- **Don't block on that task** with `Result` or `Wait()` on the thread that ticks: it would wait for ever.
- **After `await scheduler.RunAsync(…)`,** code may run on the thread pool, where it must not use the engine.
- **Only jobs can wait.** Elsewhere, also in a coroutine that a script made, a method whose task isn't done raises "can only wait in a scheduled coroutine".
- **`LuaJob.Stop()`** ends a job. Disposing the scheduler or the engine stops all.
- **With `LuaEngineOptions.TimeLimit`,** each `Tick`, `RunPending`, `Start` and `RunAsync` has the whole limit, and the jobs it runs share it. The job
  that is running when it is up is stopped, though others used the time. Be ready to catch `LuaTimeLimitException` there. See the
  `looah-sandboxing` skill.

## Coroutines by hand

For a script that yields once a frame, without a scheduler:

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

A host function yields with `return c.Yield(values, then)`, and awaits a task in a job with `return c.Await(task)`.
