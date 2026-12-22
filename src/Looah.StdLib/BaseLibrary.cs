namespace Looah;

/// <summary>
/// Lua 5.1's basic functions (§5.1), with PUC-Rio 5.1.5's results and messages, written on the runtime's public API
/// alone (host-ports R9). Functions that call Lua use <see cref="LuaCallContext.CallThen"/>, so none nests a loop.
/// </summary>
internal sealed class BaseLibrary : LuaLibrary
{
    public override string Name => "base";

    public override void Install(LuaEngine engine)
    {
        var g = engine.Globals;
        void Set(string name, LuaHostFunction body) => g[engine.CreateString(name)] = engine.CreateFunction(name, body);

        g[engine.CreateString("_G")] = g;
        g[engine.CreateString("_VERSION")] = engine.CreateString("Lua 5.1");

        Set("assert", Assert);
        Set("error", Error);
        Set("getmetatable", GetMetatable);
        Set("setmetatable", SetMetatable);
        Set("rawequal", static (ref LuaCallContext c) => c.Return(LuaValue.RawEquals(c.CheckAny(0), c.CheckAny(1))));
        Set("rawget", static (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            return c.Return(t.RawGet(c.CheckAny(1)));
        });
        Set("rawset", static (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            c.CheckAny(1);
            c.CheckAny(2);
            t.RawSet(c[1], c[2]);
            return c.Return(t);
        });
        Set("select", Select);
        Set("type", static (ref LuaCallContext c) => c.Return(c.Engine.CreateString(c.CheckAny(0).TypeName)));
        Set("tostring", ToString);
        Set("tonumber", ToNumber);
        Set("unpack", Unpack);
        Set("print", Print);
        Set("load", Load);
        Set("loadstring", LoadString);
        Set("getfenv", GetFenv);
        Set("setfenv", SetFenv);
        Set("collectgarbage", CollectGarbage);

        // The iterators pairs and ipairs hand out: the same function every time, as PUC-Rio's upvalues. pairs's is
        // a function of its own, not the global next (PUC-Rio: pairs({}) ~= next).
        Set("next", Next);
        var next = engine.CreateFunction("next", Next);
        Set("pairs", (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            c.Push(next);
            c.Push(t);
            c.Push(LuaValue.Nil);
            return 3;
        });
        var ipairsStep = engine.CreateFunction("ipairs", IpairsStep);
        Set("ipairs", (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            c.Push(ipairsStep);
            c.Push(t);
            c.Push(0);
            return 3;
        });

        g[engine.CreateString("pcall")] = engine.CreateProtectedCall(withHandler: false);
        g[engine.CreateString("xpcall")] = engine.CreateProtectedCall(withHandler: true);
    }

    private static int Assert(ref LuaCallContext c)
    {
        if (c.CheckAny(0).IsTruthy)
        {
            return c.ArgumentCount; // all its arguments, which are the last values on the stack
        }

        c.Error(c[1].IsNil && c.ArgumentCount < 2 ? "assertion failed!" : OptionalString(ref c, 1, "assertion failed!"));
        return 0;
    }

    private static int Error(ref LuaCallContext c)
    {
        var level = OptionalInt(ref c, 1, 1);
        var value = c[0];
        if ((value.IsString || value.IsNumber) && level > 0)
        {
            value = c.Engine.CreateString(c.Where(level) + c.Engine.ToText(value));
        }

        throw new LuaException(value);
    }

    private static int GetMetatable(ref LuaCallContext c)
    {
        var mt = c.Engine.GetMetatable(c.CheckAny(0));
        if (mt is null)
        {
            return c.Return(LuaValue.Nil);
        }

        var shown = mt.RawGet(c.Engine.CreateString("__metatable"));
        return c.Return(shown.IsNil ? mt : shown);
    }

    private static int SetMetatable(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var mt = c[1];
        if (!(mt.IsTable || (mt.IsNil && c.ArgumentCount >= 2)))
        {
            c.ArgumentError(1, "nil or table expected");
        }

        if (t.Metatable is { } current && !current.RawGet(c.Engine.CreateString("__metatable")).IsNil)
        {
            c.Error("cannot change a protected metatable");
        }

        t.Metatable = mt.IsNil ? null : mt.AsTable();
        return c.Return(t);
    }

    private static int Select(ref LuaCallContext c)
    {
        var n = c.ArgumentCount;
        if (c[0].TryGetString(out var s) && s.Length > 0 && s[0] == (byte)'#')
        {
            return c.Return(n - 1);
        }

        var i = (long)(int)c.CheckInteger(0);
        if (i < 0)
        {
            i = n + i;
        }
        else if (i > n)
        {
            i = n;
        }

        if (i < 1)
        {
            c.ArgumentError(0, "index out of range");
        }

        return (int)(n - i); // the arguments after the index, already the last values on the stack
    }

    private static int ToString(ref LuaCallContext c)
    {
        var value = c.CheckAny(0);
        var mt = c.Engine.GetMetatable(value);
        var tm = mt?.RawGet(c.Engine.CreateString("__tostring")) ?? default;
        if (tm.IsNil)
        {
            return c.Return(c.Engine.ToText(value));
        }

        return c.CallThen(tm, [value], static (ref LuaCallContext c, bool ok, int count) => One(ref c, count));
    }

    // Adjusts a call's results to exactly one, as a call for one result does.
    private static int One(ref LuaCallContext c, int count)
    {
        if (count == 0)
        {
            return c.Return(LuaValue.Nil);
        }

        if (count > 1)
        {
            var first = c.Pushed(count)[0];
            c.Pop(count);
            c.Push(first);
        }

        return 1;
    }

    private static int ToNumber(ref LuaCallContext c)
    {
        var @base = OptionalInt(ref c, 1, 10);
        if (@base == 10)
        {
            var value = c.CheckAny(0);
            if (value.IsNumber)
            {
                return c.Return(value);
            }

            if (value.TryGetString(out var s) && s.TryParseNumber(out var number))
            {
                return c.Return(number);
            }

            return c.Return(LuaValue.Nil);
        }

        var text = c.CheckString(0);
        if (@base is < 2 or > 36)
        {
            c.ArgumentError(1, "base out of range");
        }

        return ParseUnsigned(text.AsSpan(), @base, out var result) ? c.Return(result) : c.Return(LuaValue.Nil);
    }

    // tonumber with a base: C's strtoul (leading space, a sign, 0x for base 16, wrapping and saturating as glibc does),
    // then only trailing space may follow.
    private static bool ParseUnsigned(ReadOnlySpan<byte> s, int @base, out double result)
    {
        result = 0;
        var i = 0;
        while (i < s.Length && IsSpace(s[i]))
        {
            i++;
        }

        var negative = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-'))
        {
            negative = s[i] == '-';
            i++;
        }

        if (@base == 16 && i + 1 < s.Length && s[i] == '0' && (s[i + 1] | 0x20) == 'x' && i + 2 < s.Length && Digit(s[i + 2]) < 16)
        {
            i += 2;
        }

        var start = i;
        ulong value = 0;
        var overflow = false;
        for (; i < s.Length; i++)
        {
            var d = Digit(s[i]);
            if (d >= @base)
            {
                break;
            }

            var next = (value * (ulong)@base) + (ulong)d;
            if (value > (ulong.MaxValue - (ulong)d) / (ulong)@base)
            {
                overflow = true;
            }

            value = next;
        }

        if (i == start)
        {
            return false;
        }

        while (i < s.Length && IsSpace(s[i]))
        {
            i++;
        }

        if (i != s.Length)
        {
            return false;
        }

        if (overflow)
        {
            value = ulong.MaxValue;
        }
        else if (negative)
        {
            value = unchecked(0 - value);
        }

        result = value;
        return true;

        static int Digit(byte b) => b switch
        {
            >= (byte)'0' and <= (byte)'9' => b - '0',
            >= (byte)'a' and <= (byte)'z' => b - 'a' + 10,
            >= (byte)'A' and <= (byte)'Z' => b - 'A' + 10,
            _ => 99,
        };
    }

    private static bool IsSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\v' or (byte)'\f' or (byte)'\r';

    private static int Unpack(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var i = (long)OptionalInt(ref c, 1, 1);
        var j = c[2].IsNil ? t.Length : (long)(int)c.CheckInteger(2);
        if (i > j)
        {
            return 0;
        }

        var n = j - i + 1;
        if (n >= int.MaxValue || n + c.Engine.Options.MaxStackSlots / 2 > c.Engine.Options.MaxStackSlots)
        {
            c.Error("too many results to unpack");
        }

        var slots = c.ReturnSlots((int)n);
        for (var k = 0; k < n; k++)
        {
            slots[k] = t.RawGet((int)(i + k));
        }

        return (int)n;
    }

    private static int Next(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var key = c[1];
        if (!t.Next(ref key, out var value))
        {
            return c.Return(LuaValue.Nil);
        }

        return c.Return(key, value);
    }

    private static int IpairsStep(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var i = (int)c.CheckInteger(1) + 1;
        var value = t.RawGet(i);
        return value.IsNil ? 0 : c.Return(i, value);
    }

    // print(...): each argument through the global tostring, as PUC-Rio's print does, then one line to the output.
    // The texts are kept on the stack: first the tostring function, then one text per argument done.
    private static int Print(ref LuaCallContext c)
    {
        c.Push(c.Engine.Globals[c.Engine.CreateString("tostring")]);
        return PrintNext(ref c);
    }

    private static int PrintNext(ref LuaCallContext c)
    {
        var done = c.PushedCount - 1;
        if (done < c.ArgumentCount)
        {
            var tostring = c.Pushed(done + 1)[0];
            return c.CallThen(tostring, [c[done]], static (ref LuaCallContext c, bool ok, int count) =>
            {
                One(ref c, count);
                if (!c.Pushed(1)[0].IsString && !c.Pushed(1)[0].IsNumber)
                {
                    c.Error("'tostring' must return a string to 'print'");
                }

                return PrintNext(ref c);
            });
        }

        if (c.Engine.Options.Output is { } output)
        {
            WriteLine(ref c, output, c.Pushed(done));
        }

        return 0;
    }

    private static void WriteLine(ref LuaCallContext c, ILuaOutput output, ReadOnlySpan<LuaValue> texts)
    {
        var length = Math.Max(texts.Length, 1); // a tab between texts, and the newline
        foreach (var text in texts)
        {
            length += c.Engine.ToText(text).Length;
        }

        var buffer = length <= 512 ? stackalloc byte[length] : new byte[length];
        var at = 0;
        for (var i = 0; i < texts.Length; i++)
        {
            if (i > 0)
            {
                buffer[at++] = (byte)'\t';
            }

            var bytes = c.Engine.ToText(texts[i]).AsSpan();
            bytes.CopyTo(buffer[at..]);
            at += bytes.Length;
        }

        buffer[at] = (byte)'\n';
        output.Write(buffer);
    }

    // load(func [, chunkname]): calls func for pieces until it returns nil or "", each protected, as lua_load does;
    // a failing reader or bad source gives nil and the message. The pieces wait on the stack.
    private static int Load(ref LuaCallContext c)
    {
        c.CheckFunction(0);
        OptionalString(ref c, 1, "=(load)");
        return LoadNext(ref c);
    }

    private static int LoadNext(ref LuaCallContext c) =>
        c.CallProtectedThen(c[0], [], static (ref LuaCallContext c, bool ok, int count) =>
        {
            if (!ok)
            {
                var error = c.Pushed(1)[0];
                return c.Return(LuaValue.Nil, error);
            }

            One(ref c, count);
            var piece = c.Pushed(1)[0];
            if (piece.IsNil || (piece.TryGetString(out var s) && s.Length == 0))
            {
                c.Pop(1);
                return Compile(ref c, c.Pushed(c.PushedCount), OptionalString(ref c, 1, "=(load)"));
            }

            if (piece.IsNumber)
            {
                // lua_load's reader takes what lua_tostring does, so a number is its text.
                c.Pop(1);
                c.Push(c.Engine.ToText(piece));
            }
            else if (!piece.IsString)
            {
                c.Pop(1);
                return c.Return(LuaValue.Nil, c.Engine.CreateString("reader function must return a string"));
            }

            return LoadNext(ref c);
        });

    private static int Compile(ref LuaCallContext c, ReadOnlySpan<LuaValue> pieces, string chunkName)
    {
        var length = 0L;
        foreach (var piece in pieces)
        {
            length += piece.AsString().Length;
        }

        var source = new byte[length];
        var at = 0;
        foreach (var piece in pieces)
        {
            piece.AsString().AsSpan().CopyTo(source.AsSpan(at));
            at += piece.AsString().Length;
        }

        return Loaded(ref c, c.Engine.Load(source, chunkName));
    }

    private static int LoadString(ref LuaCallContext c)
    {
        var source = c.CheckString(0);
        var chunkName = OptionalString(ref c, 1, source.ToString());
        return Loaded(ref c, c.Engine.Load(source.ToArray(), chunkName));
    }

    private static int Loaded(ref LuaCallContext c, LuaLoadResult result) => result switch
    {
        LuaLoadResult.Loaded loaded => c.Return(loaded.Function),
        LuaLoadResult.Rejected rejected => c.Return(LuaValue.Nil, c.Engine.CreateString(rejected.Message)),
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    // getfenv([f]): a function's environment, or the one of the function at level f (default 1). Level 0 and .NET
    // functions give the global table (add-base-library D3).
    private static int GetFenv(ref LuaCallContext c)
    {
        var function = FunctionArgument(ref c, "getfenv", 1);
        var env = function is null ? null : c.Engine.GetEnvironment(function);
        return c.Return(env ?? c.Engine.Globals);
    }

    private static int SetFenv(ref LuaCallContext c)
    {
        var env = c.CheckTable(1);
        var function = FunctionArgument(ref c, "setfenv", 0);
        if (function is null || !c.Engine.TrySetEnvironment(function, env))
        {
            c.Error("'setfenv' cannot change environment of given object");
        }

        return c.Return(function!);
    }

    // The function argument 1 names for getfenv and setfenv: a function, or a level of the caller's calls. Null for
    // level 0 and for a pcall level, which have no function of their own.
    private static LuaFunction? FunctionArgument(ref LuaCallContext c, string name, int defaultLevel)
    {
        if (c[0].TryGetFunction(out var function))
        {
            return function;
        }

        var level = c[0].IsNil && defaultLevel > 0 ? defaultLevel : (int)c.CheckInteger(0);
        if (level < 0)
        {
            c.ArgumentError(0, "level must be non-negative");
        }

        if (level == 0)
        {
            return null;
        }

        var at = c.GetLevel(level);
        if (!at.Exists)
        {
            c.ArgumentError(0, "invalid level");
        }

        if (at.IsTailCall)
        {
            c.Error($"no function environment for tail call at level {level}");
        }

        return at.Function;
    }

    private static readonly string[] GcOptions = ["stop", "restart", "collect", "count", "step", "setpause", "setstepmul"];

    private static int CollectGarbage(ref LuaCallContext c)
    {
        var option = OptionalString(ref c, 0, "collect");
        if (Array.IndexOf(GcOptions, option) < 0)
        {
            c.ArgumentError(0, $"invalid option '{option}'");
        }

        switch (option)
        {
            case "collect":
                c.Engine.Collect();
                return c.Return(0);
            case "step":
                c.Engine.Collect();
                return c.Return(true);
            case "count":
                return c.Return(GC.GetTotalMemory(forceFullCollection: false) / 1024.0);
            default:
                // Tuning options are accepted and have no effect: .NET's collector has no such settings.
                OptionalInt(ref c, 1, 0);
                return c.Return(0);
        }
    }

    // luaL_optint: an integer, or the default if the argument is nil or absent.
    private static int OptionalInt(ref LuaCallContext c, int index, int @default) =>
        c[index].IsNil ? @default : (int)c.CheckInteger(index);

    // luaL_optstring: a string (numbers converted), or the default if the argument is nil or absent.
    private static string OptionalString(ref LuaCallContext c, int index, string @default) =>
        c[index].IsNil ? @default : c.CheckString(index).ToString();
}
