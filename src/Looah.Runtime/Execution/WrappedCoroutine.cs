namespace Looah;

/// <summary>
/// The function <c>coroutine.wrap</c> returns (<see cref="ILuaLibrarySupport.CreateCoroutineFunction"/>): each call resumes its
/// coroutine. The coroutine's thread is never a Lua value unless the coroutine itself asks for it, so once it ends the
/// thread goes back to the engine for the next wrap (design D4), and this function forgets it.
/// </summary>
internal sealed class WrappedCoroutine : ILuaMemoryHolder
{
    private LuaThread? _thread;

    public void MeasureMemory(LuaMemoryMeter meter) => meter.Add(new LuaValue(_thread));

    public WrappedCoroutine(LuaThread thread) => _thread = thread;

    public int Call(ref LuaCallContext c)
    {
        // As lbaselib's auxwrap: a string (or number) error gets the position of this function's caller.
        var thread = _thread;
        var engine = c.Engine;
        if (thread is null)
        {
            c.ThrowError(engine.Strings.Get("cannot resume dead coroutine"), 1);
        }

        var result = c.Resume(thread, c.Arguments);
        if (thread.State == LuaThreadStatus.Dead)
        {
            _thread = null;
            if (!thread.Visible)
            {
                // Nothing can read the frames an error left, so they go now, reused thread or not: a closure that
                // outlives the coroutine then keeps its variables, not the whole stack they were on.
                thread.DropFrames(-1, 0);
            }

            engine.ReturnThread(thread);
        }

        if (result.Succeeded)
        {
            return result.Count;
        }

        var error = result.Error;
        if (error.IsString || error.IsNumber)
        {
            return c.Raise(engine.ToText(error), level: 1);
        }

        // Only a thrown error can carry the .NET exception behind it.
        return result.Exception?.InnerException is { } inner ? throw new LuaException(error, inner) : c.Raise(error);
    }
}
