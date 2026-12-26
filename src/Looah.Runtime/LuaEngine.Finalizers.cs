using System.Runtime.CompilerServices;

namespace Looah;

// The __gc of userdata (add-userdata-finalizers, D-097).
public sealed partial class LuaEngine
{
    // The nesting levels there must be for a pass: a handler has one turn, and an error for want of them would use it up.
    private const int FinalizerNesting = 2;

    private bool _finalizing;

    /// <summary>Finalizers wait, and a script made one more: they run when the innermost loop next leaves.</summary>
    internal bool FinalizersRequested;

    /// <summary>
    /// Runs the <c>__gc</c> of the userdata that .NET has found to be garbage, the newest first. A host that uses no
    /// <see cref="LuaScheduler"/>, whose pumps do the same, calls it now and then, such as once a frame.
    /// </summary>
    /// <remarks>
    /// It costs next to nothing if none wait. Called by a <c>__gc</c>, or once the engine is disposed, it does nothing.
    /// </remarks>
    /// <exception cref="LuaException">
    /// One raised an error, and the host set no <see cref="LuaEngineOptions.HandlerError"/>. The others wait for the next call.
    /// </exception>
    public void RunFinalizers() => RunFinalizers(raise: false);

    /// <summary>
    /// Has the <c>__gc</c> of <paramref name="userdata"/> run even if its metatable gets one only later. A userdata that is
    /// given a metatable with a <c>__gc</c> doesn't need it.
    /// </summary>
    /// <exception cref="LuaException">"not enough memory", only while a script runs.</exception>
    public void KeepForFinalizer(LuaUserdata userdata)
    {
        ArgumentNullException.ThrowIfNull(userdata);
        if (userdata.Finalizer is null)
        {
            Memory.AddFinalizer(userdata);
        }
    }

    /// <summary>As the public one, but if <paramref name="raise"/> is true an error always goes to the caller.</summary>
    internal void RunFinalizers(bool raise)
    {
        FinalizersRequested = false;
        var queue = Memory.Finalizers;
        if (_finalizing || _disposed || !queue.HasWaiting || !CanNest(FinalizerNesting))
        {
            return;
        }

        _finalizing = true;
        try
        {
            if (!Memory.ShouldLook)
            {
                RunWaiting(raise);
                return;
            }

            // Data may be moved from one dead userdata to the next, past the memory limit (MemoryBudget.ShouldLook).
            FindGarbage();
            var much = Memory.LookAtWaiting();
            try
            {
                RunWaiting(raise);
            }
            finally
            {
                // After an error too, or a handler could end each pass before this.
                if (much && !_disposed)
                {
                    FindGarbage();
                    if (Memory.WaitingIsTooMuch())
                    {
                        queue.Discard();
                        if (raise || Options.HandlerError is null)
                        {
                            LuaThrow.NotEnoughMemory();
                        }

                        Options.HandlerError(new LuaException("not enough memory"));
                    }
                }
            }
        }
        finally
        {
            _finalizing = false;
        }
    }

    // Not inlined, so that none of the userdata is left on the .NET stack afterwards.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RunWaiting(bool raise)
    {
        var queue = Memory.Finalizers;
        queue.Take();
        while (!_disposed && queue.Next() is { } finalizer)
        {
            var userdata = finalizer.Userdata;
            var handler = userdata.Metatable?.GetMetamethod(MetaMethod.Gc) ?? default;
            finalizer.Finish(hasHandler: !handler.IsNil);
            if (handler.IsNil)
            {
                continue;
            }

            LuaException error;
            try
            {
                Call(handler, userdata);
                continue;
            }
            catch (LuaException e) when (!raise && Options.HandlerError is not null)
            {
                error = e;
            }

            Options.HandlerError(error);
        }
    }

    /// <summary>
    /// Finalizers wait, and one was added or the memory measured: they run when a .NET function next returns to a script.
    /// </summary>
    internal void RequestFinalizers()
    {
        if (Interpreting > 0 && !_finalizing && !_disposed)
        {
            FinalizersRequested = true;
            Interrupted = true;
        }
    }
}
