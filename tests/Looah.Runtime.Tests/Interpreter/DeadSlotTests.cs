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
        engine.Run($$"""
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

    [Fact]
    public void Without_clearing_the_slots_would_keep_them_alive()
    {
        // The control: the same values left in live registers stay.
        var engine = TestLua.Engine();
        engine.Run("""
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
