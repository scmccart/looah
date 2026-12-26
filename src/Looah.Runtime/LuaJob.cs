namespace Looah;

/// <summary>A Lua function that a <see cref="LuaScheduler"/> runs as a coroutine.</summary>
public class LuaJob
{
    internal LuaJob(LuaScheduler scheduler) => Scheduler = scheduler;

    /// <summary>Whether it returned, raised an error or was stopped.</summary>
    public bool IsDone => Thread is null;

    /// <summary>Its scheduler, until it ends: a task that never does would keep the engine through its job.</summary>
    internal LuaScheduler? Scheduler { get; private set; }

    /// <summary>Its coroutine, until it ends.</summary>
    internal LuaThread? Thread { get; set; }

    /// <summary>Its neighbours in the scheduler's list of jobs.</summary>
    internal LuaJob? Previous { get; set; }

    internal LuaJob? Next { get; set; }

    /// <summary>Whether a time or a task wakes it. If not, a yield lasts until the next tick.</summary>
    internal bool IsParked { get; set; }

    /// <summary>Whether it ends as soon as it waits, or at the next pump. Another thread can set it.</summary>
    internal bool IsStopping
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// Ends the job without running it again. If it is running, which it is while a function it called does this, it ends when
    /// it next waits. Does nothing if it is done.
    /// </summary>
    /// <remarks>Only for the thread that uses the engine. A .NET task the job waits for goes on.</remarks>
    public void Stop()
    {
        if (Thread is not { } thread)
        {
            return;
        }

        if (thread.State == LuaThreadStatus.Suspended)
        {
            Scheduler!.Drop(this);
            Stopped();
        }
        else
        {
            IsStopping = true;
        }
    }

    /// <summary>Lets go of all that belongs to the engine.</summary>
    internal void Release()
    {
        Thread!.Job = null;
        Thread = null;
        Scheduler = null;
        Awaited = null;
    }

    /// <summary>The job of the coroutine that called a function.</summary>
    /// <exception cref="LuaException">It is no job.</exception>
    internal static LuaJob Of(in LuaCallContext c)
    {
        if (c.RunningThread.Job is not { } job)
        {
            c.Error("can only wait in a scheduled coroutine");
            return null!; // not reached
        }

        return job;
    }

    /// <summary>The task it waits for, and later its result.</summary>
    internal Task? Awaited { get; private set; }

    /// <summary>Has a task wake it.</summary>
    internal void Park(Task task)
    {
        Awaited = task;
        IsParked = true;

        // Not as 'await' does it: where there is a synchronization context, that wakes the job from the thread pool, and a task
        // the host completed just before a tick could miss it.
        _ = task.ContinueWith(
            static (_, state) => ((LuaJob)state!).Wake(), this, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>The task that woke it, once.</summary>
    internal Task TakeAwaited()
    {
        var task = Awaited!;
        Awaited = null;
        return task;
    }

    /// <summary>Has the next pump stop it. Any thread may call it.</summary>
    internal void RequestStop()
    {
        IsStopping = true;
        Wake();
    }

    // On any thread, so the job may end meanwhile.
    private void Wake() => Scheduler?.Wake(this);

    internal virtual void Completed(LuaEngine engine, LuaValue result)
    {
    }

    /// <summary>Whether somebody gets the error.</summary>
    internal virtual bool Failed(LuaException error) => false;

    internal virtual void Stopped()
    {
    }
}

/// <summary>A job whose result .NET awaits.</summary>
internal sealed class LuaJob<T>(LuaScheduler scheduler, LuaFunction function) : LuaJob(scheduler)
{
    // What awaits it must not run inside the scheduler.
    private readonly TaskCompletionSource<T> _source = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenRegistration _registration;
    private CancellationToken _cancel;
    private LuaFunction? _function = function;

    public Task<T> Task => _source.Task;

    public void StopOn(CancellationToken cancel)
    {
        if (!IsDone)
        {
            _cancel = cancel;
            _registration = cancel.UnsafeRegister(static job => ((LuaJob)job!).RequestStop(), this);
        }
    }

    internal override void Completed(LuaEngine engine, LuaValue result)
    {
        var ended = End();
        T converted;
        try
        {
            converted = engine.ConvertResult<T>(ended, 0, result);
        }
        catch (Exception e)
        {
            _source.SetException(e);
            return;
        }

        _source.SetResult(converted);
    }

    internal override bool Failed(LuaException error)
    {
        End();
        _source.SetException(error);
        return true;
    }

    internal override void Stopped()
    {
        End();
        _source.SetCanceled(_cancel.IsCancellationRequested ? _cancel : default);
    }

    // Gives the function, which the job lets go of.
    private LuaFunction End()
    {
        // Not Dispose, which waits for a cancellation that is under way on another thread.
        _registration.Unregister();
        var ended = _function!;
        _function = null;
        return ended;
    }
}
