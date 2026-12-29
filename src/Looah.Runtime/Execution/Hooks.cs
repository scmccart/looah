using System.Runtime.CompilerServices;
using Looah.Frontend.Ir;

namespace Looah;

/// <summary>
/// Which form of the interpreter's loop runs (design D6): <see cref="HooksOff"/>, whose tests are constants the JIT and
/// the AOT compiler fold away; <see cref="HooksOn"/>, which tests the thread's mask; or <see cref="Tiered"/>, which counts
/// what is hot and enters compiled code (add-il-tier D3). The instantiations are over value types known at compile time,
/// so none needs dynamic code (engine R6).
/// </summary>
internal interface IHookMode
{
    /// <summary>Whether the loop tests the thread's hook mask.</summary>
    static abstract bool Enabled { get; }

    /// <summary>
    /// Whether the loop runs compiled code, and asks for it. With <see cref="Enabled"/>, only code that counts its
    /// instructions, while the thread's hook has count events and no others (compile-under-count-hook D5).
    /// </summary>
    static abstract bool Tiered { get; }
}

/// <summary>The loop for a thread with no hook, in an engine without compiled code: no tests.</summary>
internal readonly struct HooksOff : IHookMode
{
    public static bool Enabled => false;

    public static bool Tiered => false;
}

/// <summary>
/// The loop for a thread with a hook: tests its mask before each instruction and at calls and returns. Every event comes
/// from here: compiled code has none, and comes back before one is due.
/// </summary>
internal readonly struct HooksOn : IHookMode
{
    public static bool Enabled => true;

    public static bool Tiered => true;
}

/// <summary>The loop for a thread with no hook, in an engine that can have compiled code (<see cref="LuaEngine.RunsCompiled"/>).</summary>
internal readonly struct Tiered : IHookMode
{
    public static bool Enabled => false;

    static bool IHookMode.Tiered => true;
}

/// <summary>The hook events, in <see cref="LuaEngine.HookEventNames"/>'s order.</summary>
internal enum HookEvent : byte
{
    Call,
    Return,
    Line,
    Count,
    TailReturn,
}

/// <summary>
/// Runs a thread's hook (<see cref="LuaThread.SetHook"/>), as PUC-Rio 5.1's <c>luaD_callhook</c> and the debug
/// library's <c>hookf</c> do: the hook is called with the event's name and, for a line event, the line, as a nested
/// call that may use a small reserve beyond the nesting, frame and stack limits, with hooks off while it runs. A yield inside it fails as any yield across a
/// .NET call does; an error in it propagates from the hooked point.
/// </summary>
internal static class LuaHooks
{
    /// <summary>
    /// Calls the hook for <paramref name="kind"/>, unless it is running already, was removed, or is a coroutine's
    /// inherited mask without a function (<see cref="LuaThread.InheritHook"/>).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Fire(LuaThread thread, HookEvent kind, int line = -1)
    {
        if (thread.InHook || thread.HookFunction.IsNil)
        {
            return;
        }

        var names = thread.Engine.HookEventNames ??= MakeNames(thread.Engine);
        var lineValue = line >= 0 ? new LuaValue(line) : default;
        // While InHook is set the call may use the hook reserve (LuaEngine.HookNestingReserve and the rest), so a script
        // at the frame, nesting, stack or memory limit can't refuse it (D-075).
        thread.InHook = true;
        thread.HookDepth = thread.Depth;
        thread.HookBase = Interpreter.ScratchSlot(thread);
        try
        {
            Interpreter.CallNow(thread, thread.HookFunction, new LuaValue(names[(int)kind]), lineValue, default, nargs: 2, results: 0);
        }
        finally
        {
            thread.InHook = false;
        }

        // On an error the frames stay for the catching boundary, which drops them and trims the frames (TrimFrames).
        thread.LeaveHookReserve();
    }

    // Pinned, as the engine keeps them, and so not charged: the first event may come at the memory limit.
    private static LuaString[] MakeNames(LuaEngine engine) =>
    [
        engine.Strings.Pin("call"u8, owner: null),
        engine.Strings.Pin("return"u8, owner: null),
        engine.Strings.Pin("line"u8, owner: null),
        engine.Strings.Pin("count"u8, owner: null),
        engine.Strings.Pin("tail return"u8, owner: null),
    ];

    /// <summary>
    /// The frame on top was just entered. A Lua frame reports the line of its first instruction meanwhile, as PUC-Rio's
    /// <c>luaD_precall</c> arranges.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Call(LuaThread thread)
    {
        var depth = thread.Depth;
        var lua = thread.Frames[depth].Function is LuaClosure;
        if (lua)
        {
            thread.Frames[depth].Pc = 1;
        }

        Fire(thread, HookEvent.Call);

        // Re-indexed: the hook may have grown the frames.
        if (lua)
        {
            thread.Frames[depth].Pc = 0;
        }
    }

    /// <summary>
    /// The frame at <paramref name="depth"/> (on top) is returning: <c>"return"</c>, then a <c>"tail return"</c> for
    /// each tail call it replaced (<c>callrethooks</c>), then, for a function <c>pcall</c> called, the return of
    /// <c>pcall</c>'s level, which looah keeps as a flag on that frame (D-057).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Return(LuaThread thread, int depth)
    {
        Fire(thread, HookEvent.Return);
        for (var tails = thread.Frames[depth].TailCalls; tails > 0 && (thread.HookMask & LuaHookMask.Return) != 0; tails--)
        {
            Fire(thread, HookEvent.TailReturn);
        }

        if (thread.Frames[depth].HasProtectedCallLevel)
        {
            ProtectedCallReturn(thread);
        }
    }

    /// <summary>
    /// The return event of <c>pcall</c>'s level, which has no frame (D-057): after the function it called returned,
    /// after an error stopped at it, or when it failed before calling. Every exit of a protected call comes here.
    /// </summary>
    public static void ProtectedCallReturn(LuaThread thread)
    {
        if ((thread.HookMask & LuaHookMask.Return) != 0)
        {
            Fire(thread, HookEvent.Return);
        }
    }

    /// <summary>
    /// <see cref="Interpreter.CompleteForIn"/>, keeping for the next <see cref="Trace"/> the pc PUC-Rio's
    /// <c>savedpc</c> holds there, TFORLOOP's own: the step stores the loop's next pc in the frame, past the jump back,
    /// which would hide the jump from the line test (D-075).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void CompleteForIn(LuaThread thread)
    {
        var saved = thread.Frames[thread.Depth].Pc;
        Interpreter.CompleteForIn(thread);
        NoteForIn(thread, saved);
    }

    /// <summary>
    /// The unhooked or hooked loop leaving after a host iterator's step, for a hook change: stores the loop's next pc,
    /// as <see cref="CompleteForIn"/> does.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void LeaveForIn(LuaThread thread, int depth, int pc)
    {
        ref var ci = ref thread.Frames[depth];
        NoteForIn(thread, ci.Pc);
        ci.Pc = pc;
    }

    private static void NoteForIn(LuaThread thread, int saved)
    {
        if ((thread.HookMask & LuaHookMask.Line) != 0 && !thread.InHook)
        {
            thread.TracePc = saved;
        }
    }

    /// <summary>
    /// Counts a step that .NET code takes for a script as an instruction, and calls the hook if the count is up.
    /// <see cref="LuaThread.CountSteps"/> leaves that to the next instruction, which is enough where an error unwinds. Where
    /// .NET turns the script's errors into failed tasks and goes on, as when it starts jobs, a script can have it call
    /// itself without end and without one instruction.
    /// </summary>
    public static void CountStep(LuaThread thread)
    {
        thread.CountSteps(1);

        // CountSteps paid what it could, so what is still owed is for the event.
        if (thread.HookOwed > 0 && !thread.InHook && (thread.HookMask & LuaHookMask.Count) != 0)
        {
            thread.HookOwed--;
            thread.HookCountdown = thread.HookCount;
            FireFromHost(thread);
            thread.PayHookDebt();
        }
    }

    // As LuaEngine.Call: the caller may go on after an error, or be the outermost, so this is the boundary that drops the
    // hook's frames.
    private static void FireFromHost(LuaThread thread)
    {
        var depth = thread.Depth;
        var top = thread.Top;
        var func = Interpreter.ScratchSlot(thread);
        try
        {
            Fire(thread, HookEvent.Count);
        }
        catch (LuaException e) when (LuaEngine.AttachTraceback(thread, depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            LuaEngine.Reset(thread, depth, top, func);
        }
    }

    /// <summary>
    /// Count and line events before the instruction at <paramref name="pc"/> of the Lua frame on top, as PUC-Rio's
    /// <c>traceexec</c>: a count event when the countdown ran out, and a line event on entering the function, on a jump
    /// back, or on a new line. The frame's <see cref="CallInfo.Pc"/> is where the last such test (or call) left it,
    /// unless a generic for's step kept another (<see cref="LuaThread.TracePc"/>), and becomes this instruction's.
    /// Inside the hook itself only the countdown runs, as PUC-Rio's does, and no event fires.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Trace(LuaThread thread, int pc)
    {
        ref var ci = ref thread.Frames[thread.Depth];
        var oldPc = ci.Pc;
        ci.Pc = pc + 1;
        var mask = thread.HookMask;
        var count = (mask & LuaHookMask.Count) != 0 && thread.HookCountdown == 0;
        if (count)
        {
            thread.HookCountdown = thread.HookCount;
        }

        if (thread.InHook)
        {
            return;
        }

        if (thread.TracePc != 0)
        {
            oldPc = thread.TracePc;
            thread.TracePc = 0;
        }

        if (count)
        {
            Fire(thread, HookEvent.Count);

            // After the hook, which may have set itself again. The next event comes early if a measurement of the
            // engine's memory cost more than was left until this one (LuaThread.CountSteps).
            thread.PayHookDebt();
        }

        if ((mask & LuaHookMask.Line) != 0)
        {
            var proto = Unsafe.As<LuaClosure>(thread.Frames[thread.Depth].Function).Proto;
            var line = proto.LineAt(pc + 1);
            if (pc == 0 || pc + 1 <= oldPc || line != proto.LineAt(oldPc))
            {
                Fire(thread, HookEvent.Line, line);
            }
        }
    }
}
