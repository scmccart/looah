namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// Forces a metamethod at each instruction that allows one, written in Lua (a metamethod frame, design D2) and in .NET
/// (a nested call), and checks the instruction completes with the metamethod's result.
/// </summary>
/// <remarks>
/// Every metamethod returns the string "ok" (or, for <c>__newindex</c>, records "ok" in the global <c>seen</c>).
/// <c>o</c> and <c>p</c> are tables, and <c>u</c> a userdata, sharing the metatable.
/// </remarks>
public sealed class MetamethodInstructionTests
{
    public static TheoryData<string, string, string, string> Cases() => new()
    {
        // instruction, event, script, expected first result
        { "GETTABLE", "__index", "local k = 'x' return o[k]", "ok" },
        { "GETTABLE constant key", "__index", "return o.x", "ok" },
        { "SELF", "__index", "return select(2, pcall(function() return o:x() end))", "test:1: attempt to call method 'x' (a string value)" },
        { "GETGLOBAL", "__index", "return missing_global", "ok" },
        { "SETTABLE", "__newindex", "o.x = 1 return seen", "ok" },
        { "SETGLOBAL", "__newindex", "new_global = 1 return seen", "ok" },
        { "ADD", "__add", "return o + 1", "ok" },
        { "SUB", "__sub", "return 1 - o", "ok" },
        { "MUL", "__mul", "return o * o", "ok" },
        { "DIV", "__div", "return o / 2", "ok" },
        { "MOD", "__mod", "return o % 2", "ok" },
        { "POW", "__pow", "return o ^ 2", "ok" },
        { "UNM", "__unm", "return -o", "ok" },
        { "LEN", "__len", "return #u", "ok" },
        { "CONCAT", "__concat", "return 'a' .. o .. 'b'", "aok" },
        { "EQ", "__eq", "return o == p", "true" },
        { "EQ negated", "__eq", "return o ~= p", "false" },
        { "LT", "__lt", "return o < p", "true" },
        { "LE", "__le", "return o <= p", "true" },
        { "LE through LT", "__lt", "return o <= p", "false" },
        { "CALL", "__call", "return o()", "ok" },
        { "TAILCALL", "__call", "local function f() return o() end return f()", "ok" },
        { "TFORLOOP", "__call", "local r for v in o do r = v break end return r", "ok" },
        { "metamethod inside a metamethod", "__index", "return o.x .. o.y", "okok" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_Lua_metamethod_completes_the_instruction(string instruction, string @event, string script, string expected)
    {
        var engine = TestLua.Engine();
        var metamethod = engine.RunAll(@event == "__newindex"
            ? "return function() rawset(seen_target, 'seen', 'ok') end"
            : "return function() return 'ok' end")[0];
        Assert.Equal(expected, Run(engine, @event, script, metamethod), StringComparer.Ordinal);
        _ = instruction;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_NET_metamethod_completes_the_instruction(string instruction, string @event, string script, string expected)
    {
        var engine = TestLua.Engine();
        var mark = engine.CreateString("ok");
        var seen = engine.CreateString("seen");
        var metamethod = @event == "__newindex"
            ? engine.CreateFunction("mm", (ref LuaCallContext c) =>
            {
                c.Engine.Globals.RawSet(seen, mark);
                return 0;
            })
            : engine.CreateFunction("mm", (ref LuaCallContext c) => c.Return(mark));
        Assert.Equal(expected, Run(engine, @event, script, metamethod), StringComparer.Ordinal);
        _ = instruction;
    }

    private static string Run(LuaEngine engine, string @event, string script, LuaValue metamethod)
    {
        var g = engine.Globals;
        var mt = engine.CreateTable();
        mt[engine.CreateString(@event)] = metamethod;
        var o = engine.CreateTable();
        var p = engine.CreateTable();
        o.Metatable = mt;
        p.Metatable = mt;
        g[engine.CreateString("o")] = o;
        g[engine.CreateString("p")] = p;
        g[engine.CreateString("u")] = new LuaUserdata(new object()) { Metatable = mt };
        g[engine.CreateString("seen_target")] = g;

        // For GETGLOBAL and SETGLOBAL the environment itself gets the metatable.
        g.Metatable = script.Contains("_global", StringComparison.Ordinal) ? mt : null;
        var r = engine.RunAll(script);
        g.Metatable = null;
        return r.Length == 0 ? "" : TestLua.Show(r[0]);
    }
}
