namespace Looah;

/// <summary>
/// <c>debug.sethook</c> and <c>debug.gethook</c> (§5.9), over the runtime's per-thread hooks
/// (<see cref="LuaThread.SetHook"/>, add-debug-and-package-libraries D6), as ldblib's <c>db_sethook</c> and
/// <c>db_gethook</c> take and give them.
/// </summary>
internal sealed partial class DebugLibrary
{
    static partial void InstallHooks(LuaEngine engine, LuaTable debug)
    {
        debug[engine.CreateString("sethook")] = engine.CreateFunction("sethook", SetHook);
        debug[engine.CreateString("gethook")] = engine.CreateFunction("gethook", GetHook);
    }

    // sethook([thread,] hook, mask [, count]): mask letters c, r and l, and count events when count > 0. No hook (nil
    // or nothing) turns hooks off. The hook belongs to the thread: coroutines it creates get the mask and count but no
    // function, as in PUC-Rio, whose hookf looks the Lua hook up by thread.
    private static int SetHook(ref LuaCallContext c)
    {
        var arg = ThreadArgument(ref c, out var thread);
        LuaValue function = default;
        var mask = LuaHookMask.None;
        var count = 0;
        if (!c[arg].IsNil)
        {
            function = c.CheckFunction(arg);
            var letters = c.CheckString(arg + 1).AsSpan();
            count = c.OptionalInt(arg + 2, 0);
            mask |= letters.Contains((byte)'c') ? LuaHookMask.Call : 0;
            mask |= letters.Contains((byte)'r') ? LuaHookMask.Return : 0;
            mask |= letters.Contains((byte)'l') ? LuaHookMask.Line : 0;
            if (count > 0)
            {
                mask |= LuaHookMask.Count;
            }
            else
            {
                count = 0;
            }
        }

        if (thread is null)
        {
            c.SetHook(function, mask, count, inherited: false);
        }
        else
        {
            thread.SetHook(function, mask, count, inherited: false);
        }

        return 0;
    }

    // gethook([thread]): the hook, its mask letters in "crl" order, and its count.
    private static int GetHook(ref LuaCallContext c)
    {
        ThreadArgument(ref c, out var thread);
        var hook = thread is null ? c.GetHook() : thread.GetHook();
        Span<byte> letters = stackalloc byte[3];
        var n = 0;
        if ((hook.Mask & LuaHookMask.Call) != 0)
        {
            letters[n++] = (byte)'c';
        }

        if ((hook.Mask & LuaHookMask.Return) != 0)
        {
            letters[n++] = (byte)'r';
        }

        if ((hook.Mask & LuaHookMask.Line) != 0)
        {
            letters[n++] = (byte)'l';
        }

        c.Push(hook.Function);
        c.Push(c.Engine.CreateString(letters[..n]));
        c.Push(hook.Count);
        return 3;
    }
}
