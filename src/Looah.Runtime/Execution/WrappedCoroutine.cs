namespace Looah;

/// <summary>
/// The function <c>coroutine.wrap</c> returns (<see cref="LuaEngine.CreateCoroutineFunction"/>): each call resumes its
/// coroutine. The coroutine's thread is never a Lua value unless the coroutine itself asks for it, so once it ends the
/// thread goes back to the engine for the next wrap (design D4), and this function forgets it.
/// </summary>
internal sealed class WrappedCoroutine
{
    private LuaThread? _thread;

    public WrappedCoroutine(LuaThread thread) => _thread = thread;

    public int Call(ref LuaCallContext c)
    {
        var thread = _thread;
        var engine = c.Engine;
        LuaResumeResult result;
        if (thread is null)
        {
            result = new LuaResumeResult(new LuaValue(engine.Strings.Get("cannot resume dead coroutine")), null);
        }
        else
        {
            result = c.Resume(thread, c.Arguments);
            if (thread.State == LuaThreadStatus.Dead)
            {
                _thread = null;
                engine.ReturnThread(thread);
            }
        }

        if (result.Succeeded)
        {
            return result.Count;
        }

        // As lbaselib's auxwrap: a string (or number) error gets the position of this function's caller.
        var error = result.Error;
        if (error.IsString || error.IsNumber)
        {
            c.Error(engine.ToText(error), 1);
        }

        throw new LuaException(error, result.Exception?.InnerException);
    }
}
