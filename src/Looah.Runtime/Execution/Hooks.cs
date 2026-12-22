using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// Which form of the interpreter's loop runs (design D6): <see cref="HooksOff"/>, whose hook tests are constants the
/// JIT and the AOT compiler fold away, or <see cref="HooksOn"/>, which tests the thread's mask. The instantiations are
/// over value types known at compile time, so neither needs dynamic code (engine R6).
/// </summary>
internal interface IHookMode
{
    static abstract bool Enabled { get; }
}

/// <summary>The loop for a thread with no hook: no tests.</summary>
internal readonly struct HooksOff : IHookMode
{
    public static bool Enabled => false;
}

/// <summary>The loop for a thread with a hook: tests its mask before each instruction and at calls and returns.</summary>
internal readonly struct HooksOn : IHookMode
{
    public static bool Enabled => true;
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
/// call counted against the nesting limit, with hooks off while it runs. A yield inside it fails as any yield across a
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
        thread.InHook = true;
        try
        {
            Interpreter.CallNow(thread, thread.HookFunction, new LuaValue(names[(int)kind]), lineValue, default, nargs: 2, results: 0);
        }
        finally
        {
            thread.InHook = false;
        }
    }

    private static LuaString[] MakeNames(LuaEngine engine) =>
    [
        engine.Strings.Get("call"),
        engine.Strings.Get("return"),
        engine.Strings.Get("line"),
        engine.Strings.Get("count"),
        engine.Strings.Get("tail return"),
    ];

    /// <summary>
    /// The frame on top was just entered. A Lua frame reports the line of its first instruction meanwhile, as PUC-Rio's
    /// <c>luaD_precall</c> arranges.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Call(LuaThread thread)
    {
        var depth = thread.Depth;
        if (thread.Frames[depth].Function is not LuaClosure)
        {
            Fire(thread, HookEvent.Call);
            return;
        }

        thread.Frames[depth].Pc = 1;
        Fire(thread, HookEvent.Call);
        thread.Frames[depth].Pc = 0;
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

        if (thread.Frames[depth].HasProtectedCallLevel && (thread.HookMask & LuaHookMask.Return) != 0)
        {
            Fire(thread, HookEvent.Return);
        }
    }

    /// <summary>
    /// Count and line events before the instruction at <paramref name="pc"/> of the Lua frame on top, as PUC-Rio's
    /// <c>traceexec</c>: a count event when the countdown ran out, and a line event on entering the function, on a jump
    /// back, or on a new line. The frame's <see cref="CallInfo.Pc"/> is where the last such test (or call) left it,
    /// and becomes this instruction's.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Trace(LuaThread thread, int pc)
    {
        var depth = thread.Depth;
        ref var ci = ref thread.Frames[depth];
        var proto = Unsafe.As<LuaClosure>(ci.Function).Proto;
        var oldPc = ci.Pc;
        ci.Pc = pc + 1;
        var mask = thread.HookMask;
        if ((mask & LuaHookMask.Count) != 0 && thread.HookCountdown == 0)
        {
            thread.HookCountdown = thread.HookCount;
            Fire(thread, HookEvent.Count);
        }

        if ((mask & LuaHookMask.Line) != 0)
        {
            var line = proto.LineAt(pc + 1);
            if (pc == 0 || pc + 1 <= oldPc || line != proto.LineAt(oldPc))
            {
                Fire(thread, HookEvent.Line, line);
            }
        }
    }
}
