using System.Collections.Concurrent;

namespace Looah;

/// <summary>
/// Runs Lua functions as coroutines that wait for time, for the next tick or for .NET tasks (add-scheduler, D-096). Lua runs
/// only in the host's calls of <see cref="Start"/>, <see cref="RunAsync{T}"/>, <see cref="Tick"/> and
/// <see cref="RunPending"/>, on the thread that makes them.
/// </summary>
/// <remarks>
/// Opened as a library, <c>engine.Open(scheduler)</c>, it gives scripts <c>wait(seconds)</c>. It has no clock: time is what the
/// host passes to <see cref="Tick"/>. Disposing it, or its engine, stops its jobs.
/// </remarks>
public sealed class LuaScheduler : LuaLibrary, ILuaMemoryHolder, IDisposable
{
    // What a job takes beside its thread: the object, its place in a queue, and a task's registration.
    private const int JobSize = 256;

    private readonly LuaEngine _engine;

    // By time, and for the same time in the order they began to wait.
    private readonly PriorityQueue<LuaJob, (double Time, long Order)> _timers = new();
    private readonly Queue<LuaJob> _yielded = new();

    // Jobs whose task is done, or that are to be stopped. The only thing that other threads touch.
    private readonly ConcurrentQueue<LuaJob> _woken = new();
    private LuaJob? _first;
    private long _order;
    private bool _pumping;
    private bool _disposed;

    /// <summary>Makes a scheduler for an engine.</summary>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    public LuaScheduler(LuaEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        engine.Own(this);
        engine.AddMemoryHolder(this);
        _engine = engine;
    }

    /// <inheritdoc/>
    public override string Name => "scheduler";

    /// <summary>The seconds passed to <see cref="Tick"/> so far.</summary>
    public double Time { get; private set; }

    /// <summary>The jobs that haven't ended.</summary>
    public int Count { get; private set; }

    /// <summary>Sets the global <c>wait</c>.</summary>
    /// <exception cref="ArgumentException">The scheduler is another engine's.</exception>
    public override void Install(LuaEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (engine != _engine)
        {
            throw new ArgumentException("The scheduler was made for another engine.", nameof(engine));
        }

        engine.Globals[engine.CreateString("wait")] = engine.CreateFunction("wait", Wait);
    }

    /// <summary>Runs a function as a job, until it first waits.</summary>
    /// <remarks>
    /// An error that ends the job goes to <see cref="LuaEngineOptions.HandlerError"/>, or with no such option is thrown by the
    /// call that ran it. Called by a function that a script called, it runs the job in that call.
    /// </remarks>
    /// <param name="function">The function.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <exception cref="LuaException">The job raised an error before it waited, and the host set no <c>HandlerError</c>.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler or its engine is disposed.</exception>
    public LuaJob Start(LuaFunction function, params ReadOnlySpan<LuaValue> arguments)
    {
        var job = new LuaJob(this);
        Begin(job, function, arguments);
        return job;
    }

    /// <summary>
    /// Runs a function as a job, and gives a task for its first result. The code that awaits it runs outside the scheduler's
    /// calls: on its synchronization context, or else on the thread pool, where it must not use the engine.
    /// </summary>
    /// <remarks>To block on the task on the thread that pumps the scheduler waits for ever.</remarks>
    /// <typeparam name="T">The result's type, converted as <see cref="LuaEngine.Invoke{TResult}(LuaValue)"/> does.</typeparam>
    /// <param name="function">The function.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="cancel">Stops the job at the next <see cref="Tick"/> or <see cref="RunPending"/>.</param>
    /// <returns>A task that fails with the job's error, and is cancelled if the job is stopped.</returns>
    /// <exception cref="ObjectDisposedException">The scheduler or its engine is disposed.</exception>
    public Task<T> RunAsync<T>(LuaFunction function, ReadOnlySpan<LuaValue> arguments = default, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(function);
        var job = new LuaJob<T>(this, function);
        if (cancel.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancel);
        }

        Begin(job, function, arguments);
        job.StopOn(cancel);
        return job.Task;
    }

    /// <summary>As <see cref="RunAsync{T}"/>, for a function whose results don't matter.</summary>
    public Task RunAsync(LuaFunction function, ReadOnlySpan<LuaValue> arguments = default, CancellationToken cancel = default) =>
        RunAsync<LuaValue>(function, arguments, cancel);

    /// <summary>
    /// Advances the time, and resumes the jobs that are due: those whose task is done, those whose time has come, and those that
    /// yielded before this call. None is resumed twice.
    /// </summary>
    /// <param name="seconds">The time since the last call.</param>
    /// <exception cref="LuaException">A job raised an error, and the host set no <c>HandlerError</c>. The others stay due.</exception>
    /// <exception cref="InvalidOperationException">A script, or this scheduler, is running.</exception>
    public void Tick(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "The time must be finite, and can't go back.");
        }

        BeginPump();
        try
        {
            Time += seconds;
            var yielded = _yielded.Count; // those that yield from here on wait for the next tick
            ResumeWoken();
            while (_timers.TryPeek(out var job, out var due) && due.Time <= Time)
            {
                _timers.Dequeue();
                Resume(job, []);
            }

            for (; yielded > 0; yielded--)
            {
                Resume(_yielded.Dequeue(), []);
            }
        }
        finally
        {
            EndPump();
        }
    }

    /// <summary>Resumes the jobs whose task is done, without advancing the time.</summary>
    /// <exception cref="LuaException">A job raised an error, and the host set no <c>HandlerError</c>. The others stay due.</exception>
    /// <exception cref="InvalidOperationException">A script, or this scheduler, is running.</exception>
    public void RunPending()
    {
        BeginPump();
        try
        {
            ResumeWoken();
        }
        finally
        {
            EndPump();
        }
    }

    /// <summary>Stops all jobs. Disposing again does nothing.</summary>
    public void Dispose()
    {
        _disposed = true;
        for (var job = _first; job is not null;)
        {
            var next = job.Next;
            job.Stop();
            job = next;
        }
    }

    void ILuaMemoryHolder.MeasureMemory(LuaMemoryMeter meter)
    {
        for (var job = _first; job is not null; job = job.Next)
        {
            meter.Add(new LuaValue(job.Thread));
            meter.AddBytes(JobSize);
        }
    }

    /// <summary>Has the next pump look at a job. Any thread may call it.</summary>
    internal void Wake(LuaJob job) => _woken.Enqueue(job);

    /// <summary>Ends a job that waits, without running it.</summary>
    internal void Drop(LuaJob job)
    {
        if (job is { IsParked: true, Awaited: null })
        {
            _timers.Remove(job, out _, out _); // it may be due in a year; other queues are emptied at each tick
        }

        var thread = job.Thread!;
        Forget(job);
        Coroutines.Kill(thread);
        _engine.ReturnThread(thread);
    }

    // Until a time, or if that isn't later than now, the next tick.
    private static int Wait(ref LuaCallContext c)
    {
        var seconds = c.OptionalNumber(0, 0);
        var job = LuaJob.Of(ref c);
        var result = c.Yield([], static (ref LuaCallContext _, bool _, int _) => 0);
        if (c.IsYieldable)
        {
            var scheduler = job.Scheduler;
            var due = scheduler.Time + seconds;
            if (due > scheduler.Time)
            {
                scheduler._timers.Enqueue(job, (due, scheduler._order++));
                job.IsParked = true;
            }
        }

        return result;
    }

    private void Begin(LuaJob job, LuaFunction function, ReadOnlySpan<LuaValue> arguments)
    {
        ArgumentNullException.ThrowIfNull(function);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _engine.EnterChecked();
        try
        {
            job.Thread = _engine.RentThread(function);
            job.Thread.Job = job;
            job.Next = _first;
            _first?.Previous = job;
            _first = job;
            Count++;
            Resume(job, arguments);
        }
        finally
        {
            _engine.ExitChecked();
        }
    }

    private void BeginPump()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _engine.EnterChecked();
        if (_pumping || _engine.IsRunning)
        {
            _engine.ExitChecked();
            throw new InvalidOperationException("The scheduler can't be pumped by a job, or while a script runs.");
        }

        _pumping = true;
    }

    private void EndPump()
    {
        _pumping = false;
        _engine.ExitChecked();
    }

    // Not those woken meanwhile: a job whose tasks are always done at once would never let this end.
    private void ResumeWoken()
    {
        for (var count = _woken.Count; count > 0 && _woken.TryDequeue(out var job); count--)
        {
            Resume(job, []);
        }
    }

    // Runs a job until it waits or ends. Does nothing for one that was stopped.
    private void Resume(LuaJob job, ReadOnlySpan<LuaValue> arguments)
    {
        if (job.Thread is not { } thread)
        {
            return;
        }

        if (job.IsStopping)
        {
            job.Stop();
            return;
        }

        job.IsParked = false;
        job.IsRunning = true;
        var kind = LuaResumeKind.None;
        LuaValue error;
        LuaException? exception;
        try
        {
            kind = Coroutines.Resume(thread, arguments, out error, out exception);
        }
        finally
        {
            job.IsRunning = false;
            if (kind == LuaResumeKind.None)
            {
                Drop(job); // an exception that no script can catch, such as a script's exit
                job.Stopped();
            }
        }

        switch (kind)
        {
            case LuaResumeKind.Yielded:
                Coroutines.ReleaseResults(thread);
                if (job.IsStopping)
                {
                    job.Stop();
                }
                else if (!job.IsParked)
                {
                    _yielded.Enqueue(job);
                }

                break;

            case LuaResumeKind.Completed:
                var result = thread.ResultCount > 0 ? thread.Stack[thread.ResultBase] : default;
                Drop(job);
                job.Completed(_engine, result);
                break;

            default:
                // One that wasn't resumed, as calls are nested too deeply, has no exception.
                exception ??= new LuaException(error);
                LuaEngine.AttachTraceback(thread, depth: -1, exception);
                Drop(job);
                if (!job.Failed(exception))
                {
                    if (_engine.Options.HandlerError is not { } handler)
                    {
                        throw exception;
                    }

                    handler(exception);
                }

                break;
        }
    }

    // Takes a job off the list.
    private void Forget(LuaJob job)
    {
        job.Thread!.Job = null;
        job.Thread = null;
        if (job.Previous is { } previous)
        {
            previous.Next = job.Next;
        }
        else
        {
            _first = job.Next;
        }

        job.Next?.Previous = job.Previous;
        job.Previous = job.Next = null;
        Count--;
    }
}
