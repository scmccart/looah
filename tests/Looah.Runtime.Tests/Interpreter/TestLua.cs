using Looah.Interop;

namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// Helpers for interpreter tests: running a chunk, and the few base functions the tests use, written here because the
/// base library is a later change. They behave as PUC-Rio 5.1's for the cases the tests exercise.
/// </summary>
/// <remarks>The NativeAOT harness compiles this file too, so it must not use xunit; assertions go in TestLua.Assertions.cs.</remarks>
internal static partial class TestLua
{
    /// <summary>An engine with the test base functions.</summary>
    public static LuaEngine Engine(LuaEngineOptions? options = null) => Engine(new System.Text.StringBuilder(), options);

    /// <summary>An engine with the test base functions, whose <c>print</c> writes to <paramref name="output"/>.</summary>
    public static LuaEngine Engine(System.Text.StringBuilder output, LuaEngineOptions? options = null)
    {
        var engine = new LuaEngine(Looah.Tests.TestTier.With(options));
        Install(engine);
        engine.Globals[engine.CreateString("print")] = engine.CreateFunction("print", (ref LuaCallContext c) =>
        {
            for (var i = 0; i < c.ArgumentCount; i++)
            {
                if (i > 0)
                {
                    output.Append('\t');
                }

                output.Append(Show(c[i]));
            }

            output.Append('\n');
            return 0;
        });
        return engine;
    }

    /// <summary>Runs a fixture script and returns what it printed.</summary>
    public static string RunScript(string path, LuaEngineOptions? options = null)
    {
        var output = new System.Text.StringBuilder();
        var engine = Engine(output, options);
        var source = File.ReadAllBytes(path);
        var loaded = engine.Load(source, "@" + Path.GetFileName(path));
        if (loaded is LuaLoadResult.Rejected r)
        {
            throw new InvalidOperationException("compile error: " + r.Message);
        }

        try
        {
            engine.Call(((LuaLoadResult.Loaded)loaded).Function);
        }
        catch (LuaException e)
        {
            output.Append("lua5.1: ").Append(e.Message).Append('\n');
        }

        return output.ToString();
    }

    /// <summary>The global <paramref name="name"/>.</summary>
    public static LuaValue Global(this LuaEngine engine, string name) => engine.Globals[engine.CreateString(name)];

    /// <summary>Makes <paramref name="body"/> the global function <paramref name="name"/>.</summary>
    public static void Define(this LuaEngine engine, string name, LuaHostFunction body) =>
        engine.Globals[engine.CreateString(name)] = engine.CreateFunction(name, body);

    /// <summary>Loads a chunk, failing the test if it doesn't compile.</summary>
    public static LuaFunction Compile(this LuaEngine engine, string source, string chunkName = "=test")
    {
        var loaded = engine.Load(source, chunkName);
        return loaded switch
        {
            LuaLoadResult.Loaded l => l.Function,
            LuaLoadResult.Rejected r => throw new InvalidOperationException("compile error: " + r.Message),
            _ => throw new InvalidOperationException(),
        };
    }

    /// <summary>Runs a chunk and returns all its results.</summary>
    public static LuaValue[] RunAll(this LuaEngine engine, string source, string chunkName = "=test")
    {
        var function = engine.Compile(source, chunkName);
        var buffer = new LuaValue[64];
        var count = engine.Call(function, [], buffer);
        return buffer[..Math.Min(count, buffer.Length)];
    }

    /// <summary>Runs a chunk and returns its first result as text, as <c>tostring</c> would show it.</summary>
    public static string Eval(this LuaEngine engine, string source, string chunkName = "=test")
    {
        var results = engine.RunAll(source, chunkName);
        return results.Length == 0 ? "" : string.Join("\t", results.Select(Show));
    }

    /// <summary>A value as Lua's <c>tostring</c> shows it, with addresses replaced by the type name.</summary>
    public static string Show(LuaValue v) => v.Type switch
    {
        LuaType.Nil => "nil",
        LuaType.Boolean => v.AsBoolean() ? "true" : "false",
        LuaType.Number => NumberFormatter.ToString(v.AsNumber()),
        LuaType.String => v.AsString().ToString(),
        _ => v.TypeName,
    };

    private static void Install(LuaEngine engine)
    {
        var g = engine.Globals;
        void Set(string name, LuaHostFunction body) => g[engine.CreateString(name)] = engine.CreateFunction(name, body);

        g[engine.CreateString("pcall")] = ((ILuaLibrarySupport)engine).CreateProtectedCall(withHandler: false);
        g[engine.CreateString("xpcall")] = ((ILuaLibrarySupport)engine).CreateProtectedCall(withHandler: true);
        Set("error", Error);
        Set("traceback", (ref LuaCallContext c) =>
        {
            // debug.traceback(msg): level 1, the function that called it (or raised the error it handles).
            var text = LuaErrors.Traceback(c.Thread, level: 1);
            return c.Return(c.Engine.CreateString(c.ArgumentCount > 0 && !c[0].IsNil ? Show(c[0]) + "\n" + text : text));
        });
        Set("next", (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            var key = c[1];
            return t.Next(ref key, out var value) ? c.Return(key, value) : c.Return(LuaValue.Nil);
        });
        var next = g[engine.CreateString("next")];
        Set("pairs", (ref LuaCallContext c) =>
        {
            var slots = c.ReturnSlots(3);
            slots[0] = next;
            slots[1] = c.CheckTable(0);
            slots[2] = default;
            return 3;
        });
        var inext = engine.CreateFunction("inext", (ref LuaCallContext c) =>
        {
            var i = c.CheckInteger(1) + 1;
            var v = c.CheckTable(0)[(int)i];
            return v.IsNil ? 0 : c.Return(i, v);
        });
        Set("ipairs", (ref LuaCallContext c) =>
        {
            var slots = c.ReturnSlots(3);
            slots[0] = inext;
            slots[1] = c.CheckTable(0);
            slots[2] = 0;
            return 3;
        });
        Set("loadstring", (ref LuaCallContext c) =>
        {
            var source = c.CheckString(0);
            var name = c.ArgumentCount > 1 ? c.CheckString(1).ToString() : source.ToString();
            return c.Engine.Load(source.AsSpan().ToArray(), name) switch
            {
                LuaLoadResult.Loaded l => c.Return(l.Function),
                LuaLoadResult.Rejected r => c.Return(LuaValue.Nil, c.Engine.CreateString(r.Message)),
                _ => throw new InvalidOperationException(),
            };
        });
        Set("type", (ref LuaCallContext c) => c.Return(c.Engine.CreateString(c.CheckAny(0).TypeName)));
        Set("select", Select);
        Set("setmetatable", (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            var mt = c[1];
            if (!mt.IsNil && !mt.IsTable)
            {
                c.ThrowArgumentError(1, "nil or table expected");
            }

            t.Metatable = mt.IsNil ? null : mt.AsTable();
            return c.Return(t);
        });
        Set("getmetatable", (ref LuaCallContext c) =>
        {
            var v = c.CheckAny(0);
            var mt = LuaOps.GetMetatable(c.Engine, v);
            return c.Return(mt);
        });
        Set("rawget", (ref LuaCallContext c) => c.Return(c.CheckTable(0).RawGet(c.CheckAny(1))));
        Set("rawset", (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            t.RawSet(c.CheckAny(1), c.CheckAny(2));
            return c.Return(t);
        });
        Set("rawequal", (ref LuaCallContext c) => c.Return(LuaValue.RawEquals(c.CheckAny(0), c.CheckAny(1))));
        Set("tostring", (ref LuaCallContext c) => c.Return(c.Engine.CreateString(Show(c.CheckAny(0)))));
        Set("assert", (ref LuaCallContext c) =>
        {
            if (!c.CheckAny(0).IsTruthy)
            {
                c.ThrowError(c.ArgumentCount > 1 ? Show(c[1]) : "assertion failed!");
            }

            return c.Return(c.Arguments);
        });
        Set("unpack", (ref LuaCallContext c) =>
        {
            var t = c.CheckTable(0);
            var n = t.Length;
            var slots = c.ReturnSlots(n);
            for (var i = 0; i < n; i++)
            {
                slots[i] = t[i + 1];
            }

            return n;
        });
    }

    private static int Error(ref LuaCallContext c)
    {
        var value = c[0];
        var level = (int)c.OptionalNumber(1, 1);
        if ((value.IsString || value.IsNumber) && level > 0)
        {
            value = LuaErrors.AtLevel(c.Thread, level, c.Engine.CreateString(Show(value)));
        }

        throw new LuaException(value);
    }

    private static int Select(ref LuaCallContext c)
    {
        var n = c.ArgumentCount;
        var first = c.CheckAny(0);
        if (first.IsString && first.AsString().ToString() == "#")
        {
            return c.Return(n - 1);
        }

        var i = (int)c.CheckInteger(0);
        if (i < 0)
        {
            i = n + i;
        }
        else if (i == 0)
        {
            c.ThrowArgumentError(0, "index out of range");
        }

        if (i < 0)
        {
            c.ThrowArgumentError(0, "index out of range");
        }

        return c.Return(c.Arguments[Math.Min(i, n)..]);
    }
}
