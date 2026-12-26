namespace Looah;

// Functions that wait for .NET (add-scheduler, D-096).
public ref partial struct LuaCallContext
{
    /// <summary>
    /// Returns a task's result to the script, once it has one: the script's <see cref="LuaJob"/> sleeps until then. If the task
    /// is done already, the result is returned at once, and the caller needn't be a job.
    /// </summary>
    /// <remarks>A task that fails raises its exception in the script, as if this function had thrown it.</remarks>
    /// <typeparam name="T">The result's type.</typeparam>
    /// <typeparam name="TMarshaler">What converts it.</typeparam>
    /// <param name="task">The task.</param>
    /// <returns>What this function must return.</returns>
    /// <exception cref="LuaException">The task isn't done, and the caller is no job, so it can't wait.</exception>
    public readonly int Await<T, TMarshaler>(Task<T> task)
        where TMarshaler : ILuaMarshaler<T>
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.IsCompleted
            ? Return(LuaMarshal.ToLua<T, TMarshaler>(Engine, task.GetAwaiter().GetResult()))
            : Sleep(task, static (ref LuaCallContext c, bool _, int _) =>
                c.Return(LuaMarshal.ToLua<T, TMarshaler>(c.Engine, ((Task<T>)c._thread.Job!.TakeAwaited()).GetAwaiter().GetResult())));
    }

    /// <summary>As <see cref="Await{T, TMarshaler}(Task{T})"/>, for a type that <see cref="LuaConvert{T}"/> converts.</summary>
    public readonly int Await<T>(Task<T> task) => Await<T, LuaValueMarshaler<T>>(task);

    /// <summary>As <see cref="Await{T, TMarshaler}(Task{T})"/>, for a task without a result: the script gets none.</summary>
    public readonly int Await(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (!task.IsCompleted)
        {
            return Sleep(task, static (ref LuaCallContext c, bool _, int _) =>
            {
                c._thread.Job!.TakeAwaited().GetAwaiter().GetResult();
                return 0;
            });
        }

        task.GetAwaiter().GetResult();
        return 0;
    }

    /// <summary>As <see cref="Await{T, TMarshaler}(Task{T})"/>. One that is done makes no <see cref="Task"/>.</summary>
    public readonly int Await<T, TMarshaler>(ValueTask<T> task)
        where TMarshaler : ILuaMarshaler<T> => task.IsCompletedSuccessfully
            ? Return(LuaMarshal.ToLua<T, TMarshaler>(Engine, task.Result))
            : Await<T, TMarshaler>(task.AsTask());

    /// <summary>As <see cref="Await{T}(Task{T})"/>. One that is done makes no <see cref="Task"/>.</summary>
    public readonly int Await<T>(ValueTask<T> task) => Await<T, LuaValueMarshaler<T>>(task);

    /// <summary>As <see cref="Await(Task)"/>. One that is done makes no <see cref="Task"/>.</summary>
    public readonly int Await(ValueTask task)
    {
        if (!task.IsCompletedSuccessfully)
        {
            return Await(task.AsTask());
        }

        task.GetAwaiter().GetResult(); // gives a pooled source back
        return 0;
    }

    private readonly int Sleep(Task task, LuaContinuation then)
    {
        var job = LuaJob.Of(ref System.Runtime.CompilerServices.Unsafe.AsRef(in this));
        var result = Yield([], then);
        if (IsYieldable)
        {
            job.Park(task);
        }

        return result;
    }
}
