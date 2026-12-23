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
    /// <see cref="ReleaseResults"/>. A refusal or an error is the result, never an exception.
    /// </summary>
    public static LuaResumeResult Resume(LuaThread co, ReadOnlySpan<LuaValue> arguments)
    {
        var engine = co.Engine;
        if (co.State != LuaThreadStatus.Suspended)
        {
            return Refused(co, co.State switch
            {
                LuaThreadStatus.Running => "cannot resume running coroutine",
                LuaThreadStatus.Normal => "cannot resume normal coroutine",
                _ => "cannot resume dead coroutine",
            });
        }

        // Where the arguments go: above the function before the first resume, or where the yielded values were.
        var at = co.Yielding ? co.ResultBase : 1;
        if ((long)at + arguments.Length + Interpreter.MinStack > engine.Options.MaxStackSlots)
        {
            return Refused(co, "stack overflow");
        }

        // Before the nesting level is taken, as the budget may refuse it. The coroutine then stays as it was.
        co.EnsureStack(at + arguments.Length + Interpreter.MinStack);
        if (!engine.TryEnterNested())
        {
            return Refused(co, "C stack overflow");
        }

        arguments.CopyTo(co.Stack.AsSpan(at));
        co.Top = at + arguments.Length;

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
                co.Yielding = false;
                Interpreter.ContinueThread(co);
            }
            else
            {
                Interpreter.StartThread(co, arguments.Length);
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
                co.Yielding = false;
                if (error is not null)
                {
                    co.KeepDeadFrames();
                }
                else
                {
                    co.DropFrames(-1, 0);
                    co.Top = 0;
                }

                co.ResultBase = co.Top;
                co.Fault = null;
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

            // A yield set it to leave every loop up to here; what's left is a collection asked for meanwhile, or a hook
            // change, before or during the resume, which the resumer's loop must see (Interpreter.Run).
            engine.Interrupted = engine.CollectRequested || interrupted || engine.HookEpoch != hookEpoch;
        }

        if (error is not null)
        {
            return new LuaResumeResult(error.Value, error);
        }

        if (co.Yielding)
        {
            return new LuaResumeResult(LuaResumeKind.Yielded, co.Top - co.ResultBase);
        }

        co.ResultBase = 0;
        co.Fault = null;
        return new LuaResumeResult(LuaResumeKind.Completed, co.Top);
    }

    /// <summary>Clears the values a resume left (<see cref="Resume"/>), once the caller has them.</summary>
    public static void ReleaseResults(LuaThread co)
    {
        co.ClearSlots(co.ResultBase, co.Top);
        co.Top = co.ResultBase;
    }

    // A resume that didn't run the coroutine, which stays as it was. Its message has no position, as PUC-Rio's.
    private static LuaResumeResult Refused(LuaThread co, string message)
    {
        co.ResultBase = co.Top;
        return new LuaResumeResult(new LuaValue(co.Engine.Strings.Pin(LuaString.Utf8.GetBytes(message), owner: null)), null);
    }
}
