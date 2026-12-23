using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// Lua 5.1's <c>debug</c> table (§5.9), with PUC-Rio 5.1.5's results and messages, on the runtime's public frame API
/// (add-debug-and-package-libraries D5, D7; host-ports R9). Not in the safe set: it reads and changes every frame,
/// local, upvalue, metatable and function environment a script's stack and values reach. There is no
/// <c>debug.debug</c>, which needs a console.
/// </summary>
/// <remarks>
/// Where looah has nothing to show, the functions answer as for a value without it: .NET functions have no upvalues and
/// .NET frames only their arguments, read-only; userdata have no environments; the <c>pcall</c> level below a protected
/// call has no function. <c>getregistry</c> is a table of this library's own, one per engine, so code
/// that keeps things there works and reaches nothing of the engine.
/// </remarks>
internal sealed class DebugLibrary : LuaLibrary
{
    public override string Name => "debug";

    public override void Install(LuaEngine engine)
    {
        var debug = engine.CreateTable(0, 16);
        void Set(string name, LuaHostFunction body) => debug[engine.CreateString(name)] = engine.CreateFunction(name, body);

        var registry = engine.CreateTable();
        engine.AddMemoryHolder(new Registry(registry));
        var keys = new InfoKeys(engine);
        var text = new StringState(engine); // one per engine, for tracebacks with a message
        Set("getregistry", (ref LuaCallContext c) => c.Return(registry));
        Set("getinfo", (ref LuaCallContext c) => GetInfo(ref c, keys));
        Set("getlocal", GetLocal);
        Set("setlocal", SetLocal);
        Set("getupvalue", GetUpvalue);
        Set("setupvalue", SetUpvalue);
        var upvalueIds = new ConditionalWeakTable<object, LuaUserdata>(); // per engine, weak: a variable's id lives as long as it
        Set("upvalueid", (ref LuaCallContext c) => UpvalueId(ref c, upvalueIds));
        Set("upvaluejoin", UpvalueJoin);
        Set("getmetatable", GetMetatable);
        Set("setmetatable", SetMetatable);
        Set("getfenv", GetFenv);
        Set("setfenv", SetFenv);
        Set("sethook", SetHook);
        Set("gethook", GetHook);
        Set("traceback", (ref LuaCallContext c) => Traceback(ref c, text));
        engine.Globals[engine.CreateString("debug")] = debug;
    }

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

    // getlocal's and setlocal's [thread,] level: the level, which must exist, and the index of the argument after it.
    private static LuaCallLevel CheckLevel(ref LuaCallContext c, out int next)
    {
        var arg = ThreadArgument(ref c, out var thread);
        var level = Level(ref c, thread, c.CheckInt(arg));
        if (!level.Exists)
        {
            c.ArgumentError(arg, "level out of range");
        }

        next = arg + 1;
        return level;
    }

    // lua_isnumber: a number, or a string that converts to one.
    private static bool IsNumber(LuaValue value) =>
        value.IsNumber || (value.TryGetString(out var s) && LuaEngine.TryParseNumber(s.AsSpan(), out _));

    // getinfo([thread,] function or level [, what]): a table of what the options ask for (db_getinfo).
    private static int GetInfo(ref LuaCallContext c, InfoKeys keys)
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
        else if (!c[arg].TryGetFunction(out function))
        {
            c.ArgumentError(arg, "function or level expected");
            return 0;
        }

        // A tail call's level has nothing to check the options against, so PUC-Rio takes any. Sized for the fields
        // the options ask for.
        var fields = 0;
        foreach (var option in what)
        {
            var index = "SlunfL"u8.IndexOf(option);
            if (index < 0 && !level.IsTailCall)
            {
                c.ArgumentError(arg + 1, "invalid option");
            }

            fields += index switch { 0 => 5, 2 => 3, 3 => 2, < 0 => 0, _ => 1 };
        }

        var info = engine.CreateTable(0, fields);
        var onLevel = level.Exists;
        LuaValue Text(string? text) => text is null ? LuaValue.Nil : engine.CreateString(text);

        if (what.Contains((byte)'S'))
        {
            info[keys.Source] = Text(onLevel ? level.Source : function!.Source);
            info[keys.ShortSource] = Text(onLevel ? level.ShortSource : function!.ShortSource);
            info[keys.LineDefined] = onLevel ? level.LineDefined : function!.LineDefined;
            info[keys.LastLineDefined] = onLevel ? level.LastLineDefined : function!.LastLineDefined;
            info[keys.What] = Text(onLevel ? level.What : function!.What);
        }

        if (what.Contains((byte)'l'))
        {
            info[keys.CurrentLine] = onLevel ? level.CurrentLine : -1;
        }

        if (what.Contains((byte)'u'))
        {
            info[keys.Nups] = onLevel ? level.UpvalueCount : function!.UpvalueCount;
            info[keys.NParams] = onLevel ? level.ParameterCount : function!.ParameterCount; // LuaJIT 2.1 (add-luajit-extensions D4)
            info[keys.IsVararg] = onLevel ? level.IsVararg : function!.IsVararg;
        }

        if (what.Contains((byte)'n'))
        {
            string? name = null;
            var nameWhat = "";
            if (onLevel)
            {
                name = level.GetName(out nameWhat);
            }

            // A tail call's name is empty rather than absent, as in PUC-Rio.
            info[keys.Name] = level.IsTailCall ? LuaString.Empty : NameOrNil(ref c, name);
            info[keys.NameWhat] = Text(nameWhat);
        }

        if (what.Contains((byte)'L'))
        {
            // A .NET function, the only kind with no instructions, has no lines.
            info[keys.ActiveLines] = function is null || function.InstructionLines.IsEmpty ? LuaValue.Nil : ActiveLines(engine, function);
        }

        if (what.Contains((byte)'f'))
        {
            info[keys.Func] = function;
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

    // getlocal([thread,] level, local): its name and value, or nil. As in LuaJIT 2.1 (add-luajit-extensions D4), a
    // function in place of the level gives only the name of its parameter, and a negative local a vararg.
    private static int GetLocal(ref LuaCallContext c)
    {
        var first = ThreadArgument(ref c, out _);
        if (c[first].TryGetFunction(out var function))
        {
            return c.Return(NameOrNil(ref c, function.GetParameterName(c.CheckInt(first + 1))));
        }

        var level = CheckLevel(ref c, out var arg);
        var name = level.GetLocal(c.CheckInt(arg), out var value);
        return name is null ? c.Return(LuaValue.Nil) : c.Return(c.Engine.CreateNameString(name), value);
    }

    private static LuaValue NameOrNil(ref LuaCallContext c, string? name) =>
        name is null ? LuaValue.Nil : c.Engine.CreateNameString(name);

    // setlocal([thread,] level, local, value): the local's name, or nil.
    private static int SetLocal(ref LuaCallContext c)
    {
        var level = CheckLevel(ref c, out var arg);
        var value = c.CheckAny(arg + 1);
        return c.Return(NameOrNil(ref c, level.SetLocal(c.CheckInt(arg), value)));
    }

    // getupvalue(f, up): its name and value, or nothing for a .NET function or past the last.
    private static int GetUpvalue(ref LuaCallContext c)
    {
        var index = c.CheckInt(1);
        var name = c.CheckFunction(0).GetUpvalue(index, out var value);
        return name is null ? 0 : c.Return(c.Engine.CreateNameString(name), value);
    }

    // setupvalue(f, up, value): its name, or nothing.
    private static int SetUpvalue(ref LuaCallContext c)
    {
        var value = c.CheckAny(2);
        var index = c.CheckInt(1);
        var name = c.CheckFunction(0).SetUpvalue(index, value);
        return name is null ? 0 : c.Return(c.Engine.CreateNameString(name));
    }

    // upvalueid(f, n), as in LuaJIT 2.1 (add-luajit-extensions D4): a userdata standing for the variable the upvalue
    // refers to, the same one for every closure sharing it. Each is made once per variable asked about and kept in
    // ids, this engine's weak table, for as long as the variable lives.
    private static int UpvalueId(ref LuaCallContext c, ConditionalWeakTable<object, LuaUserdata> ids)
    {
        var function = c.CheckFunction(0);
        var identity = function.GetUpvalueIdentity(CheckUpvalueIndex(ref c, function, 1))!;
        return c.Return(ids.GetValue(identity, static _ => new LuaUserdata(UpvalueIdentity.Instance)));
    }

    // upvaluejoin(f1, n1, f2, n2): f1's upvalue n1 refers to the variable f2's upvalue n2 does. Nothing returned.
    private static int UpvalueJoin(ref LuaCallContext c)
    {
        var target = CheckLuaFunction(ref c, 0);
        var index = CheckUpvalueIndex(ref c, target, 1);
        var source = CheckLuaFunction(ref c, 2);
        var sourceIndex = CheckUpvalueIndex(ref c, source, 3);
        target.JoinUpvalue(index, source, sourceIndex);
        return 0;
    }

    private static LuaFunction CheckLuaFunction(ref LuaCallContext c, int index)
    {
        var function = c.CheckFunction(index);
        if (function.What == "C")
        {
            c.ArgumentError(index, "Lua function expected");
        }

        return function;
    }

    private static int CheckUpvalueIndex(ref LuaCallContext c, LuaFunction function, int index)
    {
        var n = c.CheckInt(index);
        if ((uint)(n - 1) >= (uint)function.UpvalueCount)
        {
            c.ArgumentError(index, "index out of range");
        }

        return n;
    }

    // getregistry's table, which only its function refers to: a script can fill it and drop that.
    private sealed class Registry(LuaTable table) : ILuaMemoryHolder
    {
        public void MeasureMemory(LuaMemoryMeter meter) => meter.Add(table);
    }

    // What every upvalueid userdata holds: nothing, since only the userdata's own identity matters.
    private sealed class UpvalueIdentity
    {
        public static readonly UpvalueIdentity Instance = new();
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
        var table = Metatables.CheckArgument(ref c, 1);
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

    // getfenv(o): a function's environment (the globals for a .NET function) or a thread's; nil for anything else,
    // which has none.
    private static int GetFenv(ref LuaCallContext c)
    {
        var value = c.CheckAny(0);
        if (value.TryGetFunction(out var function))
        {
            return c.Return(c.Engine.GetEnvironment(function) ?? c.Engine.Globals);
        }

        return c.Return(value.TryGetThread(out var thread) ? thread.Environment : LuaValue.Nil);
    }

    // setfenv(o, table): a Lua function's environment or a thread's. Anything else can't be changed, levels included:
    // debug.setfenv takes none.
    private static int SetFenv(ref LuaCallContext c)
    {
        var env = c.CheckTable(1);
        if (c[0].TryGetThread(out var thread))
        {
            thread.Environment = env;
        }
        else if (!c[0].TryGetFunction(out var function) || !c.Engine.TrySetEnvironment(function, env))
        {
            c.Error(EnvironmentLibrary.SetFenvRefused);
        }

        return c.Return(c[0]);
    }

    // traceback([thread,] [message [, level]]) as db_errorfb, quirks included: a numeric level pops the last argument,
    // which is the level only when it is the last; the message is everything left, concatenated; a message that isn't
    // a string or number is returned as it is.
    private static int Traceback(ref LuaCallContext c, StringState text)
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

        // The running thread's through the context, which leaves a coroutine reusable (design D4).
        var engine = c.Engine;
        var traceback = engine.CreateNameString(thread is null ? c.Traceback(null, level) : engine.Traceback(thread, null, level));
        if (count <= arg)
        {
            return c.Return(traceback);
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

        // Refused with "string length overflow" the moment it would pass the string limit (StringState).
        using var b = text.Begin();
        for (var i = arg; i < count; i++)
        {
            b.Append(engine.ToText(c[i]).AsSpan());
        }

        b.Append((byte)'\n');
        b.Append(traceback.AsSpan());
        return c.Return(b.ToLuaString());
    }

    // sethook([thread,] hook, mask [, count]): mask letters c, r and l, and count events when count > 0. No hook (nil
    // or nothing) turns hooks off. The hook belongs to the thread: coroutines it creates get the mask and count but no
    // function, as in PUC-Rio, whose hookf looks the Lua hook up by thread. The count is kept as given, and the function
    // with an empty mask, for gethook (ldblib's hook table).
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
            mask |= count > 0 ? LuaHookMask.Count : 0;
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

    // getinfo's field names, made once per engine.
    private sealed class InfoKeys(LuaEngine engine)
    {
        public LuaString Source { get; } = engine.CreateString("source");

        public LuaString ShortSource { get; } = engine.CreateString("short_src");

        public LuaString LineDefined { get; } = engine.CreateString("linedefined");

        public LuaString LastLineDefined { get; } = engine.CreateString("lastlinedefined");

        public LuaString What { get; } = engine.CreateString("what");

        public LuaString CurrentLine { get; } = engine.CreateString("currentline");

        public LuaString Nups { get; } = engine.CreateString("nups");

        public LuaString NParams { get; } = engine.CreateString("nparams");

        public LuaString IsVararg { get; } = engine.CreateString("isvararg");

        public LuaString Name { get; } = engine.CreateString("name");

        public LuaString NameWhat { get; } = engine.CreateString("namewhat");

        public LuaString ActiveLines { get; } = engine.CreateString("activelines");

        public LuaString Func { get; } = engine.CreateString("func");
    }
}
