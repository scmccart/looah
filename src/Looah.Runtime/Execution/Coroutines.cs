namespace Looah;

/// <summary>
/// Resuming coroutines (add-coroutines-and-host-calls D1). A resume runs the coroutine's loop as a nested .NET call,
/// counted toward the nesting limit; a yield leaves that loop with the coroutine's frames in place, and the next resume
/// enters it again where the yield left off.
/// </summary>
internal static class Coroutines
{
    /// <summary>
    /// Resumes <paramref name="co"/> with <paramref name="arguments"/>. Its yielded or returned values are left on its
    /// stack from <see cref="LuaThread.ResultBase"/> to its top, for the caller to copy before
    /// <see cref="ReleaseResults"/>; a failure leaves none. A refusal or an error is the result, never an exception.
    /// </summary>
    /// <remarks>
    /// It gives the parts of a <see cref="LuaResumeResult"/>, which the last caller makes. Passed up as a struct, it was
    /// written in pieces and at once copied whole at each level, and each copy stalled (D-083).
    /// </remarks>
    /// <param name="co">The coroutine.</param>
    /// <param name="arguments">What it gets.</param>
    /// <param name="error">The error of a failure.</param>
    /// <param name="exception">The exception that carries it, or null if the resume was refused.</param>
    /// <param name="job">The job whose scheduler resumes it. Nobody else can resume a job.</param>
    public static LuaResumeKind Resume(LuaThread co, ReadOnlySpan<LuaValue> arguments, out LuaValue error, out LuaException? exception, LuaJob? job = null)
    {
        error = default;
        exception = null;
        var engine = co.Engine;
        if (co.State != LuaThreadStatus.Suspended)
        {
            var message = co.State switch
            {
                LuaThreadStatus.Running => "cannot resume running coroutine",
                LuaThreadStatus.Normal => "cannot resume normal coroutine",
                _ => "cannot resume dead coroutine",
            };
            return Refused(co, message, out error);
        }

        // A script can get at a job's thread. If it resumed the job, what the job waits for would wake it somewhere else.
        if (co.Job != job)
        {
            return Refused(co, "cannot resume scheduled coroutine", out error);
        }

        // Where the arguments go: above the function before the first resume, or where the yielded values were.
        var at = co.Yielding ? co.ResultBase : 1;
        if ((long)at + arguments.Length + Interpreter.MinStack > engine.Options.MaxStackSlots)
        {
            return Refused(co, "stack overflow", out error);
        }

        // Before the nesting level is taken, as the budget may refuse it. The coroutine then stays as it was.
        co.EnsureStack(at + arguments.Length + Interpreter.MinStack);
        if (!engine.TryEnterNested())
        {
            return Refused(co, "C stack overflow", out error);
        }

        arguments.CopyTo(co.Stack.AsSpan(at));
        co.Top = at + arguments.Length;
        exception = Run(engine, co, arguments.Length);
        if (exception is not null)
        {
            error = exception.Value;
            return LuaResumeKind.Failed;
        }

        if (co.Yielding)
        {
            return LuaResumeKind.Yielded;
        }

        co.ResultBase = 0;
        co.Fault = null;
        return LuaResumeKind.Completed;
    }

    // Runs the coroutine until it yields or ends, and returns the error that ended it, if any.
    private static LuaException? Run(LuaEngine engine, LuaThread co, int argumentCount)
    {
        var from = engine.Current;
        var hookEpoch = engine.HookEpoch;
        var interrupted = engine.Interrupted;

        // A host's count hook that the coroutine inherited counts down across the resume chain, so coroutines that each
        // run less than the count can't spread a budget thin (D-075).
        var sharedCount = LuaThread.SharesCount(co, from);
        if (sharedCount)
        {
            co.HookCountdown = from.HookCountdown;
            co.HookOwed = from.HookOwed;
        }

        from.State = LuaThreadStatus.Normal;
        co.State = LuaThreadStatus.Running;
        co.Resumer = from;
        engine.Current = co;
        LuaException? error = null;
        var failed = true;
        try
        {
            if (co.Yielding)
            {
                co.Leaving = LeaveReason.None;
                Interpreter.ContinueThread(co);
            }
            else
            {
                Interpreter.StartThread(co, argumentCount);
            }

            failed = false;
        }
        catch (LuaException e)
        {
            error = e;
        }
        catch (Exception e) when (Interpreter.MarkFault(from, e))
        {
            // Not reached: the filter records a fault of looah's own on the resumer, so the coroutine.resume or wrap
            // it passes through doesn't make it a Lua error that pcall could catch (types-and-errors R6).
            throw;
        }
        finally
        {
            if (failed)
            {
                // An error or a fault ends the coroutine. After a Lua error its frames stay readable; after a fault
                // (or a script's exit) drop them, close its upvalues, and keep nothing alive.
                if (error is null)
                {
                    Kill(co);
                }
                else
                {
                    co.Leaving = LeaveReason.None;
                    co.KeepDeadFrames();
                    co.ResultBase = co.Top;
                    co.Fault = null;
                }
            }

            if (sharedCount && LuaThread.SharesCount(co, from))
            {
                from.HookCountdown = co.HookCountdown;
                from.HookOwed = co.HookOwed;
            }

            engine.LeaveNested();
            engine.Current = from;
            from.State = LuaThreadStatus.Running;
            co.Resumer = null;
            co.State = co.Yielding ? LuaThreadStatus.Suspended : LuaThreadStatus.Dead;

            // A yield set it to leave every loop up to here; what's left is a collection or finalizers asked for meanwhile, or
            // a hook change, before or during the resume, which the resumer's loop must see (Interpreter.Run).
            engine.Interrupted = engine.HasRequests || interrupted || engine.HookEpoch != hookEpoch;
        }

        return error;
    }

    /// <summary>Clears the values a resume left (<see cref="Resume"/>), once the caller has them.</summary>
    public static void ReleaseResults(LuaThread co)
    {
        co.ClearSlots(co.ResultBase, co.Top);
        co.Top = co.ResultBase;
    }

    /// <summary>Ends a coroutine whose loop isn't running, and lets go of all it holds. Nothing in it runs.</summary>
    public static void Kill(LuaThread co)
    {
        co.Leaving = LeaveReason.None;
        co.DropFrames(-1, 0);
        co.Top = co.ResultBase = 0;
        co.Fault = null;
        co.State = LuaThreadStatus.Dead;
    }

    // A resume that didn't run the coroutine, which stays as it was. Its message has no position, as PUC-Rio's.
    private static LuaResumeKind Refused(LuaThread co, string message, out LuaValue error)
    {
        co.ResultBase = co.Top;
        error = new LuaValue(co.Engine.Strings.Pin(LuaString.Utf8.GetBytes(message), owner: null));
        return LuaResumeKind.Failed;
    }
}
