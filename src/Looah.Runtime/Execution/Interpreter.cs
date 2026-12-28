using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Looah.Frontend;
using Looah.Frontend.Ir;

namespace Looah;

/// <summary>Where <see cref="Interpreter.Run"/> starts.</summary>
internal enum RunEntry : byte
{
    /// <summary>At the frame on top, a Lua function's.</summary>
    Frame,

    /// <summary>At the call the .NET function on top asked for.</summary>
    Pending,

    /// <summary>At the continuation of the .NET function on top, with the results of what it waited for.</summary>
    Continue,

    /// <summary>At the continuation of the .NET function on top, whose protected call failed.</summary>
    ContinueFailed,
}

/// <summary>
/// The interpreter: one <c>switch</c> loop over the packed instructions, entered from the thread's saved frame state
/// (D-017, D-025). A Lua-to-Lua call pushes a frame and continues the same loop (engine R3); so does a metamethod
/// written in Lua (design D2). The loop is left only when the frame it was entered for returns.
/// </summary>
/// <remarks>
/// <para>
/// Register access is unchecked. It rests on the front end's verified invariants: every register an instruction names
/// is below <see cref="LuaProto.MaxStack"/>, every constant and child index is inside its array, and every jump stays
/// inside the code; and on this file's: a Lua frame's slots from <c>Base</c> to <c>Top</c> exist before it runs
/// (<see cref="PrepareFrame"/>), and <c>regs</c> is reloaded after anything that can grow the stack (engine R12).
/// </para>
/// <para>
/// <c>pc</c> is kept in a local and saved to the frame before anything that can call, throw or leave the loop, so an
/// error reports the right line and a caught error resumes the right instruction.
/// </para>
/// </remarks>
internal static class Interpreter
{
    /// <summary>Free slots a .NET function gets above its arguments (LUA_MINSTACK).</summary>
    public const int MinStack = 20;

    /// <summary>
    /// Runs the boundary frame at <paramref name="stopDepth"/> + 1, and the frames it pushes, until it returns. An
    /// error unwinds to the innermost protected frame above <paramref name="stopDepth"/>, and execution continues in
    /// its caller (or returns, if the boundary frame was the protected one). An error with no such frame leaves the
    /// frames in place, gets its traceback, and propagates to whoever entered the engine, who cleans up.
    /// </summary>
    /// <param name="thread">The thread.</param>
    /// <param name="stopDepth">The depth below the boundary frame.</param>
    /// <param name="entry">
    /// How to start: run the frame on top; start the call the .NET function on top asked for (<see cref="CallAt"/>),
    /// so it runs in this loop and errors in it unwind here; or continue the .NET function on top, which yielded, with
    /// the values of the resume.
    /// </param>
    /// <remarks>Returns early, with the frames in place, when the thread yields (<see cref="LuaThread.Yielding"/>).</remarks>
    public static void Run(LuaThread thread, int stopDepth, RunEntry entry = RunEntry.Frame)
    {
        var engine = thread.Engine;
        var hookEpoch = engine.HookEpoch;
        var interrupted = engine.Interrupted;
        RunLoops(thread, stopDepth, entry);

        // A hook changed while this ran, or before it started with the loop around it still to leave (this loop
        // cleared the flag): the loops around this one chose their form before the change, and must leave at their
        // next host-call return to choose again (design D6). Leaving needlessly costs a re-entry, nothing more.
        if (interrupted || engine.HookEpoch != hookEpoch)
        {
            engine.Interrupted = true;
        }
    }

    private static void RunLoops(LuaThread thread, int stopDepth, RunEntry entry)
    {
        LuaException? pending = null;
        var protectedReturn = false;
        while (true)
        {
            if (pending is not null || thread.Raised)
            {
                // Outside the catch block: a throw from inside one would nest exception dispatch on the .NET stack,
                // once per level of .NET-Lua nesting (D-025).
                if (!Unwind(thread, stopDepth, pending, out var resumeHost))
                {
                    // Raise checked that a frame here catches a raised error, so this one was thrown.
                    System.Diagnostics.Debug.Assert(pending is not null, "A raised error had no protected frame in its loop.");

                    // Leaving this loop: frames below it may hold the xpcall whose handler must see these frames, which
                    // the .NET code between here and there drops on the way out. The traceback is made by the
                    // outermost entry's exception filter, which runs while every frame is still in place.
                    RunOuterHandler(thread, stopDepth, pending);

                    // Run can't tell the loop that catches this of a hook changed meanwhile, so that loop always chooses
                    // its form again.
                    thread.Engine.Interrupted = true;
                    ExceptionDispatchInfo.Throw(pending);
                }

                pending = null;
                if (thread.Depth <= stopDepth)
                {
                    return;
                }

                // A call protected by a host function's continuation failed: continue the function with the error.
                entry = resumeHost ? RunEntry.ContinueFailed : RunEntry.Frame;

                // Otherwise pcall's level returned false and the error: its return event, inside the try, so an error
                // in the hook unwinds like any other.
                protectedReturn = !resumeHost;
            }

            try
            {
                if (protectedReturn)
                {
                    protectedReturn = false;
                    LuaHooks.ProtectedCallReturn(thread);
                }

                if (entry != RunEntry.Frame && !Start(thread, stopDepth, ref entry))
                {
                    if (thread.Leaving is LeaveReason.Error or LeaveReason.Collect && Interrupted(thread, stopDepth, ref entry))
                    {
                        continue;
                    }

                    return;
                }

                var engine = thread.Engine;
                if (engine.Interpreting++ == 0)
                {
                    engine.StackStart = CompiledOps.StackPointer();
                }

                try
                {
                    // The loop's form follows the thread's hook as it is now; a change while it runs makes it leave
                    // and come back here (LuaThread.SetHook).
                    if (thread.HookMask != LuaHookMask.None)
                    {
                        Execute<HooksOn>(thread, stopDepth);
                    }
                    else if (!engine.RunsCompiled)
                    {
                        Execute<HooksOff>(thread, stopDepth);
                    }
                    else
                    {
                        Execute<Tiered>(thread, stopDepth);
                    }
                }
                finally
                {
                    engine.Interpreting--;
                }

                if (engine.Interrupted && Interrupted(thread, stopDepth, ref entry))
                {
                    continue;
                }

                return;
            }
            catch (LuaException e)
            {
                pending = e;
            }
        }
    }

    /// <summary>
    /// Starts a coroutine: calls the function in its slot 0 with the <paramref name="nargs"/> values above it, and runs
    /// it until it returns, leaving its results from slot 0, or yields.
    /// </summary>
    public static void StartThread(LuaThread co, int nargs) => CallBoundary(co, 0, nargs, -1);

    // Calls the value at func in a boundary frame and runs it in a loop of its own, until it returns or yields. pcall
    // and xpcall too: called from .NET they run as ordinary functions (ProtectedCallBody), and a call a .NET function
    // asks for runs in that loop, where errors in it unwind.
    private static void CallBoundary(LuaThread thread, int func, int nargs, int results)
    {
        var function = ResolveCallable(thread, func, ref nargs, register: -1);
        if (function is LuaClosure closure)
        {
            var depth = EnterLua(thread, closure, func, nargs, results, FrameKind.Boundary);
            Run(thread, depth - 1);
            return;
        }

        var host = Unsafe.As<HostFunction>(function);
        var hostDepth = PushHostFrame(thread, host, func, nargs, results, protect: false, handler: false, FrameKind.Boundary);
        var context = new LuaCallContext(thread, func, nargs, host);
        var count = Invoke(thread, host.Body, ref context);
        if (count != LuaCallContext.Continue)
        {
            FinishHost(thread, hostDepth, count);
            return;
        }

        if (thread.Pending == PendingKind.Error)
        {
            Raise(thread); // throws, as nothing in this frame catches it: before a loop starts that would rethrow it
        }

        Run(thread, hostDepth - 1, RunEntry.Pending);
    }

    /// <summary>
    /// Continues a coroutine that yielded, once the resume's values are in place from the yielding function's
    /// <see cref="CallInfo.Pc"/>: runs that function's continuation, then the frames below.
    /// </summary>
    public static void ContinueThread(LuaThread co) => Run(co, -1, RunEntry.Continue);

    // Starts the loop at a .NET function rather than a Lua frame. Returns false if nothing is left for the loop to run:
    // the frames the entry continued have finished, the thread yielded, or an error is to be unwound.
    private static bool Start(LuaThread thread, int stopDepth, ref RunEntry entry)
    {
        var start = entry;
        entry = RunEntry.Frame;
        if (start == RunEntry.Pending)
        {
            return RunHost(thread, stopDepth + 1);
        }

        return ResumeHost(thread, succeeded: start == RunEntry.Continue, out var kind) || AfterHost(thread, kind);
    }

    // Execute left early, at a .NET function's return (or finished with something asked for). A yield leaves every
    // loop up to its resume; a raised error is unwound by this loop; a collection runs now that the loop's locals are
    // off the stack (D-065), and after it the finalizers, whose errors unwind from here (D-097). Returns true if the loop
    // continues: where it left off, at the function that asked for the collection, or where the error is caught.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Interrupted(LuaThread thread, int stopDepth, ref RunEntry entry)
    {
        if (thread.Yielding)
        {
            return false;
        }

        if (thread.Raised)
        {
            return true;
        }

        var engine = thread.Engine;
        engine.Interrupted = false;
        var waits = thread.Leaving == LeaveReason.Collect;   // the function on top, for the collection (CollectThen)
        if (waits)
        {
            thread.Leaving = LeaveReason.None;
            entry = RunEntry.Continue;
        }

        if (waits || engine.CollectRequested)
        {
            engine.CollectNow();
            engine.RunFinalizers(raise: waits && thread.PendingRaise);
        }
        else if (engine.FinalizersRequested)
        {
            engine.RunFinalizers();
        }

        return thread.Depth > stopDepth;
    }

    /// <summary>
    /// Execute's exit after a .NET function returned to a call instruction with <see cref="LuaEngine.Interrupted"/>
    /// set. For a collection, clears the calling frame's registers from <paramref name="from"/> to
    /// <paramref name="to"/>: every register from a call's base up is a temporary, so above its results they are dead,
    /// as PUC-Rio's collector, which marks only up to the C function's top, treats them (D-065). A yield leaves the
    /// stack as it is, and so does a raised error, whose handler may read the frames.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Leave(LuaThread thread, int from, int to)
    {
        if (thread.Leaving == LeaveReason.None)
        {
            thread.ClearSlots(from, to);
        }
    }

    // The host function on top asked to raise an error (LuaCallContext.Raise). If a frame of the running loop catches
    // it, the loop leaves, as for a yield, and Run unwinds without a .NET exception (D-084). Otherwise the error has .NET
    // frames to pass, so it is thrown.
    private static void Raise(LuaThread thread)
    {
        thread.Pending = PendingKind.None;
        for (var d = thread.Depth; ; d--)
        {
            ref var ci = ref thread.Frames[d];
            if (ci.Protected)
            {
                thread.Leaving = LeaveReason.Error;
                thread.Engine.Interrupted = true;
                return;
            }

            // The bottom frame of every loop: what is below it belongs to another.
            if (ci.Kind == FrameKind.Boundary)
            {
                var error = thread.RaisedError;
                thread.RaisedError = default;
                throw new LuaException(error);
            }
        }
    }

    // The error Raise left for the loop to unwind. The loop starts again after it and chooses its form then, so of the
    // reasons to leave it only a collection and finalizers are still to come.
    private static LuaValue TakeRaised(LuaThread thread)
    {
        var error = thread.RaisedError;
        thread.RaisedError = default;
        thread.Leaving = LeaveReason.None;
        thread.Engine.Interrupted = thread.Engine.HasRequests;
        return error;
    }

    // Finds the innermost protected frame above stopDepth. If there is one, calls its handler (if any) with the frames
    // still in place, closes the frame's upvalues, stores false and the error where the protected call's results go,
    // and drops the frames above its caller. Returns false if there is none. The error is the exception, or, for one
    // raised without one (Raise), null: the thread has its value.
    private static bool Unwind(LuaThread thread, int stopDepth, LuaException? error, out bool resumeHost)
    {
        resumeHost = false;
        var d = thread.Depth;
        while (d > stopDepth && !thread.Frames[d].Protected)
        {
            d--;
        }

        if (d <= stopDepth)
        {
            return false;
        }

        // Read the frame before the handler runs: it can push frames and reallocate the array.
        ref var ci = ref thread.Frames[d];
        var func = ci.Func;
        var wanted = ci.Results;
        var hasHandler = ci.Aux != 0;
        var forIn = ci.Kind == FrameKind.ForIn;
        var continued = ci.Kind == FrameKind.Continue;
        var handler = hasHandler ? thread.Stack[func - 1] : default;
        LuaValue value;
        if (error is not null)
        {
            value = HandledValue(thread, error, handler, func);
        }
        else
        {
            // Taken before the handler runs, whose own loop must not see it.
            value = TakeRaised(thread);
            if (hasHandler)
            {
                value = CallHandler(thread, handler, value);
            }
        }

        if (continued)
        {
            // A call a host function protected with CallProtectedThen: its continuation gets the error value as the
            // one result, at the call's slot (Run continues it).
            thread.DropFrames(d - 1, func);
            thread.Stack[func] = value;
            thread.Top = func + 1;
            resumeHost = true;
            return true;
        }

        thread.DropFrames(d - 1, func - 1);
        StoreStatus(thread, func - 1, wanted, false, value);
        if (forIn)
        {
            // A protected iterator (for ... in pcall, f) failed: the loop still takes the status as its control value.
            LuaHooks.CompleteForIn(thread);
        }

        return true;
    }

    /// <summary>
    /// The value a protected call reports for <paramref name="error"/>: the error itself, what the handler made of it
    /// (run now, or already run while the frames were in place), or "error in error handling".
    /// </summary>
    /// <param name="thread">The thread.</param>
    /// <param name="error">The error.</param>
    /// <param name="handler">The protected frame's handler, or nil for pcall.</param>
    /// <param name="frame">The protected frame's function slot, which identifies it.</param>
    public static LuaValue HandledValue(LuaThread thread, LuaException error, LuaValue handler, int frame)
    {
        if (error.InHandler)
        {
            return ErrorInErrorHandling(thread);
        }

        if (handler.IsNil)
        {
            return error.Value;
        }

        if (error.HandledAt != frame)
        {
            error.HandledValue = CallHandler(thread, handler, error.Value);
            error.HandledAt = frame;
        }

        return error.HandledValue;
    }

    /// <summary>
    /// For an error that no protected frame above <paramref name="stopDepth"/> catches: if the innermost protected frame
    /// from there down belongs to <c>xpcall</c>, runs its handler now, while the frames where the error happened are still
    /// in place (design D3). Stops at <c>pcall</c> run as a .NET function, which catches the error itself.
    /// </summary>
    /// <returns>
    /// What the handler made of the error, or the error's value. The frame's <see cref="Unwind"/> reports it when the error
    /// is leaving a loop; a .NET function that caught the error returns it (<see cref="LuaCallContext.CaughtValue"/>).
    /// </returns>
    public static LuaValue RunOuterHandler(LuaThread thread, int stopDepth, LuaException error)
    {
        // Inside a handler, an error belongs to CallHandler, which retries the handler itself; running the xpcall's
        // handler from here as well would recurse.
        if (error.InHandler || thread.HandlerDepth > 0)
        {
            return error.Value;
        }

        for (var d = Math.Min(stopDepth, thread.Depth); d >= 0; d--)
        {
            ref var ci = ref thread.Frames[d];
            if (ci.Function is HostFunction { Kind: not HostFunctionKind.Plain })
            {
                return error.Value;
            }

            if (ci.Protected)
            {
                return HandledValue(thread, error, ci.Aux != 0 ? thread.Stack[ci.Func - 1] : default, ci.Func);
            }
        }

        return error.Value;
    }

    /// <summary>
    /// Calls an error handler with the error, as <c>xpcall</c>'s. If the handler fails, it is called again with its own
    /// error, as PUC-Rio's <c>luaG_errormsg</c> does, until it succeeds or the nesting limit is reached; then the result
    /// is "error in error handling".
    /// </summary>
    public static LuaValue CallHandler(LuaThread thread, LuaValue handler, LuaValue error)
    {
        // An error raised in a hook runs the handler while the hook's frames are still in place. PUC-Rio runs it with
        // hooks off then; looah runs it with them on, so a handler can't escape a host's count hook (an instruction
        // budget) by looping.
        var inHook = thread.InHook;
        thread.InHook = false;
        try
        {
            return CallHandlerCore(thread, handler, error);
        }
        finally
        {
            thread.InHook = inHook;
        }
    }

    private static LuaValue CallHandlerCore(LuaThread thread, LuaValue handler, LuaValue error)
    {
        thread.HandlerDepth++;
        var depth = thread.Depth;
        var top = thread.Top;
        var scratch = ScratchSlot(thread);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return CallNow(thread, handler, error, default, default, nargs: 1, results: 1);
                }
                catch (LuaException e)
                {
                    // The error stops here, so drop what the handler left: its frames, the upvalues they opened (which
                    // would otherwise alias slots reused later) and their values.
                    thread.DropFrames(depth, scratch);
                    thread.Top = top;
                    if (e.InHandler || attempt >= thread.Engine.Options.MaxNesting)
                    {
                        return ErrorInErrorHandling(thread);
                    }

                    error = e.Value;
                }
            }
        }
        finally
        {
            if (--thread.HandlerDepth == 0)
            {
                thread.TrimFrames();
            }
        }
    }

    // Pinned and so not charged: at the memory limit it must not become an error of its own on the way out.
    private static LuaValue ErrorInErrorHandling(LuaThread thread) =>
        new(thread.Engine.Strings.Pin("error in error handling"u8, owner: null));

    // Stores a protected call's status and values at status: true or false, then the values, adjusted to wanted
    // (which counts the status). Returns one past the last slot written.
    private static int StoreStatus(LuaThread thread, int status, int wanted, bool ok, LuaValue error)
    {
        var stack = thread.Stack;
        if (wanted == 0)
        {
            return status;
        }

        stack[status] = ok;
        if (wanted == 1)
        {
            return status + 1;
        }

        stack[status + 1] = error;
        if (wanted < 0)
        {
            thread.Top = status + 2;
            return status + 2;
        }

        LuaThread.Clear(stack.AsSpan(status + 2, wanted - 2));
        return status + wanted;
    }

    /// <summary>
    /// Arranges the stack for a call to <paramref name="closure"/> at <paramref name="func"/> with
    /// <paramref name="nargs"/> arguments, and returns the new frame's base. Missing parameters and every register above
    /// the parameters become nil. For a vararg function the extra arguments stay below the base, so <c>...</c>
    /// allocates nothing (design D1). Slots above the frame become nil up to <paramref name="used"/>, the end of the
    /// arguments or of what else lies there.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int PrepareFrame(LuaThread thread, LuaClosure closure, int func, int nargs, int used)
    {
        var p = closure.Proto;
        var numParams = p.NumParams;
        if (p.Varargs == VarargKind.None)
        {
            var @base = func + 1;
            var top = @base + p.MaxStack;
            thread.EnsureStack(top);
            var from = @base + Math.Min(nargs, numParams);

            // Arguments past the parameters are dead, and may lie above the frame's top, where no return would clear
            // them (engine R10): clear them too.
            LuaThread.Clear(thread.Stack.AsSpan(from, Math.Max(top, used) - from));
            return @base;
        }

        return PrepareVarargFrame(thread, closure, func, nargs, used);
    }

    private static int PrepareVarargFrame(LuaThread thread, LuaClosure closure, int func, int nargs, int used)
    {
        var p = closure.Proto;
        var numParams = p.NumParams;
        var actual = Math.Max(nargs, numParams);
        var @base = func + 1 + actual;
        var top = @base + p.MaxStack;
        thread.EnsureStack(top);
        var stack = thread.Stack;
        LuaThread.Clear(stack.AsSpan(func + 1 + nargs, actual - nargs));
        for (var i = 0; i < numParams; i++)
        {
            stack[@base + i] = stack[func + 1 + i];
            stack[func + 1 + i] = default;
        }

        LuaThread.Clear(stack.AsSpan(@base + numParams, Math.Max(top, used) - @base - numParams));
        if (p.Varargs == VarargKind.VarargWithArgTable)
        {
            // Lua 5.1's compatibility 'arg': a table of the extra arguments, with their count in n.
            var extra = actual - numParams;
            var arg = new LuaTable(thread.Engine.Shapes, extra, 1);
            for (var i = 0; i < extra; i++)
            {
                arg[i + 1] = stack[func + 1 + numParams + i];
            }

            arg[thread.Engine.NameN] = extra;
            stack[@base + numParams] = arg;
        }

        return @base;
    }

    /// <summary>Pushes a frame for a call to a Lua function whose arguments are in place, and runs the call hook.</summary>
    public static int EnterLua(LuaThread thread, LuaClosure closure, int func, int nargs, int results, FrameKind kind)
    {
        var depth = PushLuaFrame(thread, closure, func, nargs, results, kind);
        CallHook(thread);
        return depth;
    }

    /// <summary>
    /// <see cref="EnterLua"/> without the call hook, for the loop, which tests for hooks only in its hooked form.
    /// </summary>
    internal static int PushLuaFrame(LuaThread thread, LuaClosure closure, int func, int nargs, int results, FrameKind kind)
    {
        var @base = PrepareFrame(thread, closure, func, nargs, used: func + 1 + nargs);
        var depth = thread.PushFrame();
        thread.Frames[depth].Start(closure, func, @base, @base + closure.Proto.MaxStack, results, kind);
        return depth;
    }

    /// <summary>
    /// <see cref="PushLuaFrame"/> of a call instruction with <paramref name="nargs"/> written in it, in the usual case: no
    /// varargs, and room in both arrays. Returns false, having done nothing, in any other.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryPushLuaFrame(LuaThread thread, LuaClosure closure, int func, int nargs, int results)
    {
        var p = closure.Proto;
        var depth = thread.Depth + 1;
        var frames = thread.Frames;
        var @base = func + 1;
        var top = @base + p.MaxStack;
        if (p.Varargs != VarargKind.None || (uint)depth >= (uint)frames.Length || top > thread.Stack.Length)
        {
            return false;
        }

        // As in PrepareFrame. Arguments past the parameters are among the caller's registers, so in the stack too.
        var from = @base + Math.Min(nargs, p.NumParams);
        LuaThread.Clear(MemoryMarshal.CreateSpan(
            ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(thread.Stack), from), Math.Max(top, @base + nargs) - from));
        thread.Depth = depth;
        frames[depth].Start(closure, func, @base, top, results, FrameKind.Call);
        return true;
    }

    /// <summary>Pushes a frame for a Lua metamethod, placed above the running frame's registers (design D2).</summary>
    public static void PushMetaFrame(LuaThread thread, LuaClosure closure, LuaValue a, LuaValue b, LuaValue c, int nargs, int results, int aux)
    {
        var func = thread.Frames[thread.Depth].Top;
        thread.EnsureStack(func + 1 + nargs);
        var stack = thread.Stack;
        stack[func] = closure;
        stack[func + 1] = a;
        stack[func + 2] = b;
        if (nargs == 3)
        {
            stack[func + 3] = c;
        }

        var depth = PushLuaFrame(thread, closure, func, nargs, results, FrameKind.Meta);
        thread.Frames[depth].Aux = aux;
        CallHook(thread);
    }

    /// <summary>Runs the call hook for the frame just pushed, if the thread has one for calls.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CallHook(LuaThread thread)
    {
        if ((thread.HookMask & LuaHookMask.Call) != 0)
        {
            LuaHooks.Call(thread);
        }
    }

    /// <summary>Runs the return hook for the frame at <paramref name="depth"/> (on top), if the thread has one for returns.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReturnHook(LuaThread thread, int depth)
    {
        if ((thread.HookMask & LuaHookMask.Return) != 0)
        {
            LuaHooks.Return(thread, depth);
        }
    }

    /// <summary>
    /// Calls <paramref name="function"/> with up to three arguments and returns its first result, running a Lua
    /// function in a nested loop. For metamethods called from .NET code, and error handlers.
    /// </summary>
    public static LuaValue CallNow(LuaThread thread, LuaValue function, LuaValue a, LuaValue b, LuaValue c, int nargs, int results)
    {
        var func = ScratchSlot(thread);
        thread.EnsureStack(func + 1 + nargs + MinStack);
        var stack = thread.Stack;
        stack[func] = function;
        stack[func + 1] = a;
        stack[func + 2] = b;
        stack[func + 3] = c;
        var top = thread.Top;
        thread.Top = func + 1 + nargs;
        CallAt(thread, func, nargs, results);
        var result = results > 0 ? thread.Stack[func] : default;
        thread.ClearSlots(func, Math.Max(thread.Top, func + 4));
        thread.Top = top;
        return result;
    }

    /// <summary>The first slot free for a call from .NET code: above the running frame's registers, or the stack top.</summary>
    public static int ScratchSlot(LuaThread thread)
    {
        if (thread.Depth < 0)
        {
            return thread.Top;
        }

        return Math.Max(thread.Frames[thread.Depth].Top, thread.Top);
    }

    /// <summary>
    /// Calls the value at <paramref name="func"/> with the <paramref name="nargs"/> values above it, synchronously, and
    /// leaves the results from <paramref name="func"/> (all of them, with <c>Top</c> after the last, when
    /// <paramref name="results"/> is -1). Counts against the nesting limit (engine R3). On an error the frames are left
    /// in place for the caller's boundary to clean up.
    /// </summary>
    public static void CallAt(LuaThread thread, int func, int nargs, int results)
    {
        var engine = thread.Engine;
        engine.EnterNested(thread);
        thread.NativeCalls++;
        try
        {
            CallBoundary(thread, func, nargs, results);
        }
        catch (Exception e) when (MarkFault(thread, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            thread.NativeCalls--;
            engine.LeaveNested();
        }
    }

    /// <summary>
    /// The function to call at <paramref name="func"/>: the value itself, or its <c>__call</c> metamethod, which then
    /// takes the value as its first argument (§2.8).
    /// </summary>
    public static LuaFunction ResolveCallable(LuaThread thread, int func, ref int nargs, int register)
    {
        var value = thread.Stack[func];
        if (value.TryGetFunction(out var function))
        {
            return function;
        }

        var tm = LuaOps.GetMetamethod(thread.Engine, value, MetaMethod.Call);
        if (!tm.TryGetFunction(out function))
        {
            if (register < 0)
            {
                // Called from .NET or by pcall: no Lua instruction is running, so no position (as lua_call reports it).
                throw LuaErrors.Create(thread, $"attempt to call a {value.TypeName} value", -1);
            }

            LuaErrors.Type(thread, value, register, "call");
        }

        thread.EnsureStack(func + nargs + 2);
        var stack = thread.Stack;
        for (var i = func + nargs; i >= func; i--)
        {
            stack[i + 1] = stack[i];
        }

        stack[func] = tm;
        nargs++;
        thread.Top = func + 1 + nargs;
        return function;
    }

    /// <summary>
    /// Runs a .NET function with the arguments above <paramref name="func"/> and moves its results to
    /// <paramref name="func"/> (after a status when <paramref name="protect"/>, as a protected call's). An exception
    /// it throws becomes a Lua error whose value is the exception as userdata (types-and-errors R6, D-028).
    /// </summary>
    /// <remarks>
    /// <paramref name="kind"/> is <see cref="FrameKind.Host"/> for a call from a Lua instruction, which names the
    /// function in messages, and <see cref="FrameKind.Boundary"/> for a call from .NET, which doesn't.
    /// </remarks>
    /// <returns>
    /// True if the function asked for a call to a Lua function (<see cref="LuaCallContext.CallThen"/>), whose frame is
    /// now running: the caller must enter the loop, which finishes this call when that one returns. False if the call
    /// is finished, with its results in place.
    /// </returns>
    public static bool CallHost(LuaThread thread, HostFunction function, int func, int nargs, int results, bool protect, bool handler = false, FrameKind kind = FrameKind.Host)
    {
        var depth = PushHostFrame(thread, function, func, nargs, results, protect, handler, kind);
        var context = new LuaCallContext(thread, func, nargs, function);
        var count = Invoke(thread, function.Body, ref context);
        if (count != LuaCallContext.Continue)
        {
            FinishHost(thread, depth, count);
            return false;
        }

        return RunHost(thread, depth);
    }

    private static int PushHostFrame(LuaThread thread, HostFunction function, int func, int nargs, int results, bool protect, bool handler, FrameKind kind)
    {
        var depth = thread.PushFrame();
        ref var ci = ref thread.Frames[depth];
        var argsEnd = func + 1 + nargs;
        ci.Start(function, func, func + 1, argsEnd, results, kind);
        ci.Aux = handler ? 1 : 0;
        ci.Protected = protect;
        ci.Continuation = null;

        thread.Top = argsEnd;
        thread.EnsureStack(argsEnd + MinStack);
        CallHook(thread);
        return depth;
    }

    // Runs a host function's body or continuation. Its exceptions, other than Lua errors and failures of the process,
    // become Lua errors whose value is the exception as userdata (types-and-errors R6, D-028).
    //
    // Never inlined: .NET can inline a method with a try, and in Execute that keeps the loop's variables out of registers.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Invoke(LuaThread thread, LuaHostFunction body, ref LuaCallContext context)
    {
        int count;
        Exception? hostError = null;
        try
        {
            count = body(ref context);
        }
        catch (Exception e) when (DropPending(thread) && IsHostError(thread, e))
        {
            hostError = e;
            count = 0;
        }

        if (hostError is not null)
        {
            throw HostError(thread, hostError);
        }

        return CheckPending(thread, count);
    }

    // The exception as a Lua error of this engine. It exists already, so it is counted but never refused.
    internal static LuaException HostError(LuaThread thread, Exception error)
    {
        if (error is LuaException foreign)
        {
            return foreign.In(thread.Engine);
        }

        thread.Engine.Memory.ChargeAlways(MemoryBudget.UserdataSize + MemoryBudget.HostErrorSize);
        return new LuaException(new LuaValue(new LuaUserdata(error)), error);
    }

    // An exception filter: a function that asked for a call and then failed doesn't get it. Always true, and a filter
    // rather than a catch, so no rethrow nests exception dispatch (D-025).
    private static bool DropPending(LuaThread thread)
    {
        thread.Pending = PendingKind.None;
        thread.PendingThen = null;
        thread.RaisedError = default;
        return true;
    }

    // Never inlined, as the other.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Invoke(LuaThread thread, LuaContinuation then, ref LuaCallContext context, bool succeeded, int count)
    {
        int result;
        Exception? hostError = null;
        try
        {
            result = then(ref context, succeeded, count);
        }
        catch (Exception e) when (DropPending(thread) && IsHostError(thread, e))
        {
            hostError = e;
            result = 0;
        }

        if (hostError is not null)
        {
            throw HostError(thread, hostError);
        }

        return CheckPending(thread, result);
    }

    // A function that asked for a call must return Continue, and one that returns Continue must have asked.
    private static int CheckPending(LuaThread thread, int count)
    {
        if ((count == LuaCallContext.Continue) != (thread.Pending != PendingKind.None))
        {
            DropPending(thread);
            throw new InvalidOperationException(count == LuaCallContext.Continue
                ? "A host function returned LuaCallContext.Continue without asking for a call, a yield or an error."
                : "A host function asked for a call, a yield or an error but didn't return LuaCallContext.Continue.");
        }

        return count;
    }

    // Moves the results of the host frame at depth, the last count values pushed, to its function slot, and pops it.
    private static void FinishHost(LuaThread thread, int depth, int count)
    {
        // Above the results, which are below the top (ScratchSlot).
        ReturnHook(thread, depth);
        ref var ci = ref thread.Frames[depth];
        var func = ci.Func;
        var argsEnd = ci.Top;
        var results = ci.Results;
        var top = thread.Top;
        if ((uint)count > (uint)(top - argsEnd) && (uint)count > (uint)(top - func - 1))
        {
            throw new InvalidOperationException($"'{Unsafe.As<HostFunction>(ci.Function).Name}' returned {count} results but pushed fewer.");
        }

        var protectedCall = ci.HasProtectedCallLevel;
        ci.Continuation = null;
        thread.Depth = depth - 1;
        var end = protectedCall
            ? ReturnProtected(thread, top - count, count, func, results)
            : MoveResults(thread, top - count, count, func, results);
        thread.ClearSlots(end, top);
    }

    // The host frame on top asked for a call (the thread's pending call). Starts it, and runs host frames from there
    // without nesting: a host callee runs now, and a finished frame whose caller is waiting continues that caller.
    // Returns true when a Lua frame was pushed, or false once the frame at depth has finished.
    private static bool RunHost(LuaThread thread, int depth)
    {
        while (true)
        {
            if (thread.Pending != PendingKind.Call)
            {
                switch (thread.Pending)
                {
                    case PendingKind.Yield:
                        Suspend(thread);
                        break;
                    case PendingKind.Collect:
                        LeaveToCollect(thread);
                        break;
                    default:
                        Raise(thread);
                        break;
                }

                return false;
            }

            // Start the pending call above the frame on top.
            var then = thread.PendingThen!;
            var func = thread.PendingFunc;
            var nargs = thread.PendingArgs;
            var protect = thread.PendingProtected;
            var handler = thread.PendingHandler;
            thread.Pending = PendingKind.None;
            thread.PendingThen = null;
            ref var waiting = ref thread.Frames[thread.Depth];
            waiting.Continuation = then;
            // A host frame has no pc: this is where the call's results will start, complemented when an xpcall-style
            // handler waits in the slot below, which ContinueHost then drops.
            waiting.Pc = handler ? ~func : func;
            int count;
            var function = protect ? TryResolve(thread, func, ref nargs, handler) : ResolveCallable(thread, func, ref nargs, register: -1);
            if (function is null)
            {
                // A protected call that failed before it started (calling nil): its error is the outcome.
                count = ContinueHost(thread, succeeded: false);
            }
            else if (function is LuaClosure closure)
            {
                var d = PushLuaFrame(thread, closure, func, nargs, -1, FrameKind.Continue);
                ref var ci = ref thread.Frames[d];
                ci.Protected = protect;
                ci.Aux = handler ? 1 : 0;
                CallHook(thread);
                return true;
            }
            else
            {
                var host = Unsafe.As<HostFunction>(function);
                PushHostFrame(thread, host, func, nargs, -1, protect, handler, FrameKind.Continue);
                var context = new LuaCallContext(thread, func, nargs, host);
                count = Invoke(thread, host.Body, ref context);
            }

            // Finish frames until one asks for another call, or the frame at depth is done. Every frame above depth
            // is a call some frame below asked for, so finishing one continues the one below.
            while (count != LuaCallContext.Continue)
            {
                var finishing = thread.Depth;
                FinishHost(thread, finishing, count);
                if (finishing == depth)
                {
                    return false;
                }

                count = ContinueHost(thread, succeeded: true);
            }
        }
    }

    // The host function on top yielded (LuaCallContext.Yield). Its frame waits for the resume, which puts its values where
    // the yielded ones start and runs the continuation; every loop on the .NET stack leaves up to the resume. Refused
    // on the main thread, and while .NET code on this thread waits for Lua (design D2).
    private static void Suspend(LuaThread thread)
    {
        var then = thread.PendingThen!;
        thread.Pending = PendingKind.None;
        thread.PendingThen = null;
        if (!thread.CanYield)
        {
            throw new LuaException(new LuaValue(thread.Engine.Strings.Get("attempt to yield across a .NET call boundary")));
        }

        // The yielded values are the ones the request named; anything the function pushed after it isn't yielded.
        var end = thread.PendingFunc + thread.PendingArgs;
        thread.ClearSlots(end, thread.Top);
        thread.Top = end;

        ref var waiting = ref thread.Frames[thread.Depth];
        waiting.Continuation = then;
        waiting.Pc = thread.PendingFunc;
        thread.ResultBase = thread.PendingFunc;
        thread.Leaving = LeaveReason.Yield;
        thread.Engine.Interrupted = true;
    }

    // The host function on top asked for a collection (LuaCallContext.CollectThen). Its frame waits while the innermost loop
    // leaves the .NET stack, collects, and enters again at the continuation, which gets no values.
    private static void LeaveToCollect(LuaThread thread)
    {
        ref var waiting = ref thread.Frames[thread.Depth];
        waiting.Continuation = thread.PendingThen;
        waiting.Pc = thread.Top;
        thread.Pending = PendingKind.None;
        thread.PendingThen = null;
        thread.Leaving = LeaveReason.Collect;
        thread.Engine.Interrupted = true;
    }

    // ResolveCallable for a call a host function protected: on an error (a value with no __call), leaves the error
    // value (after the handler, if any) as the call's one result and returns null.
    private static LuaFunction? TryResolve(LuaThread thread, int func, ref int nargs, bool handler)
    {
        LuaException error;
        try
        {
            return ResolveCallable(thread, func, ref nargs, register: -1);
        }
        catch (LuaException e)
        {
            error = e;
        }

        var value = HandledValue(thread, error, handler ? thread.Stack[func - 1] : default, func);
        thread.ClearSlots(func, thread.Top);
        thread.Stack[func] = value;
        thread.Top = func + 1;
        return null;
    }

    // Runs the continuation of the host frame on top, whose call finished: its results (or the error value, if it
    // failed) are the values from that call's slot to the top.
    private static int ContinueHost(LuaThread thread, bool succeeded)
    {
        ref var ci = ref thread.Frames[thread.Depth];
        var host = Unsafe.As<HostFunction>(ci.Function);
        var then = ci.Continuation!;
        ci.Continuation = null;
        var results = ci.Pc;
        if (results < 0)
        {
            // CallProtectedThen's handler sits below the results: drop it, so the continuation sees only what it
            // pushed and then the results, as the request promised.
            results = ~results;
            var stack = thread.Stack;
            var top = thread.Top;
            Array.Copy(stack, results, stack, results - 1, top - results);
            stack[top - 1] = default;
            thread.Top = top - 1;
            results--;
        }

        var count = thread.Top - results;
        var context = new LuaCallContext(thread, ci.Func, ci.Top - ci.Func - 1, host);
        return Invoke(thread, then, ref context, succeeded, count);
    }

    /// <summary>
    /// Continues the host frame on top, whose requested call just finished (returned, or failed and stopped at it),
    /// and the frames waiting below it. Returns true if a Lua frame was pushed; otherwise the bottom frame of the
    /// chain finished, and <paramref name="kind"/> says what its caller does next.
    /// </summary>
    private static bool ResumeHost(LuaThread thread, bool succeeded, out FrameKind kind)
    {
        while (true)
        {
            var depth = thread.Depth;
            kind = thread.Frames[depth].Kind;
            var count = ContinueHost(thread, succeeded);
            succeeded = true;
            if (count == LuaCallContext.Continue)
            {
                if (RunHost(thread, depth))
                {
                    return true;
                }

                if (thread.Leaving != LeaveReason.None)
                {
                    // The caller must leave its loop, as at the end of an entry from .NET.
                    kind = FrameKind.Boundary;
                    return false;
                }
            }
            else
            {
                FinishHost(thread, depth, count);
            }

            if (kind != FrameKind.Continue)
            {
                return false;
            }
        }
    }

    // A Lua function a host function asked for returned: continues the host function. Returns false if the loop must
    // return.
    internal static bool ContinueAfterReturn(LuaThread thread) =>
        ResumeHost(thread, succeeded: true, out var kind) || AfterHost(thread, kind);

    // After ResumeHost finished a chain: what the loop does next. Returns false if the loop must return (the
    // finished frame was the bottom frame of an entry from .NET).
    private static bool AfterHost(LuaThread thread, FrameKind kind)
    {
        switch (kind)
        {
            case FrameKind.Boundary:
                return false;
            case FrameKind.ForIn:
                LuaHooks.CompleteForIn(thread);
                return true;
            default:
                return true;
        }
    }

    // Exceptions from host code that become Lua errors of this engine. Its own errors are that already. Out-of-memory and
    // other failures of the process don't, nor does a script's exit (add-host-libraries D7), or a fault of looah's own that
    // left a nested call, of this engine or another, and is passing back out through the host function (R6).
    internal static bool IsHostError(LuaThread thread, Exception e) =>
        e is LuaException error
            ? error.IsForeignTo(thread.Engine)
            : e is not (OutOfMemoryException or InsufficientExecutionStackException or AccessViolationException or LuaExitException)
              && !ReferenceEquals(e, thread.Fault) && !e.Data.Contains(FaultMark);

    // Where an exception says that it is a fault, for other engines: they have threads of their own.
    private const string FaultMark = "Looah.Fault";

    // An exception filter: records a non-Lua exception leaving a call into Lua, so the host functions it passes through
    // don't wrap it as their own error. Never catches.
    internal static bool MarkFault(LuaThread thread, Exception e)
    {
        if (e is not LuaException)
        {
            thread.Fault = e;
            if (!e.Data.IsReadOnly)
            {
                e.Data[FaultMark] = true;
            }
        }

        return false;
    }

    /// <summary>
    /// Moves <paramref name="count"/> results from <paramref name="source"/> to <paramref name="destination"/>, adjusted
    /// to <paramref name="wanted"/> (padding with nil), or all of them with <c>Top</c> after the last when it is -1.
    /// Returns one past the last slot written.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int MoveResults(LuaThread thread, int source, int count, int destination, int wanted)
    {
        var stack = thread.Stack;
        if (wanted < 0)
        {
            if (source != destination)
            {
                stack.AsSpan(source, count).CopyTo(stack.AsSpan(destination));
            }

            thread.Top = destination + count;
            return destination + count;
        }

        var n = Math.Min(count, wanted);
        for (var i = 0; i < n; i++)
        {
            stack[destination + i] = stack[source + i];
        }

        for (var i = n; i < wanted; i++)
        {
            stack[destination + i] = default;
        }

        return destination + wanted;
    }

    // Calls the function at func for a Lua frame, when it isn't a Lua closure: a .NET function (run now), a protected
    // call (a frame), or a value with __call. Returns true if a Lua frame was pushed.
    internal static bool CallOther(LuaThread thread, int func, int nargs, int results, int register, FrameKind kind)
    {
        var function = ResolveCallable(thread, func, ref nargs, register);
        if (function is LuaClosure closure)
        {
            EnterLua(thread, closure, func, nargs, results, kind);
            return true;
        }

        var host = Unsafe.As<HostFunction>(function);
        if (host.Kind == HostFunctionKind.Plain)
        {
            // A host iterator keeps the ForIn kind, so a continuation that finishes it still completes the loop step.
            return CallHost(thread, host, func, nargs, results, protect: false, kind: kind == FrameKind.ForIn ? FrameKind.ForIn : FrameKind.Host);
        }

        return StartProtected(thread, host, func, nargs, results, kind, register);
    }

    // Starts pcall(f, ...) or xpcall(f, handler) at func. Returns true if it pushed a Lua frame for f. register is the
    // calling instruction's function register, or -1 for a call from .NET.
    private static bool StartProtected(LuaThread thread, HostFunction host, int func, int nargs, int results, FrameKind kind, int register = -1)
    {
        if ((thread.HookMask & LuaHookMask.Call) != 0)
        {
            // pcall's own level, which has no frame here (D-057): its call event, as PUC-Rio's C frame gives.
            LuaHooks.Fire(thread, HookEvent.Call);
        }

        if (host.Kind == HostFunctionKind.ProtectedCall)
        {
            if (nargs < 1)
            {
                MissingArgument(thread, 1, register);
            }

            return CallProtected(thread, func + 1, nargs - 1, results, handler: false, kind);
        }

        if (nargs < 2)
        {
            MissingArgument(thread, 2, register);
        }

        // xpcall(f, handler, ...): the handler waits in xpcall's own slot, below f, and the arguments after it move down
        // one to follow f, as LuaJIT 2.1 passes them (add-luajit-extensions D4).
        var stack = thread.Stack;
        var extra = nargs - 2;
        stack[func] = stack[func + 2];
        stack.AsSpan(func + 3, extra).CopyTo(stack.AsSpan(func + 2));
        stack[func + 2 + extra] = default;
        thread.Top = func + 2 + extra;
        return CallProtected(thread, func + 1, extra, results, handler: true, kind);
    }

    // "bad argument #n to 'name' (value expected)" for pcall or xpcall, which have no frame of their own: named and
    // placed as the calling instruction names them, or '?' with no position for a call from .NET.
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void MissingArgument(LuaThread thread, int n, int register)
    {
        if (register < 0)
        {
            throw LuaErrors.Create(thread, $"bad argument #{n} to '?' (value expected)", -1);
        }

        ref var ci = ref thread.Frames[thread.Depth];
        var budget = thread.Engine.Memory;
        var (_, name) = LuaErrors.ObjectName(Unsafe.As<LuaClosure>(ci.Function).Proto, ci.Pc - 1, register, budget);
        LuaErrors.ChargeQuoted(budget, name);
        LuaErrors.Run(thread, $"bad argument #{n} to '{name ?? "?"}' (value expected)");
    }

    /// <summary>
    /// <c>pcall</c> or <c>xpcall</c> run as an ordinary .NET function, when something other than a Lua call
    /// instruction calls it (such as <c>pcall(pcall, f)</c>). Lua calls run them as protected frames instead.
    /// </summary>
    public static int ProtectedCallBody(ref LuaCallContext context, bool withHandler)
    {
        var thread = context.RunningThread;
        var nargs = context.ArgumentCount;
        if (nargs < (withHandler ? 2 : 1))
        {
            context.ThrowArgumentError(withHandler ? 1 : 0, "value expected");
        }

        var func = context.ArgumentBase;
        var handler = withHandler ? thread.Stack[func + 1] : default;
        if (withHandler)
        {
            // f, then the arguments after the handler (LuaJIT 2.1, add-luajit-extensions D4).
            var stack = thread.Stack;
            stack.AsSpan(func + 2, nargs - 2).CopyTo(stack.AsSpan(func + 1));
            nargs--;
            stack[func + nargs] = default;
        }

        thread.Top = func + nargs;
        var depth = thread.Depth;
        LuaException? error = null;
        try
        {
            CallAt(thread, func, nargs - 1, -1);
        }
        catch (LuaException e)
        {
            error = e;
        }

        if (error is null)
        {
            // The results are at func; put the status before them.
            var top = thread.Top;
            thread.EnsureStack(top + 1);
            var stack = thread.Stack;
            for (var i = top; i > func; i--)
            {
                stack[i] = stack[i - 1];
            }

            stack[func] = true;
            thread.Top = top + 1;
            return top + 1 - func;
        }

        // The frames the error abandoned are still in place for the handler.
        var value = HandledValue(thread, error, handler, func);
        thread.DropFrames(depth, func);
        thread.Top = func;
        context.Push(false);
        context.Push(value);
        return 2;
    }

    // Starts a protected call of the value at func (pcall's argument), whose status goes in func - 1. An error before
    // the callee starts, such as calling nil, is its result too.
    private static bool CallProtected(LuaThread thread, int func, int nargs, int results, bool handler, FrameKind kind)
    {
        var depth = thread.Depth;
        LuaException? early = null;
        try
        {
            var function = ResolveCallable(thread, func, ref nargs, register: -1);
            if (function is LuaClosure closure)
            {
                var d = PushLuaFrame(thread, closure, func, nargs, results, kind);
                ref var ci = ref thread.Frames[d];
                ci.Protected = true;
                ci.Aux = handler ? 1 : 0;
                CallHook(thread);
                return true;
            }

            // A host iterator keeps the ForIn kind, so an error in it still completes the loop step (Unwind).
            return CallHost(
                thread, Unsafe.As<HostFunction>(function), func, nargs, results, protect: true, handler,
                kind == FrameKind.ForIn ? FrameKind.ForIn : FrameKind.Host);
        }
        catch (LuaException e) when (thread.Depth == depth)
        {
            early = e;
        }

        var value = HandledValue(thread, early, handler ? thread.Stack[func - 1] : default, func);
        StoreStatus(thread, func - 1, results, false, value);
        LuaHooks.ProtectedCallReturn(thread);
        return false;
    }

    /// <summary>
    /// <see cref="Return"/> from the running frame, <paramref name="ci"/>, for the usual case: at most one result
    /// (<paramref name="hasResult"/>, at <paramref name="first"/>), of which at most one is wanted, from an ordinary call.
    /// Returns false, having done nothing, in any other.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryReturnOne(LuaThread thread, ref CallInfo ci, int depth, int first, bool hasResult)
    {
        var results = ci.Results;
        if ((uint)results > 1 || ci.Kind != FrameKind.Call || ci.Protected)
        {
            return false;
        }

        // The frame's slots, from the function's to its top, are in the stack (engine R12), and the result is one of its
        // registers.
        ref var func = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(thread.Stack), ci.Func);
        if (results != 0)
        {
            func = hasResult ? Unsafe.Add(ref func, first - ci.Func) : default;
        }

        LuaThread.Clear(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref func, results), ci.Top - ci.Func - results));
        thread.Depth = depth - 1;
        return true;
    }

    // Completes a returned frame's results for its caller. Returns what kind of frame it was.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FrameKind Return(LuaThread thread, int depth, int first, int count, out int func, out int aux)
    {
        ref var ci = ref thread.Frames[depth];
        func = ci.Func;
        aux = ci.Aux;
        var wanted = ci.Results;
        var kind = ci.Kind;
        var calleeTop = ci.Top;
        int end;
        if (!ci.HasProtectedCallLevel)
        {
            end = MoveResults(thread, first, count, func, wanted);
        }
        else
        {
            end = ReturnProtected(thread, first, count, func, wanted);
        }

        thread.Depth = depth - 1;

        // Dead slots: the callee's registers and anything above the results (design D4, engine R10).
        thread.ClearSlots(end, Math.Max(calleeTop, first + count));
        return kind;
    }

    private static int ReturnProtected(LuaThread thread, int first, int count, int func, int wanted)
    {
        if (wanted == 0)
        {
            return func - 1;
        }

        var end = MoveResults(thread, first, count, func, wanted < 0 ? -1 : wanted - 1);
        thread.Stack[func - 1] = true;
        return end;
    }

    // A Lua metamethod frame returned: its first result, now at func, completes the caller's instruction. For the hooked
    // loop, a comparison whose test passed also takes the JMP after it, as PUC-Rio's OP_EQ, OP_LT and OP_LE do, so that the
    // JMP isn't counted or traced (D-075).
    internal static void CompleteMeta(LuaThread thread, int func, int aux, bool takeJump)
    {
        ref var ci = ref thread.Frames[thread.Depth];
        var closure = Unsafe.As<LuaClosure>(ci.Function);
        var i = closure.Proto.Code[ci.Pc - 1];
        var stack = thread.Stack;
        var value = stack[func];

        // Cleared first: a CONCAT continuation may push the next metamethod frame into this same slot.
        stack[func] = default;
        var a = Instruction.GetA(i);
        switch (Instruction.GetOp(i))
        {
            case OpCode.GetTable:
            case OpCode.GetGlobal:
            case OpCode.Self:
            case OpCode.Add:
            case OpCode.Sub:
            case OpCode.Mul:
            case OpCode.Div:
            case OpCode.Mod:
            case OpCode.Pow:
            case OpCode.Unm:
            case OpCode.Len:
                stack[ci.Base + a] = value;
                break;
            case OpCode.Eq:
            case OpCode.Lt:
            case OpCode.Le:
            {
                var result = value.IsTruthy != (aux == 1);
                if (result != (a != 0))
                {
                    ci.Pc++;
                }
                else if (takeJump)
                {
                    ci.Pc = TakeJump(closure.Proto.Code, ci.Pc);
                }

                break;
            }

            case OpCode.Concat:
            {
                var b = Instruction.GetB(i);
                var @base = ci.Base;
                stack[aux] = value;
                if (LuaOps.Concat(thread, @base + b, aux, @base, frames: true))
                {
                    thread.Stack[@base + a] = thread.Stack[@base + b];
                }

                break;
            }

            case OpCode.SetTable:
            case OpCode.SetGlobal:
                break;
            default:
                throw new System.Diagnostics.UnreachableException($"A metamethod frame returned to {Instruction.GetOp(i)}.");
        }
    }

    // NEWTABLE and CLOSURE build their object here, not in Execute, and store it straight into the register: the JIT
    // spills a new object to an untracked temporary in a method as large as Execute, which kept the last one alive for
    // as long as Execute ran, past collectgarbage() and through weak tables (D-065).
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void NewTable(LuaThread thread, ref LuaValue register, uint i) =>
        register = new LuaTable(
            thread.Engine.Shapes,
            Instruction.FloatingByteToInt(Instruction.GetB(i)),
            Instruction.FloatingByteToInt(Instruction.GetC(i)));

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void NewClosure(LuaThread thread, LuaClosure parent, int @base, ref LuaValue register, int index)
    {
        var proto = parent.Proto.Protos[index];
        var descriptors = proto.Upvalues;
        thread.Engine.Memory.Charge(MemoryBudget.ClosureSize + LuaClosure.UpvaluesBytes(descriptors.Length));
        var upvalues = LuaClosure.NewUpvalues(descriptors.Length);
        for (var j = 0; j < descriptors.Length; j++)
        {
            var desc = descriptors[j];
            upvalues[j] = desc.InStack ? thread.FindUpvalue(@base + desc.Index) : parent.Upvalues[desc.Index];
        }

        register = new LuaClosure(proto, parent.Env, upvalues);
    }

    // A generic for's iterator returned: continue the loop with its first result, or leave it on nil.
    internal static void CompleteForIn(LuaThread thread)
    {
        ref var ci = ref thread.Frames[thread.Depth];
        var closure = Unsafe.As<LuaClosure>(ci.Function);
        var i = closure.Proto.Code[ci.Pc - 1];
        var cb = ci.Base + Instruction.GetA(i) + 3;
        var stack = thread.Stack;
        if (!stack[cb].IsNil)
        {
            stack[cb - 1] = stack[cb];
            ci.Pc = TakeJump(closure.Proto.Code, ci.Pc);
        }
        else
        {
            ci.Pc++;
        }
    }

    /// <summary>
    /// The target of the JMP at <paramref name="pc"/>, which the compiler always puts after TFORLOOP and after each
    /// test (EQ, LT, LE, TEST, TESTSET). Taken there, as PUC-Rio's opcodes do, so the JMP is never an instruction of its
    /// own to count or trace (design D6). The tests take it only in the hooked loop, where that shows; the unhooked
    /// loop runs the JMP, which is the same jump.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TakeJump(uint[] code, int pc) => Instruction.TargetOf(code[pc], pc);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref LuaValue RK(ref LuaValue regs, LuaValue[] k, int x) =>
        ref Instruction.IsConstant(x) ? ref k[x & Instruction.MaxRKConstant] : ref Unsafe.Add(ref regs, x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int RegisterOf(int rk) => Instruction.IsConstant(rk) ? -1 : rk;

    // LuaJIT's bit operators (add-luajit-3-syntax D10). Outside the loop, because their code in it made scripts that
    // don't use them up to 7% slower (D-098). They run no metamethod, so the frame and the stack stay where they are.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Bits(LuaThread th, uint i, ref LuaValue regs, LuaValue[] k)
    {
        var op = Instruction.GetOp(i);
        var b = Instruction.GetB(i);
        var c = op == OpCode.BNot ? b : Instruction.GetC(i);   // so that both operands are the only one
        ref readonly var rb = ref RK(ref regs, k, b);
        ref readonly var rc = ref RK(ref regs, k, c);
        if (!rb.IsNumber || !rc.IsNumber)
        {
            LuaErrors.BitOperand(th, rb, RegisterOf(b), rc, RegisterOf(c));
        }

        var (x, y) = (rb.NumberUnchecked, rc.NumberUnchecked);
        var result = op switch
        {
            OpCode.BAnd => LuaArithmetic.BAnd(x, y),
            OpCode.BOr => LuaArithmetic.BOr(x, y),
            OpCode.BXor => LuaArithmetic.BXor(x, y),
            OpCode.Shl => LuaArithmetic.Shl(x, y),
            OpCode.Shr => LuaArithmetic.Shr(x, y),
            OpCode.Sar => LuaArithmetic.Sar(x, y),
            _ => LuaArithmetic.BNot(x),
        };
        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, Instruction.GetA(i)), result);
    }

    // FORPREP: the initial value, limit and step from ra become numbers.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ForPrep(LuaThread th, ref CallInfo ci, ref LuaValue ra, int pc)
    {
        ci.Pc = pc;
        if (!LuaOps.ToNumber(ra, out var init))
        {
            LuaErrors.Run(th, "'for' initial value must be a number");
        }

        if (!LuaOps.ToNumber(Unsafe.Add(ref ra, 1), out var limit))
        {
            LuaErrors.Run(th, "'for' limit must be a number");
        }

        if (!LuaOps.ToNumber(Unsafe.Add(ref ra, 2), out var step))
        {
            LuaErrors.Run(th, "'for' step must be a number");
        }

        Unsafe.Add(ref ra, 1) = limit;
        Unsafe.Add(ref ra, 2) = step;
        ra = init - step;
    }

    // SETLIST: b values after the table in register a, or up to the top, from the batch's place in the table.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetList(LuaThread th, ref CallInfo ci, int a, int b, int batch)
    {
        var first = ci.Base + a + 1;
        var n = b != 0 ? b : th.Top - first;
        var stack = th.Stack;
        var table = stack[first - 1].AsTable();
        var offset = (batch - 1) * Instruction.FieldsPerFlush;
        table.Presize(offset + n, 0);
        for (var j = 0; j < n; j++)
        {
            table.RawSet(offset + j + 1, stack[first + j]);
        }

        if (b == 0)
        {
            // Open values past the frame's top are dead now; nothing else would clear them (engine R10).
            th.ClearSlots(Math.Max(first, ci.Top), first + n);
        }
    }

    // VARARG: b - 1 of the extra arguments into the registers from a, or all of them. Can move the stack.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void VarArg(LuaThread th, ref CallInfo ci, int a, int b, int pc)
    {
        var available = ci.Base - ci.Func - 1 - Unsafe.As<LuaClosure>(ci.Function).Proto.NumParams;
        var source = ci.Base - available;
        var first = ci.Base + a;
        var n = b - 1;
        if (b == 0)
        {
            n = available;
            ci.Pc = pc; // growing the stack can raise "stack overflow"
            th.EnsureStack(first + n);
            th.Top = first + n;
        }

        var stack = th.Stack;
        for (var j = 0; j < n; j++)
        {
            stack[first + j] = j < available ? stack[source + j] : default;
        }
    }

    // TAILCALL of a Lua function (D-042): it takes the frame on top, whose results, kind and protection stay. Returns
    // the frame's new base.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int ReplaceFrame(LuaThread th, LuaClosure callee, int func, int nargs)
    {
        ref var ci = ref th.Frames[th.Depth];
        th.CloseUpvalues(ci.Base);
        var destination = ci.Func;
        var oldTop = ci.Top;

        // A loop: a few values, where CopyTo's bulk move is a call. Forward is safe, as the frame's function slot is
        // below func.
        var moving = th.Stack;
        for (var j = 0; j <= nargs; j++)
        {
            moving[destination + j] = moving[func + j];
        }

        // What the replaced frame used, including open arguments past its top, is cleared with the new one's registers.
        var newBase = PrepareFrame(th, callee, destination, nargs, used: Math.Max(oldTop, func + 1 + nargs));
        ci.Function = callee;
        ci.Base = newBase;
        ci.Top = newBase + callee.Proto.MaxStack;
        ci.Pc = 0;

        // Saturates, so a very long chain of tail calls can't wrap the count (it only feeds tracebacks).
        if (ci.TailCalls != int.MaxValue)
        {
            ci.TailCalls++;
        }

        return newBase;
    }

    // The tiered loop enters a frame whose function isn't compiled: counts a call, or a return to it, which counts as a
    // loop's iteration does (add-il-tier D4). Returns the code if this made it.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CompiledCode? WarmEntry(LuaThread th, LuaProto proto, int pc, bool counting)
    {
        proto.Heat -= pc == 0 ? th.Engine.CallHeat : 1;
        return proto.Heat > 0 ? null : Compile(th, proto, counting);
    }

    // The tiered loop jumps back to pc. Returns true, with pc saved, if the loop can go on in compiled code (D2).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool WarmLoop(LuaThread th, LuaProto proto, int pc, bool counting)
    {
        if (counting && !RunsCounting(th))
        {
            return false;
        }

        var compiled = proto.CompiledFor(counting);
        if (compiled is null)
        {
            if (--proto.Heat > 0 || (compiled = Compile(th, proto, counting)) is null)
            {
                return false;
            }
        }
        else if (!CompiledOps.HasStack(th.Engine))
        {
            return false;
        }

        th.Frames[th.Depth].Pc = pc;
        return compiled.Entries[pc];
    }

    // Whether the hooked loop may run code that counts: the engine has a compiler, and the thread's hook, which the hook
    // itself can change, has count events and no others.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool RunsCounting(LuaThread th) => th.HookMask == LuaHookMask.Count && th.Engine.CallHeat != 0;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CompiledCode? Compile(LuaThread th, LuaProto proto, bool counting)
    {
        if (th.Engine.Options.Compiler is not { } compiler)
        {
            proto.Heat = int.MaxValue;   // the loop is here for code generated at build time, which this function hasn't
        }
        else if (proto.CompiledFor(counting) is null && CompiledOps.HasStack(th.Engine))
        {
            // Deep on the .NET stack the code couldn't start, and the JIT, which may run on this thread, needs room as well.
            compiler.Request(th.Engine, proto, counting);
        }

        return proto.CompiledFor(counting);
    }

    // The loop. Runs the frame at the thread's depth, and the frames it pushes, until the frame at stopDepth returns.
    // THooks's members are constants in each instantiation: tests of what is off fold away (design D6).
    [SkipLocalsInit]
    private static void Execute<THooks>(LuaThread th, int stopDepth)
        where THooks : struct, IHookMode
    {
        int depth;
        LuaClosure cl;
        LuaValue[] k;
        uint[] code;
        int @base;
        int pc;
        LuaValue[] stack;
        ref CallInfo ci = ref th.Frames[0];
        ref LuaValue regs = ref Unsafe.NullRef<LuaValue>();

    Enter:
        depth = th.Depth;
        ci = ref th.Frames[depth];
        cl = Unsafe.As<LuaClosure>(ci.Function);
        pc = ci.Pc;
        if (THooks.Tiered && (!THooks.Enabled || RunsCounting(th)))
        {
            var compiled = cl.Proto.CompiledFor(THooks.Enabled) ?? WarmEntry(th, cl.Proto, pc, THooks.Enabled);
            if (compiled is not null && compiled.Entries[pc] && CompiledOps.HasStack(th.Engine))
            {
                // The code's frame is on top and saved. Whatever it ends with, the frames say where to go on.
                var result = compiled.Function(th);
                if (result == CompiledResult.Stopped)
                {
                    return;
                }

                if (!THooks.Enabled || result != CompiledResult.Due)
                {
                    goto Enter;
                }

                // An event may come in the next instructions of the frame on top. Interpret at least those.
                depth = th.Depth;
                ci = ref th.Frames[depth];
                cl = Unsafe.As<LuaClosure>(ci.Function);
                pc = ci.Pc;
            }
        }

        k = cl.Proto.Constants;
        code = cl.Proto.Code;
        @base = ci.Base;

    Reload:
        ci = ref th.Frames[depth];
        stack = th.Stack;
        regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);

        while (true)
        {
            if (THooks.Enabled)
            {
                // Count and line events, as PUC-Rio's luaV_execute tests them: the countdown runs while either is set.
                var mask = th.HookMask;
                if ((mask & (LuaHookMask.Line | LuaHookMask.Count)) != 0
                    && (--th.HookCountdown == 0 || (mask & LuaHookMask.Line) != 0))
                {
                    LuaHooks.Trace(th, pc);

                    // The hook ran on this stack: it may have grown it and the frames.
                    ci = ref th.Frames[depth];
                    stack = th.Stack;
                    regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                }
            }

            var i = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(code), pc++);
            var a = Instruction.GetA(i);
            switch (Instruction.GetOp(i))
            {
                case OpCode.Move:
                    Unsafe.Add(ref regs, a) = Unsafe.Add(ref regs, Instruction.GetB(i));
                    break;

                case OpCode.LoadK:
                    Unsafe.Add(ref regs, a) = k[Instruction.GetBx(i)];
                    break;

                case OpCode.LoadBool:
                    Unsafe.Add(ref regs, a) = Instruction.GetB(i) != 0;
                    if (Instruction.GetC(i) != 0)
                    {
                        pc++;
                    }

                    break;

                case OpCode.LoadNil:
                    MemoryMarshal.CreateSpan(ref Unsafe.Add(ref regs, a), Instruction.GetB(i) - a + 1).Clear();
                    break;

                case OpCode.GetUpval:
                    Unsafe.Add(ref regs, a) = cl.Upvalues[Instruction.GetB(i)].Value;
                    break;

                case OpCode.SetUpval:
                    cl.Upvalues[Instruction.GetB(i)].Value = Unsafe.Add(ref regs, a);
                    break;

                case OpCode.GetGlobal:
                {
                    var env = cl.Env;
                    var key = k[Instruction.GetBx(i)];
                    var value = env.RawGet(key.StringUnchecked);
                    if (!value.IsNil || env.Metatable is null)
                    {
                        Unsafe.Add(ref regs, a) = value;
                        break;
                    }

                    ci.Pc = pc;
                    if (!LuaOps.Index(th, env, key, -1, frames: true, out value))
                    {
                        goto Enter;
                    }

                    th.Stack[@base + a] = value;
                    goto AfterSlow;
                }

                case OpCode.SetGlobal:
                {
                    var env = cl.Env;
                    var key = k[Instruction.GetBx(i)];
                    if (env.Metatable is null)
                    {
                        env.RawSet(key, Unsafe.Add(ref regs, a));
                        break;
                    }

                    ci.Pc = pc;
                    if (!LuaOps.NewIndex(th, env, key, Unsafe.Add(ref regs, a), -1, frames: true))
                    {
                        goto Enter;
                    }

                    goto AfterSlow;
                }

                case OpCode.GetTable:
                {
                    var b = Instruction.GetB(i);
                    var t = Unsafe.Add(ref regs, b);
                    var key = RK(ref regs, k, Instruction.GetC(i));
                    if (t.TryGetTable(out var table))
                    {
                        var value = table.RawGet(key);
                        if (!value.IsNil || table.Metatable is null)
                        {
                            Unsafe.Add(ref regs, a) = value;
                            break;
                        }
                    }

                    goto IndexSlow;
                }

                case OpCode.SetTable:
                {
                    var t = Unsafe.Add(ref regs, a);
                    var key = RK(ref regs, k, Instruction.GetB(i));
                    var value = RK(ref regs, k, Instruction.GetC(i));
                    if (t.TryGetTable(out var table) && table.Metatable is null && !key.IsNil
                        && !(key.IsNumber && double.IsNaN(key.NumberUnchecked)))
                    {
                        table.RawSet(key, value);
                        break;
                    }

                    ci.Pc = pc;
                    if (!LuaOps.NewIndex(th, t, key, value, a, frames: true))
                    {
                        goto Enter;
                    }

                    goto AfterSlow;
                }

                case OpCode.NewTable:
                    NewTable(th, ref Unsafe.Add(ref regs, a), i);
                    break;

                case OpCode.Self:
                {
                    var b = Instruction.GetB(i);
                    var obj = Unsafe.Add(ref regs, b);
                    var key = RK(ref regs, k, Instruction.GetC(i));
                    Unsafe.Add(ref regs, a + 1) = obj;
                    if (obj.TryGetTable(out var table))
                    {
                        var value = table.RawGet(key);
                        if (!value.IsNil || table.Metatable is null)
                        {
                            Unsafe.Add(ref regs, a) = value;
                            break;
                        }
                    }

                    goto IndexSlow;
                }

                case OpCode.Add:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a), rb.NumberUnchecked + rc.NumberUnchecked);
                        break;
                    }

                    goto ArithSlow;
                }

                case OpCode.Sub:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a), rb.NumberUnchecked - rc.NumberUnchecked);
                        break;
                    }

                    goto ArithSlow;
                }

                case OpCode.Mul:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a), rb.NumberUnchecked * rc.NumberUnchecked);
                        break;
                    }

                    goto ArithSlow;
                }

                case OpCode.Div:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a), rb.NumberUnchecked / rc.NumberUnchecked);
                        break;
                    }

                    goto ArithSlow;
                }

                case OpCode.Mod:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a), LuaOps.Mod(rb.NumberUnchecked, rc.NumberUnchecked));
                        break;
                    }

                    goto ArithSlow;
                }

                case OpCode.Pow:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a), Math.Pow(rb.NumberUnchecked, rc.NumberUnchecked));
                        break;
                    }

                    goto ArithSlow;
                }

                case OpCode.Unm:
                {
                    var b = Instruction.GetB(i);
                    var rb = Unsafe.Add(ref regs, b);
                    if (rb.IsNumber)
                    {
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a), -rb.NumberUnchecked);
                        break;
                    }

                    ci.Pc = pc;
                    if (!LuaOps.Arith(th, OpCode.Unm, rb, b, rb, b, frames: true, out var result))
                    {
                        goto Enter;
                    }

                    th.Stack[@base + a] = result;
                    goto AfterSlow;
                }

                case OpCode.Not:
                    Unsafe.Add(ref regs, a) = !Unsafe.Add(ref regs, Instruction.GetB(i)).IsTruthy;
                    break;

                case OpCode.Len:
                {
                    var b = Instruction.GetB(i);
                    var rb = Unsafe.Add(ref regs, b);
                    if (rb.TryGetTable(out var table))
                    {
                        Unsafe.Add(ref regs, a) = table.Length;
                        break;
                    }

                    ci.Pc = pc;
                    if (!LuaOps.Length(th, rb, b, frames: true, out var result))
                    {
                        goto Enter;
                    }

                    th.Stack[@base + a] = result;
                    goto AfterSlow;
                }

                case OpCode.Concat:
                {
                    var b = Instruction.GetB(i);
                    ci.Pc = pc;
                    if (!LuaOps.Concat(th, @base + b, @base + Instruction.GetC(i), @base, frames: true))
                    {
                        goto Enter;
                    }

                    th.Stack[@base + a] = th.Stack[@base + b];
                    goto AfterSlow;
                }

                case OpCode.Jmp:
                    if (a != 0)
                    {
                        th.CloseUpvalues(@base + a - 1);   // a goto leaving captured locals (add-luajit-extensions D2)
                    }

                    pc += Instruction.GetSBx(i);
                    if (THooks.Tiered && Instruction.GetSBx(i) < 0 && WarmLoop(th, cl.Proto, pc, THooks.Enabled))
                    {
                        goto Enter;
                    }

                    break;

                case OpCode.Eq:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    bool result;
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        result = rb.NumberUnchecked == rc.NumberUnchecked;
                    }
                    else if (LuaValue.RawEquals(rb, rc))
                    {
                        result = true;
                    }
                    else if (rb.Type != rc.Type || !(rb.IsTable || rb.IsUserdata))
                    {
                        result = false;
                    }
                    else
                    {
                        ci.Pc = pc;
                        if (!LuaOps.Equal(th, rb, rc, frames: true, out result))
                        {
                            goto Enter;
                        }

                        if (result != (a != 0))
                        {
                            pc++;
                        }
                        else if (THooks.Enabled)
                        {
                            pc = TakeJump(code, pc);
                        }

                        goto AfterSlow;
                    }

                    if (result != (a != 0))
                    {
                        pc++;
                    }
                    else if (THooks.Enabled)
                    {
                        goto JumpAfterTest;
                    }

                    break;
                }

                case OpCode.Lt:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        if ((rb.NumberUnchecked < rc.NumberUnchecked) != (a != 0))
                        {
                            pc++;
                        }
                        else if (THooks.Enabled)
                        {
                            goto JumpAfterTest;
                        }

                        break;
                    }

                    ci.Pc = pc;
                    if (!LuaOps.LessThan(th, rb, rc, frames: true, out var result))
                    {
                        goto Enter;
                    }

                    if (result != (a != 0))
                    {
                        pc++;
                    }
                    else if (THooks.Enabled)
                    {
                        pc = TakeJump(code, pc);
                    }

                    goto AfterSlow;
                }

                case OpCode.Le:
                {
                    ref readonly var rb = ref RK(ref regs, k, Instruction.GetB(i));
                    ref readonly var rc = ref RK(ref regs, k, Instruction.GetC(i));
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        if ((rb.NumberUnchecked <= rc.NumberUnchecked) != (a != 0))
                        {
                            pc++;
                        }
                        else if (THooks.Enabled)
                        {
                            goto JumpAfterTest;
                        }

                        break;
                    }

                    ci.Pc = pc;
                    if (!LuaOps.LessEqual(th, rb, rc, frames: true, out var result))
                    {
                        goto Enter;
                    }

                    if (result != (a != 0))
                    {
                        pc++;
                    }
                    else if (THooks.Enabled)
                    {
                        pc = TakeJump(code, pc);
                    }

                    goto AfterSlow;
                }

                case OpCode.Test:
                    if (Unsafe.Add(ref regs, a).IsTruthy != (Instruction.GetC(i) != 0))
                    {
                        pc++;
                    }
                    else if (THooks.Enabled)
                    {
                        goto JumpAfterTest;
                    }

                    break;

                case OpCode.TestSet:
                {
                    var rb = Unsafe.Add(ref regs, Instruction.GetB(i));
                    if (rb.IsTruthy == (Instruction.GetC(i) != 0))
                    {
                        Unsafe.Add(ref regs, a) = rb;
                        if (THooks.Enabled)
                        {
                            goto JumpAfterTest;
                        }
                    }
                    else
                    {
                        pc++;
                    }

                    break;
                }

                case OpCode.Call:
                {
                    var func = @base + a;
                    var b = Instruction.GetB(i);
                    var nargs = b != 0 ? b - 1 : th.Top - func - 1;
                    var nresults = Instruction.GetC(i) - 1;
                    ci.Pc = pc;
                    if (Unsafe.Add(ref regs, a).AsObject() is LuaClosure callee)
                    {
                        PushLuaFrame(th, callee, func, nargs, nresults, FrameKind.Call);
                        if (THooks.Enabled)
                        {
                            CallHook(th);
                        }

                        goto Enter;
                    }

                    if (CallOther(th, func, nargs, nresults, a, FrameKind.Call))
                    {
                        // A Lua frame is on top. If a .NET function set a hook before continuing with CallThen, leave
                        // so Run chooses the loop's form again; it re-enters at that frame (D-075).
                        if (th.Engine.Interrupted)
                        {
                            return;
                        }

                        goto Enter;
                    }

                    if (th.Engine.Interrupted)
                    {
                        // A collection, a yield or a raised error: Run handles it with this loop off the stack, then re-enters at
                        // ci.Pc, or after the resume (D-065, add-coroutines-and-host-calls D1).
                        Leave(th, nresults >= 0 ? func + nresults : th.Top, ci.Top);
                        return;
                    }

                    goto Reload;
                }

                case OpCode.TailCall:
                {
                    var func = @base + a;
                    var b = Instruction.GetB(i);
                    var nargs = b != 0 ? b - 1 : th.Top - func - 1;
                    ci.Pc = pc;
                    if (!Unsafe.Add(ref regs, a).IsFunction)
                    {
                        ResolveCallable(th, func, ref nargs, a);
                    }

                    if (th.Stack[func].AsObject() is LuaClosure callee)
                    {
                        var newBase = ReplaceFrame(th, callee, func, nargs);
                        if (THooks.Enabled)
                        {
                            // A "call" event, as 5.1 gives for a tail call; its return adds "tail return".
                            CallHook(th);
                        }

                        if (THooks.Tiered)
                        {
                            goto Enter;
                        }

                        // The same frame, so Enter's reads would give exactly these.
                        cl = callee;
                        k = callee.Proto.Constants;
                        code = callee.Proto.Code;
                        @base = newBase;
                        pc = 0;
                        goto Reload;
                    }

                    // A .NET function: an ordinary call for all its results, which the RETURN after this instruction
                    // then returns.
                    if (CallOther(th, func, nargs, -1, a, FrameKind.Call))
                    {
                        if (th.Engine.Interrupted)
                        {
                            return; // as CALL's
                        }

                        goto Enter;
                    }

                    if (th.Engine.Interrupted)
                    {
                        Leave(th, th.Top, ci.Top);
                        return;
                    }

                    goto Reload;
                }

                case OpCode.Return:
                {
                    var first = @base + a;
                    var b = Instruction.GetB(i);
                    var count = b != 0 ? b - 1 : th.Top - first;
                    th.CloseUpvalues(@base);
                    if (THooks.Enabled && (th.HookMask & LuaHookMask.Return) != 0)
                    {
                        // The hook runs above the results (ScratchSlot), at this instruction's line.
                        ci.Pc = pc;
                        LuaHooks.Return(th, depth);
                    }

                    switch (Return(th, depth, first, count, out var func, out var aux))
                    {
                        case FrameKind.Boundary:
                            return;
                        case FrameKind.Meta:
                            CompleteMeta(th, func, aux, takeJump: THooks.Enabled);
                            goto Enter;
                        case FrameKind.ForIn:
                            if (THooks.Enabled)
                            {
                                LuaHooks.CompleteForIn(th);
                            }
                            else
                            {
                                CompleteForIn(th);
                            }

                            goto Enter;
                        case FrameKind.Continue:
                            if (ContinueAfterReturn(th))
                            {
                                // The continuation may have set a hook and asked for a call (CallThen): leave so Run
                                // chooses the loop's form again (D-075).
                                if (th.Engine.Interrupted)
                                {
                                    return;
                                }

                                goto Enter;
                            }

                            return;
                        default:
                            goto Enter;
                    }
                }

                case OpCode.ForLoop:
                {
                    ref var ra = ref Unsafe.Add(ref regs, a);
                    var step = Unsafe.Add(ref regs, a + 2).NumberUnchecked;
                    var index = ra.NumberUnchecked + step;
                    var limit = Unsafe.Add(ref regs, a + 1).NumberUnchecked;
                    if (step > 0 ? index <= limit : limit <= index)
                    {
                        pc += Instruction.GetSBx(i);
                        LuaValue.StoreNumber(ref ra, index);
                        LuaValue.StoreNumber(ref Unsafe.Add(ref regs, a + 3), index);
                        if (THooks.Tiered && WarmLoop(th, cl.Proto, pc, THooks.Enabled))
                        {
                            goto Enter;
                        }
                    }

                    break;
                }

                case OpCode.ForPrep:
                    ForPrep(th, ref ci, ref Unsafe.Add(ref regs, a), pc);
                    pc += Instruction.GetSBx(i);
                    break;

                case OpCode.TForLoop:
                {
                    var cb = @base + a + 3;
                    Unsafe.Add(ref regs, a + 5) = Unsafe.Add(ref regs, a + 2);
                    Unsafe.Add(ref regs, a + 4) = Unsafe.Add(ref regs, a + 1);
                    Unsafe.Add(ref regs, a + 3) = Unsafe.Add(ref regs, a);
                    var nresults = Instruction.GetC(i);
                    ci.Pc = pc;
                    th.Top = cb + 3;
                    if (Unsafe.Add(ref regs, a + 3).AsObject() is LuaClosure iterator)
                    {
                        PushLuaFrame(th, iterator, cb, 2, nresults, FrameKind.ForIn);
                        if (THooks.Enabled)
                        {
                            CallHook(th);
                        }

                        goto Enter;
                    }

                    if (CallOther(th, cb, 2, nresults, a + 3, FrameKind.ForIn))
                    {
                        if (th.Engine.Interrupted)
                        {
                            return; // as CALL's
                        }

                        goto Enter;
                    }

                    if (th.Leaving != LeaveReason.None)
                    {
                        // A host iterator yielded: the resume completes this step (CompleteForIn). Or it raised an
                        // error, which Run unwinds.
                        return;
                    }

                    stack = th.Stack;
                    if (!stack[cb].IsNil)
                    {
                        stack[cb - 1] = stack[cb];
                        pc = TakeJump(code, pc);
                    }
                    else
                    {
                        pc++;
                    }

                    if (th.Engine.Interrupted)
                    {
                        // A collection or a hook change: Run handles it with this loop off the stack, and re-enters
                        // after the step, whose registers are all live. (The call may have moved the frames.)
                        LuaHooks.LeaveForIn(th, depth, pc);
                        return;
                    }

                    if (THooks.Tiered && WarmLoop(th, cl.Proto, pc, THooks.Enabled))
                    {
                        goto Enter;
                    }

                    goto Reload;
                }

                case OpCode.SetList:
                {
                    var c = Instruction.GetC(i);
                    if (c == 0)
                    {
                        c = (int)Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(code), pc++);
                    }

                    SetList(th, ref ci, a, Instruction.GetB(i), c);
                    break;
                }

                case OpCode.Close:
                    th.CloseUpvalues(@base + a);
                    break;

                case OpCode.Closure:
                    NewClosure(th, cl, @base, ref Unsafe.Add(ref regs, a), Instruction.GetBx(i));
                    break;

                case OpCode.VarArg:
                    VarArg(th, ref ci, a, Instruction.GetB(i), pc);
                    goto Reload;

                case OpCode.BAnd:
                case OpCode.BOr:
                case OpCode.BXor:
                case OpCode.Shl:
                case OpCode.Shr:
                case OpCode.Sar:
                case OpCode.BNot:
                    ci.Pc = pc;
                    Bits(th, i, ref regs, k);
                    break;

                default:
                    throw new System.Diagnostics.UnreachableException($"Unknown opcode {Instruction.GetOp(i)}.");
            }

            continue;

        // The hooked loop: a test takes the JMP after it, as in TakeJump. One that goes back is a loop's.
        JumpAfterTest:
            {
                var from = pc;
                pc = TakeJump(code, pc);
                if (pc <= from && WarmLoop(th, cl.Proto, pc, counting: true))
                {
                    goto Enter;
                }

                continue;
            }

        ArithSlow:
            {
                var b = Instruction.GetB(i);
                var c = Instruction.GetC(i);
                ci.Pc = pc;
                if (!LuaOps.Arith(th, Instruction.GetOp(i), RK(ref regs, k, b), RegisterOf(b), RK(ref regs, k, c), RegisterOf(c), frames: true, out var result))
                {
                    goto Enter;
                }

                th.Stack[@base + a] = result;
                goto AfterSlow;
            }

        // GETTABLE and SELF when the raw lookup isn't the answer: R(A) = R(B)[RK(C)] through metamethods. SELF has
        // already copied R(B) to R(A+1), and the compiler never makes B or C that register.
        IndexSlow:
            {
                var b = Instruction.GetB(i);
                ci.Pc = pc;
                if (!LuaOps.Index(th, Unsafe.Add(ref regs, b), RK(ref regs, k, Instruction.GetC(i)), b, frames: true, out var result))
                {
                    goto Enter;
                }

                th.Stack[@base + a] = result;
                goto AfterSlow;
            }

        // A slow path finished without pushing a frame. It may have run a .NET metamethod that set a hook: leave, so
        // Run chooses the loop's form again, and re-enter at pc (D-075). The metamethod may have moved the frames.
        AfterSlow:
            if (th.Engine.Interrupted)
            {
                th.Frames[depth].Pc = pc;
                return;
            }

            goto Reload;
        }
    }
}
