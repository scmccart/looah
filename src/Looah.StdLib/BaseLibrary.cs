using System.Buffers;
using Looah.Interop;

namespace Looah;

/// <summary>
/// Lua 5.1's basic functions (§5.1), with PUC-Rio 5.1.5's results and messages, written on the runtime's public API
/// alone (host-ports R9). Functions that call Lua use <see cref="LuaCallContext.CallThen"/>, so none nests a loop but
/// <c>load</c>, whose reader function runs while the compiler waits for it.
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
        var tostringKey = engine.CreateString("__tostring");
        Set("tostring", (ref LuaCallContext c) => ToString(ref c, tostringKey));
        Set("tonumber", ToNumber);
        Set("unpack", Unpack);
        Set("print", Print);
        Set("load", Load);
        Set("loadstring", Load); // LuaJIT's loadstring is load's body, but a function of its own (loadstring ~= load)
        Set("collectgarbage", CollectGarbage);
        Set("gcinfo", static (ref LuaCallContext c) => c.Return(Math.Floor(HeapCount())));
        Set("newproxy", new Proxies().New);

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

        g[engine.CreateString("pcall")] = ((ILuaLibrarySupport)engine).CreateProtectedCall(withHandler: false);
        g[engine.CreateString("xpcall")] = ((ILuaLibrarySupport)engine).CreateProtectedCall(withHandler: true);
    }

    private static int Assert(ref LuaCallContext c)
    {
        if (c.CheckAny(0).IsTruthy)
        {
            return c.ArgumentCount; // all its arguments, which are the last values on the stack
        }

        // LuaJIT 2.1 (add-luajit-extensions D4): with no message, "assertion failed!"; a string or number is raised as
        // its text with the caller's position, as 5.1's is; any other message, nil included, as it is.
        if (c.ArgumentCount < 2)
        {
            return c.Raise(c.Engine.CreateString("assertion failed!"), level: 1);
        }

        return c[1].IsString || c[1].IsNumber ? c.Raise(c.CheckString(1), level: 1) : c.Raise(c[1]);
    }

    // error(message [, level]): a string or number gets the position its level names; any other value is raised as it is.
    private static int Error(ref LuaCallContext c)
    {
        var level = c.OptionalInt(1, 1);
        var value = c[0];
        return (value.IsString || value.IsNumber) && level > 0
            ? c.Raise(c.Engine.ToText(value), level)
            : c.Raise(value);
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
        var mt = Metatables.CheckArgument(ref c, 1);
        Metatables.ThrowIfProtected(ref c, t.Metatable);
        t.Metatable = mt;
        return c.Return(t);
    }

    private static int Select(ref LuaCallContext c)
    {
        var n = c.ArgumentCount;
        if (c[0].TryGetString(out var s) && s.Length > 0 && s[0] == (byte)'#')
        {
            return c.Return(n - 1);
        }

        var i = (long)c.CheckInt(0);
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
            c.ThrowArgumentError(0, "index out of range");
        }

        return (int)(n - i); // the arguments after the index, already the last values on the stack
    }

    private static int ToString(ref LuaCallContext c, LuaString tostringKey)
    {
        var value = c.CheckAny(0);
        var tm = Metatables.Field(c.Engine, value, tostringKey);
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
        var @base = c.OptionalInt(1, 10);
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
            c.ThrowArgumentError(1, "base out of range");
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
        var i = (long)c.OptionalInt(1, 1);
        var j = c[2].IsNil ? t.Length : (long)c.CheckInt(2);
        if (i > j)
        {
            return 0;
        }

        var n = j - i + 1;
        if (n >= int.MaxValue || n + c.Engine.Options.MaxStackSlots / 2 > c.Engine.Options.MaxStackSlots)
        {
            c.ThrowError("too many results to unpack");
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
        var i = c.CheckInt(1) + 1; // lbaselib checks the index first
        var t = c.CheckTable(0);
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
                var text = c.Pushed(1)[0];
                if (text.IsNumber)
                {
                    c.Pop(1);
                    c.Push(c.Engine.ToText(text));
                }
                else if (!text.IsString)
                {
                    c.ThrowError("'tostring' must return a string to 'print'");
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

    // One line, capped at MaxStringLength like a string a script builds: the texts are strings by now, but there may be
    // many long ones.
    private static void WriteLine(ref LuaCallContext c, ILuaOutput output, ReadOnlySpan<LuaValue> texts)
    {
        var total = (long)Math.Max(texts.Length, 1); // a tab between texts, and the newline
        foreach (var text in texts)
        {
            total += text.AsString().Length;
        }

        if (total > c.Engine.Options.MaxStringLength)
        {
            c.ThrowError(ChunkFiles.TooBig);
        }

        var length = (int)total;
        byte[]? rented = null;
        if (length > 512)
        {
            c.Engine.ChargeMemory(length);
        }

        var buffer = length <= 512 ? stackalloc byte[512] : (rented = ArrayPool<byte>.Shared.Rent(length));
        try
        {
            var at = 0;
            for (var i = 0; i < texts.Length; i++)
            {
                if (i > 0)
                {
                    buffer[at++] = (byte)'\t';
                }

                var bytes = texts[i].AsString().AsSpan();
                bytes.CopyTo(buffer[at..]);
                at += bytes.Length;
            }

            buffer[at] = (byte)'\n';
            output.Write(buffer[..length]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    // load(chunk [, chunkname [, mode [, env]]]), as LuaJIT 2.1's (add-luajit-extensions D4), which loadstring also is:
    // a string (or number) is the source itself, named after itself; otherwise chunk is a reader function, called for
    // pieces while the chunk compiles, until it returns nil or "", or the chunk has a syntax error, as lua_load does. A
    // failing reader or bad source gives nil and the message. The calls nest, as string.gsub's do, since the compiler
    // waits for them: a yield inside the reader fails, as in 5.1. LuaJIT checks the name, then the mode, then the chunk.
    private static int Load(ref LuaCallContext c)
    {
        var name = c[1].IsNil ? null : Charged.ToText(c.Engine, c.CheckString(1));
        var mode = ChunkFiles.OptionalMode(ref c, 2);
        if (c[0].IsString || c[0].IsNumber)
        {
            var source = c.CheckString(0);
            name ??= Charged.ToText(c.Engine, source);
            return ChunkFiles.LoadAndReturn(
                ref c, Charged.ToArray(c.Engine, source.AsSpan()), name, mode, ChunkFiles.OptionalEnvironment(ref c, 3));
        }

        var reader = new ChunkReader(c.Engine, c.CheckFunction(0));
        LuaException error;
        try
        {
            return ChunkFiles.LoadPiecesAndReturn(ref c, reader, name ?? "=(load)", mode, ChunkFiles.OptionalEnvironment(ref c, 3));
        }
        catch (LuaException e)
        {
            error = e;
        }

        if (reader.TooBig)
        {
            c.ThrowError(ChunkFiles.TooBig); // not a result: the script can't do anything about the host's limit
        }

        // As lua_load, which runs its protected call under the handler of the xpcall around it.
        return c.Return(LuaValue.Nil, c.CaughtValue(reader.NotAString ? WithPosition(ref c, error) : error));
    }

    // The error with the caller's position before its message, as luaL_error raises it.
    private static LuaException WithPosition(ref LuaCallContext c, LuaException error)
    {
        try
        {
            c.ThrowError(error.Message);
        }
        catch (LuaException positioned)
        {
            error = positioned;
        }

        return error;
    }

    // newproxy([boolean or proxy]): a userdata with nothing in it (undocumented in 5.1): newproxy(true)'s has a new,
    // empty metatable, and newproxy(p)'s shares p's, if newproxy(true) made that. The metatable's __gc, which can only be set
    // later, runs once the proxy is garbage. One per engine. A measurement finds it as the target of the function's delegate.
    private sealed class Proxies : ILuaMemoryHolder
    {
        // What a proxy's userdata holds, for a host that looks: nothing it can use.
        private readonly object _content = new();

        // The metatables newproxy(true) made, held weakly, so it keeps none alive (engine R4). Made on first use: few
        // scripts call newproxy, and a weak table's finalizer keeps a dropped engine for one more collection.
        private LuaTable? _made;

        public void MeasureMemory(LuaMemoryMeter meter)
        {
            if (_made is { } made)
            {
                meter.Add(made);
            }
        }

        public int New(ref LuaCallContext c)
        {
            var argument = c[0];
            LuaTable? metatable = null;
            if (argument.IsTruthy)
            {
                if (argument.IsBoolean)
                {
                    metatable = c.Engine.CreateTable();
                    _made ??= WeakKeyed(c.Engine);
                    _made[metatable] = true;
                }
                else
                {
                    metatable = c.Engine.GetMetatable(argument);
                    if (metatable is null || !IsMade(argument, metatable))
                    {
                        c.ThrowArgumentError(0, "boolean or proxy expected");
                    }
                }
            }

            var proxy = c.Engine.CreateUserdata(_content, metatable);
            if (metatable is not null)
            {
                c.Engine.KeepForFinalizer(proxy);
            }

            return c.Return(proxy);
        }

        // When a proxy's __gc runs, it may be all that leads to its metatable, which is then gone from the weak table (D-097).
        private bool IsMade(LuaValue argument, LuaTable metatable) =>
            (argument.TryGetUserdata(out var userdata) && ReferenceEquals(userdata.Value, _content))
            || (_made is { } made && !made[metatable].IsNil);

        private static LuaTable WeakKeyed(LuaEngine engine)
        {
            var mode = engine.CreateTable();
            mode[engine.CreateString("__mode")] = engine.CreateString("k");
            var table = engine.CreateTable();
            table.Metatable = mode;
            return table;
        }
    }

    // The managed heap in KB. .NET has no count per engine, so it is the whole process's (D-065).
    private static double HeapCount() => GC.GetTotalMemory(forceFullCollection: false) / 1024.0;

    private static int CollectGarbage(ref LuaCallContext c)
    {
        var option = CText.CheckOption(ref c, 0, "collect", "stop", "restart", "collect", "count", "step", "setpause", "setstepmul");
        c.OptionalInt(1, 0); // checked for every option, as lbaselib does; no option uses it

        switch (option)
        {
            case 2: // collect
                return c.CollectThen(static (ref LuaCallContext c, bool _, int _) => c.Return(0), raiseErrors: true);
            case 4: // step
                return c.CollectThen(static (ref LuaCallContext c, bool _, int _) => c.Return(true), raiseErrors: true);
            case 3: // count
                return c.Return(HeapCount());
            default:
                // Tuning options are accepted and have no effect: .NET's collector has no such settings.
                return c.Return(0);
        }
    }
}
