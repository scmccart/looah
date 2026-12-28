namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// Errors crossing .NET functions, handlers and limits: the cases the add-interpreter review found (review4.md), each
/// checked against PUC-Rio's behaviour where it has one.
/// </summary>
public sealed class UnwindingTests
{
    private static LuaEngine WithHostCall()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("hostcall")] = engine.CreateFunction("hostcall", static (ref LuaCallContext c) =>
        {
            Span<LuaValue> results = new LuaValue[1];
            var n = c.Call(c[0], c.Arguments[1..], results);
            return n == 0 ? 0 : c.Return(results[0]);
        });
        return engine;
    }

    [Fact]
    public void A_failing_host_iterator_under_pcall_still_steps_the_loop()
    {
        // As the Lua iterator in calls.lua, which PUC-Rio prints as "init,false,false,".
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("fail")] = engine.CreateFunction("fail", static (ref LuaCallContext c) =>
        {
            c.Engine.Globals[c.Engine.CreateString("seen")] = c.Engine.CreateString(
                TestLua.Show(c.Engine.Globals[c.Engine.CreateString("seen")]) + TestLua.Show(c[0]) + ",");
            throw new LuaException(c.Engine.CreateString("e"));
        });
        Assert.Equal(
            "init,false,false,",
            engine.Eval("seen = '' local k = 0 for st, msg in pcall, fail, 'init' do k = k + 1 if k == 3 then break end end return seen"));
    }

    [Fact]
    public void A_fault_of_looahs_own_is_not_caught_through_a_host_function()
    {
        var engine = WithHostCall();
        engine.Globals[engine.CreateString("liar")] = engine.CreateFunction("liar", static (ref LuaCallContext c) => 1000);
        Assert.Throws<InvalidOperationException>(() => engine.RunAll("return pcall(hostcall, liar)"));
        Assert.Equal("ok", engine.Eval("return 'ok'"));

        // A host's own exception still becomes a Lua error there.
        engine.Globals[engine.CreateString("boom")] = engine.CreateFunction("boom", static (ref LuaCallContext c) => throw new FormatException("boom"));
        Assert.Equal("false\tuserdata", engine.Eval("return pcall(hostcall, boom)"));
    }

    [Fact]
    public void A_traceback_after_millions_of_tail_calls_costs_only_its_printed_lines()
    {
        var engine = TestLua.Engine();
        var f = engine.RunAll("local function f(n) if n == 0 then error('x') end return f(n - 1) end return f")[0];
        var before = GC.GetAllocatedBytesForCurrentThread();
        var e = Assert.Throws<LuaException>(() => engine.Call(f, 5_000_000));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024);
        // f was called from .NET, so below its frame and tail calls there is only the host's level.
        Assert.Equal(
            "stack traceback:\n\t[C]: in function 'error'\n\ttest:1: in function <test:1>\n" + string.Concat(Enumerable.Repeat("\t(tail call): ?\n", 9))
                + "\t...\n" + string.Concat(Enumerable.Repeat("\t(tail call): ?\n", 9)) + "\t[C]: ?",
            e.LuaTraceback);
    }

    [Fact]
    public void A_deep_stack_overflow_traceback_is_cheap()
    {
        var engine = TestLua.Engine();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var e = Assert.Throws<LuaException>(() => engine.RunAll("local function f() return 1 + f() end f()"));
        // The 200,000 frames themselves are on the engine's stack; the traceback adds only its 21 lines.
        Assert.Equal(23, e.LuaTraceback!.Split('\n').Length);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 32 * 1024 * 1024);
    }

    [Fact]
    public void An_xpcall_handler_sees_the_frames_of_a_callback_from_NET()
    {
        var engine = WithHostCall();
        var r = engine.Eval("""
            return select(2, xpcall(function()
              hostcall(function() local x = nil return x.y end)
            end, traceback))
            """);
        var lines = r.Split('\n');
        Assert.Equal("test:2: attempt to index local 'x' (a nil value)", lines[0]);
        Assert.Equal("\ttest:2: in function <test:2>", lines[2]);
        Assert.Equal("\t[C]: in function 'hostcall'", lines[3]);
    }

    [Fact]
    public void An_error_caught_in_Lua_builds_no_traceback_even_through_a_host_function()
    {
        var engine = WithHostCall();
        var direct = engine.RunAll("return function() for i = 1, 1000 do pcall(error, 'x') end end")[0];
        var through = engine.RunAll("return function() for i = 1, 1000 do pcall(hostcall, error, 'x') end end")[0];
        engine.Call(direct);
        engine.Call(through);

        var before = GC.GetAllocatedBytesForCurrentThread();
        engine.Call(direct);
        var directBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        engine.Call(through);
        var throughBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // The extra cost is the nested call's exception handling, not a traceback of every frame per error.
        Assert.True(throughBytes < directBytes * 2 + 200_000, $"{throughBytes} bytes through a host function, {directBytes} directly");
    }

    [Fact]
    public void The_frame_limit_holds_after_a_handler_used_the_reserve()
    {
        var engine = TestLua.Engine(new LuaEngineOptions { MaxCallDepth = 100 });
        Assert.Equal(
            "false\terror in error handling",
            engine.Eval("local function h(m) return 1 + h(m) end return xpcall(nil, h)"));
        Assert.Equal(
            "false\ttest:1: stack overflow",
            engine.Eval("local function f(n) if n == 0 then return 0 end return 1 + f(n - 1) end return pcall(f, 150)"));
    }

    [Fact]
    public void The_stack_shrinks_after_a_deep_call_returns()
    {
        var engine = TestLua.Engine();
        Assert.Equal("100000", engine.Eval("local function f(n) if n == 0 then return 0 end return 1 + f(n - 1) end return f(100000)"));
        Assert.True(engine.MainThread.Stack.Length <= 64 * 1024, $"{engine.MainThread.Stack.Length} slots kept");
        Assert.True(engine.MainThread.Frames.Length <= 1024);
        Assert.Equal("ok", engine.Eval("return 'ok'"));
    }
}
