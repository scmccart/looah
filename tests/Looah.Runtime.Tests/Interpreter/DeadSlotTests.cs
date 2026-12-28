using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// Dead-slot clearing (design D4, engine R10): a value left only in the registers of a returned frame, or in the slots
/// an error abandoned, doesn't stay alive. Checked through a weak table.
/// </summary>
public sealed class DeadSlotTests
{
    [Theory]
    [InlineData("return")]
    [InlineData("error")]
    [InlineData("tail call")]
    [InlineData("host call")]
    public void Objects_only_in_dead_slots_are_collected(string exit)
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("collect")] = engine.CreateFunction("collect", static (ref LuaCallContext c) =>
        {
            Collect();
            return 0;
        });
        engine.Globals[engine.CreateString("hostcall")] = engine.CreateFunction("hostcall", static (ref LuaCallContext c) =>
        {
            Span<LuaValue> results = new LuaValue[1];
            c.Call(c[0], [], results);
            return 0;
        });
        var body = exit switch
        {
            "return" => "make()",
            "error" => "pcall(function() make() error('x') end)",
            "tail call" => "local function t() return make() end t()",
            "host call" => "hostcall(make)",
            _ => throw new ArgumentOutOfRangeException(nameof(exit)),
        };
        engine.RunAll($$"""
            cache = setmetatable({}, {__mode = "v"})
            function make()
              local a, b, c = {}, {}, {}
              cache[1], cache[2], cache[3] = a, b, c
              local d = {a, b, c}
              return 1
            end
            function body() {{body}} end
            """);

        // The collection runs after the interpreter loop that ran body has returned: values it copied into its own
        // .NET locals are then gone, so only the Lua stack could keep the tables alive (D-024).
        engine.Call(engine.Globals[engine.CreateString("body")]);
        Collect();
        Assert.Equal("true", engine.Eval("return cache[1] == nil and cache[2] == nil and cache[3] == nil"));
    }

    [Theory]
    [InlineData("f(many())")]
    [InlineData("local t = {many()}")]
    [InlineData("local function tc() return f(many()) end tc()")]
    [InlineData("local function g(...) return f(...) end g(many())")]
    public void Open_results_above_a_frames_top_are_collected(string use)
    {
        // Open results can land above the caller's registers; a callee with fewer registers than arguments (f has
        // none) and SETLIST must clear them, since no return would (review B2).
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("collect")] = engine.CreateFunction("collect", static (ref LuaCallContext c) =>
        {
            Collect();
            return 0;
        });
        engine.RunAll($$"""
            cache = setmetatable({}, {__mode = "v"})
            local function f() end
            local function mk() local t = {} cache[1] = t return t end
            local function many() return 1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20, mk() end
            function body() {{use}} end
            """);
        engine.Call(engine.Globals[engine.CreateString("body")]);
        Collect();
        Assert.Equal("true", engine.Eval("return cache[1] == nil"));
    }

    [Fact]
    public void Without_clearing_the_slots_would_keep_them_alive()
    {
        // The control: the same values left in live registers stay.
        var engine = TestLua.Engine();
        engine.RunAll("""
            cache = setmetatable({}, {__mode = "v"})
            function hold() local a = {} cache[1] = a hold_ref = function() return a end end
            """);
        engine.Call(engine.Globals[engine.CreateString("hold")]);
        Collect();
        Assert.Equal("false", engine.Eval("return cache[1] == nil"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
