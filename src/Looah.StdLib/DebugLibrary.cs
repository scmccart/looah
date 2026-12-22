using System.Buffers;

namespace Looah;

/// <summary>
/// Lua 5.1's <c>debug</c> table (§5.9), with PUC-Rio 5.1.5's results and messages, on the runtime's public frame API
/// (add-debug-and-package-libraries D5, D7; host-ports R9). Not in the safe set: it reads and changes every frame,
/// local, upvalue, metatable and function environment a script's stack and values reach. There is no
/// <c>debug.debug</c>, which needs a console.
/// </summary>
/// <remarks>
/// Where looah has nothing to show, the functions answer as for a value without it: .NET functions have no upvalues and
/// .NET frames no locals; only functions have environments (threads and userdata have none); the <c>pcall</c> level
/// below a protected call has no function. <c>getregistry</c> is a table of this library's own, one per engine, so code
/// that keeps things there works and reaches nothing of the engine.
/// </remarks>
internal sealed partial class DebugLibrary : LuaLibrary
{
    public override string Name => "debug";

    public override void Install(LuaEngine engine)
    {
        var debug = engine.CreateTable(0, 16);
        void Set(string name, LuaHostFunction body) => debug[engine.CreateString(name)] = engine.CreateFunction(name, body);

        var registry = engine.CreateTable();
        Set("getregistry", (ref LuaCallContext c) => c.Return(registry));
        Set("getinfo", GetInfo);
        Set("getlocal", GetLocal);
        Set("setlocal", SetLocal);
        Set("getupvalue", GetUpvalue);
        Set("setupvalue", SetUpvalue);
        Set("getmetatable", GetMetatable);
        Set("setmetatable", SetMetatable);
        Set("getfenv", GetFenv);
        Set("setfenv", SetFenv);
        Set("traceback", Traceback);
        InstallHooks(engine, debug);
        engine.Globals[engine.CreateString("debug")] = debug;
    }

    /// <summary>Where <c>sethook</c> and <c>gethook</c> are added to <paramref name="debug"/>, in a file of their own.</summary>
    static partial void InstallHooks(LuaEngine engine, LuaTable debug);

    // ldblib's getthread: an optional thread before the other arguments. Returns the index of the first of those, and
    // the thread, or null for the running one.
    private static int ThreadArgument(ref LuaCallContext c, out LuaThread? thread)
    {
        if (c[0].TryGetThread(out var t))
        {
            // The running coroutine named explicitly is the running thread, with its levels counted the same way.
            thread = t.Status == LuaThreadStatus.Running ? null : t;
            return 1;
        }

        thread = null;
        return 0;
    }

    private static LuaCallLevel Level(ref LuaCallContext c, LuaThread? thread, int level) =>
        thread is null ? c.GetLevel(level) : thread.GetLevel(level);

    // lua_isnumber: a number, or a string that converts to one.
    private static bool IsNumber(LuaValue value) =>
        value.IsNumber || (value.TryGetString(out var s) && LuaEngine.TryParseNumber(s.AsSpan(), out _));

    // getinfo([thread,] function or level [, what]): a table of what the options ask for (db_getinfo).
    private static int GetInfo(ref LuaCallContext c)
    {
        var arg = ThreadArgument(ref c, out var thread);
        var options = c[arg + 1].IsNil ? null : c.CheckString(arg + 1);
        var what = options is null ? "flnSu"u8 : options.AsSpan();
        var engine = c.Engine;

        LuaFunction? function;
        LuaCallLevel level = default;
        if (IsNumber(c[arg]))
        {
            level = Level(ref c, thread, c.CheckInt(arg));
            if (!level.Exists)
            {
                return c.Return(LuaValue.Nil);
            }

            function = level.Function;
        }
        else if (c[arg].TryGetFunction(out function))
        {
        }
        else
        {
            c.ArgumentError(arg, "function or level expected");
            return 0;
        }

        // A tail call's level has nothing to check the options against, so PUC-Rio takes any.
        if (!level.IsTailCall)
        {
            foreach (var option in what)
            {
                if ("SlunfL"u8.IndexOf(option) < 0)
                {
                    c.ArgumentError(arg + 1, "invalid option");
                }
            }
        }

        var info = engine.CreateTable(0, 2);
        var onLevel = level.Exists;
        void Field(string name, LuaValue value) => info[engine.CreateString(name)] = value;
        LuaValue Text(string? text) => text is null ? LuaValue.Nil : engine.CreateString(text);

        if (what.Contains((byte)'S'))
        {
            Field("source", Text(onLevel ? level.Source : function!.Source));
            Field("short_src", Text(onLevel ? level.ShortSource : function!.ShortSource));
            Field("linedefined", onLevel ? level.LineDefined : function!.LineDefined);
            Field("lastlinedefined", onLevel ? level.LastLineDefined : function!.LastLineDefined);
            Field("what", Text(onLevel ? level.What : function!.What));
        }

        if (what.Contains((byte)'l'))
        {
            Field("currentline", onLevel ? level.CurrentLine : -1);
        }

        if (what.Contains((byte)'u'))
        {
            Field("nups", onLevel ? level.UpvalueCount : function!.UpvalueCount);
        }

        if (what.Contains((byte)'n'))
        {
            // A tail call's name is empty rather than absent, as in PUC-Rio.
            Field("name", Text(level.IsTailCall ? "" : onLevel ? level.Name : null));
            Field("namewhat", Text(onLevel ? level.NameWhat : ""));
        }

        if (what.Contains((byte)'L'))
        {
            Field("activelines", function is null || function.What == "C" ? LuaValue.Nil : ActiveLines(engine, function));
        }

        if (what.Contains((byte)'f'))
        {
            Field("func", function);
        }

        return c.Return(info);
    }

    // The lines with code, each as a key with the value true (collectvalidlines).
    private static LuaTable ActiveLines(LuaEngine engine, LuaFunction function)
    {
        var lines = engine.CreateTable();
        foreach (var line in function.InstructionLines)
        {
            lines[line] = true;
        }

        return lines;
    }

    // getlocal([thread,] level, local): its name and value, or nil.
    private static int GetLocal(ref LuaCallContext c)
    {
        var arg = ThreadArgument(ref c, out var thread);
        var level = Level(ref c, thread, c.CheckInt(arg));
        if (!level.Exists)
        {
            c.ArgumentError(arg, "level out of range");
        }

        var name = level.GetLocal(c.CheckInt(arg + 1), out var value);
        return name is null ? c.Return(LuaValue.Nil) : c.Return(c.Engine.CreateString(name), value);
    }

    // setlocal([thread,] level, local, value): the local's name, or nil.
    private static int SetLocal(ref LuaCallContext c)
    {
        var arg = ThreadArgument(ref c, out var thread);
        var level = Level(ref c, thread, c.CheckInt(arg));
        if (!level.Exists)
        {
            c.ArgumentError(arg, "level out of range");
        }

        var value = c.CheckAny(arg + 2);
        var name = level.SetLocal(c.CheckInt(arg + 1), value);
        return c.Return(name is null ? LuaValue.Nil : c.Engine.CreateString(name));
    }

    // getupvalue(f, up): its name and value, or nothing for a .NET function or past the last.
    private static int GetUpvalue(ref LuaCallContext c)
    {
        var index = c.CheckInt(1);
        var name = c.CheckFunction(0).GetUpvalue(index, out var value);
        return name is null ? 0 : c.Return(c.Engine.CreateString(name), value);
    }

    // setupvalue(f, up, value): its name, or nothing.
    private static int SetUpvalue(ref LuaCallContext c)
    {
        var value = c.CheckAny(2);
        var index = c.CheckInt(1);
        var name = c.CheckFunction(0).SetUpvalue(index, value);
        return name is null ? 0 : c.Return(c.Engine.CreateString(name));
    }

    // getmetatable(v): raw, so __metatable doesn't hide it.
    private static int GetMetatable(ref LuaCallContext c)
    {
        var mt = c.Engine.GetMetatable(c.CheckAny(0));
        return c.Return(mt is null ? LuaValue.Nil : mt);
    }

    // setmetatable(v, mt): a table's or userdata's own, or the one every value of v's type shares in this engine, even
    // past __metatable. Returns true, as 5.1.5 does.
    private static int SetMetatable(ref LuaCallContext c)
    {
        var mt = c[1];
        if (!(mt.IsTable || (mt.IsNil && c.ArgumentCount >= 2)))
        {
            c.ArgumentError(1, "nil or table expected");
        }

        var table = mt.IsNil ? null : mt.AsTable();
        var value = c[0];
        if (value.TryGetTable(out var t))
        {
            t.Metatable = table;
        }
        else if (value.TryGetUserdata(out var u))
        {
            u.Metatable = table;
        }
        else
        {
            c.Engine.SetTypeMetatable(value.Type, table);
        }

        return c.Return(true);
    }

    // getfenv(o): a function's environment (the globals for a .NET function); nil for anything else, which has none.
    private static int GetFenv(ref LuaCallContext c)
    {
        if (!c.CheckAny(0).TryGetFunction(out var function))
        {
            return c.Return(LuaValue.Nil);
        }

        return c.Return(c.Engine.GetEnvironment(function) ?? c.Engine.Globals);
    }

    // setfenv(o, table): a Lua function's environment. Anything else, including level 0's thread environment (D-066),
    // can't be changed.
    private static int SetFenv(ref LuaCallContext c)
    {
        var env = c.CheckTable(1);
        if (!c[0].TryGetFunction(out var function) || !c.Engine.TrySetEnvironment(function, env))
        {
            c.Error("'setfenv' cannot change environment of given object");
        }

        return c.Return(c[0]);
    }

    // traceback([thread,] [message [, level]]) as db_errorfb, quirks included: a numeric level pops the last argument,
    // which is the level only when it is the last; the message is everything left, concatenated; a message that isn't
    // a string or number is returned as it is.
    private static int Traceback(ref LuaCallContext c)
    {
        var arg = ThreadArgument(ref c, out var thread);
        var count = c.ArgumentCount;
        int level;
        if (IsNumber(c[arg + 1]))
        {
            level = c.CheckInt(arg + 1);
            count--;
        }
        else
        {
            level = thread is null ? 1 : 0;
        }

        var engine = c.Engine;
        var text = engine.Traceback(thread ?? c.Thread, null, level);
        if (count <= arg)
        {
            return c.Return(engine.CreateString(text));
        }

        if (!(c[arg].IsString || c[arg].IsNumber))
        {
            return c.Return(c[arg]);
        }

        // lua_concat of the message parts, the newline and the traceback: the last part that isn't text is the error.
        for (var i = count - 1; i >= arg; i--)
        {
            if (!(c[i].IsString || c[i].IsNumber))
            {
                c.Error(engine.CreateString($"attempt to concatenate a {c[i].TypeName} value"), 0);
            }
        }

        // Measured before anything is built: many parts, each within the limit, can still add up past it.
        var tail = System.Text.Encoding.UTF8.GetBytes(text);
        long total = 1 + tail.Length;
        for (var i = arg; i < count; i++)
        {
            total += engine.ToText(c[i]).AsSpan().Length;
        }

        if (total > engine.Options.MaxStringLength)
        {
            c.Error(engine.CreateString("string length overflow"), 0);
        }

        var buffer = new ArrayBufferWriter<byte>((int)total);
        for (var i = arg; i < count; i++)
        {
            buffer.Write(engine.ToText(c[i]).AsSpan());
        }

        buffer.Write("\n"u8);
        buffer.Write(tail);
        return c.Return(engine.CreateString(buffer.WrittenSpan));
    }
}
