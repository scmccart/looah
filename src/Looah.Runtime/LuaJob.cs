namespace Looah;

/// <summary>A Lua function that a <see cref="LuaScheduler"/> runs as a coroutine.</summary>
public class LuaJob
{
    // What the job last asked to wait for, and the continuation that the request named.
    private LuaContinuation? _then;

    internal LuaJob(LuaScheduler scheduler) => Scheduler = scheduler;

    /// <summary>Whether it returned, raised an error or was stopped.</summary>
    public bool IsDone => Thread is null;

    /// <summary>Its scheduler, until it ends: a host that keeps the job doesn't keep the engine.</summary>
    internal LuaScheduler? Scheduler { get; private set; }

    /// <summary>Its coroutine, until it ends.</summary>
    internal LuaThread? Thread { get; set; }

    /// <summary>The one list it is in until it ends, and its neighbours there.</summary>
    internal LuaJobList? List { get; set; }

    internal LuaJob? Previous { get; set; }

    internal LuaJob? Next { get; set; }

    /// <summary>The task it waits for, and later its result.</summary>
    internal Task? Awaited { get; private set; }

    /// <summary>The seconds it waits for, if <see cref="Awaited"/> is null.</summary>
    internal double Seconds { get; private set; }

    /// <summary>Whether it has an entry among the scheduler's timers.</summary>
    internal bool IsTimed { get; set; }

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

        var engine = thread.Engine;
        engine.EnterChecked(evenDisposed: true); // disposing the scheduler stops its jobs
        try
        {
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
        finally
        {
            engine.ExitChecked();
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

    /// <summary>
    /// Has the job that called a function wait, once the function returns what this does: for a task, or for a time.
    /// </summary>
    /// <exception cref="LuaException">The coroutine that called is no job.</exception>
    internal static int Wait(in LuaCallContext c, Task? task, double seconds, LuaContinuation then)
    {
        if (c.RunningThread.Job is not { } job)
        {
            c.ThrowError("can only wait in a scheduled coroutine");
            return 0; // not reached
        }

        var result = c.Yield([], then);
        job.Awaited = task;
        job.Seconds = seconds;
        job._then = then;
        return result;
    }

    /// <summary>
    /// Whether the yield that the coroutine is at is the wait it asked for. The function that asked may have failed after it,
    /// and then the job runs on, and can yield for something else.
    /// </summary>
    internal bool TakeWait()
    {
        // Only Wait names these continuations, so where one is waiting, the last request was its own.
        var asked = _then is { } then && ReferenceEquals(then, Thread!.Frames[Thread.Depth].Continuation);
        _then = null;
        if (!asked)
        {
            Awaited = null;
        }

        return asked;
    }

    /// <summary>The task that woke it, once.</summary>
    internal Task TakeAwaited()
    {
        var task = Awaited!;
        Awaited = null;
        return task;
    }

    /// <summary>Has the next pump stop it. Any thread may call it, and the job may end meanwhile.</summary>
    internal void RequestStop()
    {
        IsStopping = true;
        Scheduler?.StopAtPump(this);
    }

    internal virtual void Completed(LuaEngine engine, LuaValue result)
    {
    }

    /// <summary>Whether somebody gets the error.</summary>
    internal virtual bool Failed(LuaException error) => false;

    /// <summary>An exception that no script can catch ended it. The call that ran the job throws it.</summary>
    internal virtual void Broken(Exception exception)
    {
    }

    internal virtual void Stopped()
    {
    }
}

/// <summary>A job whose result .NET awaits.</summary>
internal class LuaJob<T>(LuaScheduler scheduler, LuaFunction function) : LuaJob(scheduler)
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
            converted = Convert(engine, ended, result);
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

    internal override void Broken(Exception exception)
    {
        End();
        _source.SetException(exception);
        _ = Task.Exception; // the host gets it anyway, so a task that nobody awaits isn't an unobserved failure
    }

    internal override void Stopped()
    {
        End();
        _source.SetCanceled(_cancel.IsCancellationRequested ? _cancel : default);
    }

    /// <summary>What the function returned, for .NET.</summary>
    /// <exception cref="LuaException">It doesn't convert.</exception>
    protected virtual T Convert(LuaEngine engine, LuaFunction function, LuaValue result) => engine.ConvertResult<T>(function, 0, result);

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

/// <summary>A job of a contract's method, whose result converts as the generator chose.</summary>
internal sealed class LuaJob<T, TMarshaler>(LuaScheduler scheduler, LuaFunction function) : LuaJob<T>(scheduler, function)
    where TMarshaler : ILuaMarshaler<T>
{
    protected override T Convert(LuaEngine engine, LuaFunction function, LuaValue result) =>
        engine.CalledResult<T, TMarshaler>(function, result);
}

/// <summary>Jobs in the order they were added. A job is in one list at a time, and leaves it at no cost.</summary>
internal sealed class LuaJobList
{
    private LuaJob? _last;

    public LuaJob? First { get; private set; }

    /// <summary>Adds a job at the end, and takes it out of the list it was in.</summary>
    public void Add(LuaJob job)
    {
        job.List?.Remove(job);
        job.List = this;
        job.Previous = _last;
        if (_last is null)
        {
            First = job;
        }
        else
        {
            _last.Next = job;
        }

        _last = job;
    }

    public void Remove(LuaJob job)
    {
        if (job.Previous is { } previous)
        {
            previous.Next = job.Next;
        }
        else
        {
            First = job.Next;
        }

        if (job.Next is { } next)
        {
            next.Previous = job.Previous;
        }
        else
        {
            _last = job.Previous;
        }

        job.Previous = job.Next = null;
        job.List = null;
    }
}
