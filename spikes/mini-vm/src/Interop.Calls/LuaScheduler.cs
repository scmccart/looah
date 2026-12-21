using System.Collections.Concurrent;

namespace MiniVm.Interop;

/// <summary>
/// Drives coroutines for a host (design D4). Everything here runs on the thread that calls <see cref="Tick"/> or
/// <see cref="RunPending"/>: a task completing on the thread pool only enqueues its coroutine, so Lua never runs
/// off the host's thread and needs no locks.
/// <list type="bullet">
/// <item>Lua awaiting .NET: an exported <c>async</c> method (or <see cref="Await{T}"/>) parks the coroutine on the task.</item>
/// <item>.NET awaiting Lua: <see cref="RunAsync"/> returns a task that completes when the coroutine returns.</item>
/// <item>Game loop: <c>wait(seconds)</c> parks on the scheduler's clock; <see cref="Tick"/> advances it.</item>
/// </list>
/// A coroutine that yields without parking (plain <c>coroutine.yield()</c>) runs again on the next tick.
/// </summary>
public sealed class LuaScheduler
{
    private readonly LuaEngine _engine;
    private readonly PriorityQueue<Job, double> _timers = new();
    private readonly ConcurrentQueue<Job> _completed = new();
    private Queue<Job> _nextTick = new();
    private Queue<Job> _spare = new();
    private readonly Value[] _results = new Value[16];

    public LuaScheduler(LuaEngine engine)
    {
        _engine = engine;
        engine.Globals["wait"] = new ContextFunction("wait", static (ref LuaCallContext ctx) =>
        {
            var job = JobOf(ctx.Thread, "wait");
            var secs = ctx.Args.Length > 0 && ctx.Args[0].IsNumber ? ctx.Args[0].Number : 0;
            if (secs > 0) job.Owner._timers.Enqueue(job, job.Owner.Time + secs);
            else job.Owner._nextTick.Enqueue(job);
            job.Parked = true;
            return ctx.Yield([]);
        });
    }

    /// <summary>The scheduler's clock in seconds, advanced by <see cref="Tick"/>.</summary>
    public double Time { get; private set; }

    /// <summary>Coroutines alive (running, parked or waiting for the next tick).</summary>
    public int Count { get; private set; }

    /// <summary>Raised for an error that ends a coroutine started with <see cref="Start"/>.</summary>
    public event Action<LuaException>? Error;

    /// <summary>Starts <paramref name="fn"/> as a coroutine and runs it to its first yield.</summary>
    public void Start(LuaFunction fn) => Spawn(fn, null, []);

    /// <summary>Starts <paramref name="fn"/> with arguments.</summary>
    public void Start(LuaFunction fn, ReadOnlySpan<Value> args) => Spawn(fn, null, args);

    /// <summary>Starts <paramref name="fn"/> and returns a task for its return values (.NET awaiting Lua).</summary>
    public Task<Value[]> RunAsync(LuaFunction fn)
    {
        var tcs = new TaskCompletionSource<Value[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Spawn(fn, tcs, []);
        return tcs.Task;
    }

    /// <summary>Advances the clock by <paramref name="dt"/> and resumes whatever is due: completed tasks, expired timers, then coroutines that yielded last tick.</summary>
    public void Tick(double dt)
    {
        Time += dt;
        RunPending();
        while (_timers.TryPeek(out var job, out var at) && at <= Time)
        {
            _timers.Dequeue();
            Step(job);
        }

        // Swap so coroutines that yield during this pass wait for the next tick.
        (_nextTick, _spare) = (_spare, _nextTick);
        while (_spare.TryDequeue(out var job)) Step(job);
    }

    /// <summary>Resumes coroutines whose awaited tasks have completed; for hosts that pump without a clock.</summary>
    public void RunPending()
    {
        while (_completed.TryDequeue(out var job)) Step(job);
    }

    /// <summary>
    /// For a <see cref="ContextFunction"/> body: returns the task's result now if it's complete, otherwise parks the
    /// coroutine on it and yields; the continuation supplies the result (or rethrows the task's exception as a Lua error).
    /// </summary>
    public static int Await<T>(ref LuaCallContext ctx, Task<T> task)
    {
        if (task.IsCompletedSuccessfully)
        {
            ctx.Results[0] = LuaMarshal<T>.ToLua(ctx.Engine, task.Result);
            return 1;
        }

        var job = JobOf(ctx.Thread, "an async function");
        // Yield first: if yielding isn't allowed here it throws, and nothing is left parked.
        var marker = ctx.Yield([], static (ref LuaCallContext c, object? state) =>
        {
            c.Results[0] = LuaMarshal<T>.ToLua(c.Engine, ((Task<T>)state!).GetAwaiter().GetResult());
            return 1;
        }, task);
        Park(job, task);
        return marker;
    }

    /// <summary><see cref="Await{T}"/> for a task with no result.</summary>
    public static int Await(ref LuaCallContext ctx, Task task)
    {
        if (task.IsCompletedSuccessfully) return 0;
        var job = JobOf(ctx.Thread, "an async function");
        var marker = ctx.Yield([], static (ref LuaCallContext _, object? state) =>
        {
            ((Task)state!).GetAwaiter().GetResult();
            return 0;
        }, task);
        Park(job, task);
        return marker;
    }

    private static void Park(Job job, Task task)
    {
        job.Parked = true;
        task.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(job.OnCompleted);
    }

    private static Job JobOf(LuaThread th, string what) =>
        th.HostData as Job ?? throw new LuaException($"{what} can only be called from a scheduler coroutine");

    private void Spawn(LuaFunction fn, TaskCompletionSource<Value[]>? tcs, ReadOnlySpan<Value> args)
    {
        // F4: a job's thread is reachable only through the job, so it goes back to the pool when the job ends.
        var co = _engine.NewPoolableCoroutine(fn);
        var job = new Job(this, co, tcs);
        co.HostData = job;
        Count++;
        Step(job, args);
    }

    private void Step(Job job) => Step(job, []);

    private void Step(Job job, ReadOnlySpan<Value> args)
    {
        if (job.Thread.HostData != job) return; // finished meanwhile (a stale wake-up)
        job.Parked = false;
        var status = _engine.Resume(job.Thread, args, _results, out var n);
        switch (status)
        {
            case ResumeResult.Yielded:
                if (!job.Parked) _nextTick.Enqueue(job);
                break;
            case ResumeResult.Returned:
                Count--;
                job.Thread.HostData = null;
                job.Tcs?.SetResult(_results.AsSpan(0, Math.Min(n, _results.Length)).ToArray());
                _engine.ReleaseCoroutine(job.Thread);
                break;
            default:
                Count--;
                job.Thread.HostData = null;
                var ex = new LuaException(_results[0]);
                _engine.ReleaseCoroutine(job.Thread);
                if (job.Tcs is { } tcs) tcs.SetException(ex);
                else if (Error is { } handler) handler(ex);
                else throw ex;
                break;
        }
    }

    private sealed class Job
    {
        public Job(LuaScheduler owner, LuaThread thread, TaskCompletionSource<Value[]>? tcs)
        {
            Owner = owner;
            Thread = thread;
            Tcs = tcs;
            OnCompleted = () => owner._completed.Enqueue(this);
        }

        public LuaScheduler Owner { get; }

        public LuaThread Thread { get; }

        public TaskCompletionSource<Value[]>? Tcs { get; }

        /// <summary>Cached once per coroutine, so parking on a task allocates nothing of ours.</summary>
        public Action OnCompleted { get; }

        public bool Parked;
    }
}
