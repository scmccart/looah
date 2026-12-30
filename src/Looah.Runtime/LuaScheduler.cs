using System.Collections.Concurrent;

namespace Looah;

/// <summary>
/// Runs Lua functions as coroutines that wait for time, for the next tick or for .NET tasks. Lua runs
/// only in the host's calls of <see cref="Start"/>, <see cref="RunAsync{T}"/>, <see cref="Tick"/> and
/// <see cref="RunPending"/>, on the thread that makes them.
/// </summary>
/// <remarks>
/// Opened as a library, <c>engine.Open(scheduler)</c>, it gives scripts <c>wait(seconds)</c>. It has no clock: time is what the
/// host passes to <see cref="Tick"/>. Disposing it, or its engine, stops its jobs.
/// </remarks>
// D-096.
public sealed class LuaScheduler : LuaLibrary, ILuaMemoryHolder, IDisposable
{
    // What a job takes beside its thread: the object, a timer, and the task of RunAsync.
    private const int JobSize = 256;

    private readonly LuaEngine _engine;

    // Every job is in one of these lists until it ends.
    private readonly LuaJobList _others = new(); // those that run, or wait for a time
    private readonly LuaJobList _awaiting = new();
    private readonly LuaJobList _yielded = new();
    private readonly LuaJobList _due = new(); // empty between pumps, unless an error left some

    // By time, and for the same time in the order they began to wait. A job that was stopped stays for a while (Drop).
    private readonly PriorityQueue<LuaJob, (double Time, long Order)> _timers = new();
    private int _endedTimers;
    private long _order;

    // Jobs whose token was cancelled. The only thing that other threads touch.
    private readonly ConcurrentQueue<LuaJob> _toStop = new();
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

    internal LuaEngine Engine => _engine;

    /// <summary>Sets the global <c>wait</c>.</summary>
    /// <exception cref="ArgumentException">The scheduler is another engine's.</exception>
    public override void Install(LuaEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (engine != _engine)
        {
            throw new ArgumentException("The scheduler was made for another engine.", nameof(engine));
        }

        engine.Globals[engine.CreateString("wait")] = engine.CreateFunction("wait", static (ref c) =>
            LuaJob.Wait(in c, task: null, c.OptionalNumber(0, 0), static (ref _, _, _) => 0));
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
    /// <returns>
    /// A task that fails with the job's error, and is cancelled if the host stops the job. An exception that no script can
    /// catch, such as a <see cref="LuaTimeLimitException"/>, fails it too, and is also thrown by the call that ran the job.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The scheduler or its engine is disposed.</exception>
    public Task<T> RunAsync<T>(LuaFunction function, ReadOnlySpan<LuaValue> arguments = default, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(function);
        if (cancel.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancel);
        }

        var job = new LuaJob<T>(this, function);
        Begin(job, function, arguments);
        job.StopOn(cancel);
        return job.Task;
    }

    /// <summary>As <see cref="RunAsync{T}"/>, for a function whose results don't matter.</summary>
    public Task RunAsync(LuaFunction function, ReadOnlySpan<LuaValue> arguments = default, CancellationToken cancel = default) =>
        RunAsync<LuaValue>(function, arguments, cancel);

    /// <summary>As <see cref="RunAsync{T}"/>, with a contract's conversion of the result.</summary>
    internal Task<T> RunAsync<T, TMarshaler>(LuaFunction function, ReadOnlySpan<LuaValue> arguments)
        where TMarshaler : ILuaMarshaler<T>
    {
        var job = new LuaJob<T, TMarshaler>(this, function);
        Begin(job, function, arguments);
        return job.Task;
    }

    /// <summary>
    /// Advances the time, and resumes the jobs that are due: those whose task is done, those whose time has come, and those that
    /// yielded before this call. None is resumed twice. Then runs the <c>__gc</c> of userdata that are garbage
    /// (<see cref="LuaEngine.RunFinalizers()"/>).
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
            TakeAwaited();
            while (_timers.TryPeek(out var job, out var due) && due.Time <= Time)
            {
                _timers.Dequeue();
                if (job.IsDone)
                {
                    _endedTimers--;
                    continue;
                }

                job.IsTimed = false;
                _due.Add(job);
            }

            while (_yielded.First is { } job)
            {
                _due.Add(job);
            }

            RunDue();
            _engine.RunFinalizers();
        }
        finally
        {
            EndPump();
        }
    }

    /// <summary>
    /// Resumes the jobs whose task is done, without advancing the time, and those that the error of another kept from running.
    /// Then runs the <c>__gc</c> of userdata that are garbage.
    /// </summary>
    /// <exception cref="LuaException">A job raised an error, and the host set no <c>HandlerError</c>. The others stay due.</exception>
    /// <exception cref="InvalidOperationException">A script, or this scheduler, is running.</exception>
    public void RunPending()
    {
        BeginPump();
        try
        {
            TakeAwaited();
            RunDue();
            _engine.RunFinalizers();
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
        foreach (var list in Lists)
        {
            for (var job = list.First; job is not null;)
            {
                var next = job.Next;
                job.Stop(); // one that runs stays in its list
                job = next;
            }
        }
    }

    void ILuaMemoryHolder.MeasureMemory(LuaMemoryMeter meter)
    {
        foreach (var list in Lists)
        {
            for (var job = list.First; job is not null; job = job.Next)
            {
                meter.Add(new LuaValue(job.Thread));
                meter.AddBytes(JobSize);
            }
        }
    }

    /// <summary>Has the next pump stop a job. Any thread may call it.</summary>
    internal void StopAtPump(LuaJob job) => _toStop.Enqueue(job);

    /// <summary>Ends a job that doesn't run, without running it.</summary>
    internal void Drop(LuaJob job)
    {
        var thread = job.Thread!;
        job.List!.Remove(job);
        job.Release();
        Count--;
        Coroutines.Kill(thread);
        _engine.ReturnThread(thread);

        // To find its timer takes a search of them all, so they are searched once for many.
        if (job.IsTimed && ++_endedTimers > 64 && _endedTimers > _timers.Count / 2)
        {
            var live = _timers.UnorderedItems.Where(static t => !t.Element.IsDone).ToArray();
            _timers.Clear();
            _timers.EnqueueRange(live);
            _endedTimers = 0;
        }
    }

    private LuaJobList[] Lists => [_others, _awaiting, _yielded, _due];

    private void Begin(LuaJob job, LuaFunction function, ReadOnlySpan<LuaValue> arguments)
    {
        ArgumentNullException.ThrowIfNull(function);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _engine.EnterChecked();
        try
        {
            LuaThread thread;
            try
            {
                LuaHooks.CountStep(_engine.Current);
                ObjectDisposedException.ThrowIf(_disposed, this); // the hook is the host's, and can do that
                _engine.Memory.Charge(JobSize);
                thread = _engine.RentThread(function);
            }
            catch (LuaException e)
            {
                Report(job, e); // there is no memory for it, or the host's count hook raised an error
                return;
            }

            job.Thread = thread;
            thread.Job = job;
            _others.Add(job);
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
        while (_toStop.TryDequeue(out var job))
        {
            job.Stop();
        }
    }

    private void EndPump()
    {
        _pumping = false;
        _engine.ExitChecked();
    }

    // Tasks are looked at, and don't call back when they are done. That would keep a stopped job for as long as its task runs,
    // and with TaskCreationOptions.RunContinuationsAsynchronously it comes too late for a tick that follows at once.
    private void TakeAwaited()
    {
        for (var job = _awaiting.First; job is not null;)
        {
            var next = job.Next;
            if (job.Awaited!.IsCompleted)
            {
                _due.Add(job);
            }

            job = next;
        }
    }

    // What these jobs wait for next isn't due before the next pump, so this ends if they do.
    private void RunDue()
    {
        while (_due.First is { } job)
        {
            Resume(job, []);
        }
    }

    // Runs a job until it waits or ends.
    private void Resume(LuaJob job, ReadOnlySpan<LuaValue> arguments)
    {
        if (job.IsStopping)
        {
            job.Stop();
            return;
        }

        _others.Add(job);
        var thread = job.Thread!;
        var kind = LuaResumeKind.None;
        LuaValue error = default;
        LuaException? exception = null;
        Exception? fault = null;
        try
        {
            kind = Coroutines.Resume(thread, arguments, out error, out exception, job);
        }
        catch (LuaException e)
        {
            kind = LuaResumeKind.Failed; // there is no memory for its arguments
            exception = e;
        }
        catch (Exception e) when (Record(e, ref fault))
        {
            // Not reached: the filter only records. Jobs can start jobs, and .NET needs more stack for each level that catches
            // and throws again, until it overflows.
            throw;
        }
        finally
        {
            if (fault is not null)
            {
                // One that no script can catch, such as a script's exit. It also goes to whoever runs the jobs.
                Drop(job);
                job.Broken(fault);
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
                else
                {
                    Sleep(job);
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
                Report(job, exception);
                break;
        }
    }

    private static bool Record(Exception e, ref Exception? fault)
    {
        fault = e;
        return false;
    }

    // Puts a job that yielded where it waits. A time that isn't later than now is the next tick, as is a plain yield.
    private void Sleep(LuaJob job)
    {
        var asked = job.TakeWait();
        if (asked && job.Awaited is not null)
        {
            _awaiting.Add(job);
        }
        else if (asked && Time + job.Seconds is var due && due > Time)
        {
            _timers.Enqueue(job, (due, _order++));
            job.IsTimed = true;
        }
        else
        {
            _yielded.Add(job);
        }
    }

    private void Report(LuaJob job, LuaException exception)
    {
        if (!job.Failed(exception))
        {
            if (_engine.Options.HandlerError is not { } handler)
            {
                throw exception;
            }

            handler(exception);
        }
    }
}
