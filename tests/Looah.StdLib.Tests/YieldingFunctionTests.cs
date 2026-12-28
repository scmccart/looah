namespace Looah.StdLib.Tests;

/// <summary>.NET functions that suspend the coroutine that called them (the <c>yielding-host-functions</c> spec, design D3).</summary>
public sealed class YieldingFunctionTests
{
    // fetch(name): yields the name as a request; the resume's value is the answer, which the call returns.
    private static readonly LuaHostFunction Fetch = static (ref LuaCallContext c) =>
        c.Yield([c.CheckAny(0)], static (ref LuaCallContext c, bool succeeded, int count) =>
            c.Return(c.Engine.CreateString("answer: " + c.Engine.ToText(c.Pushed(count)[0]))));

    private static Lua WithFunction(string name, LuaHostFunction body)
    {
        var lua = new Lua();
        lua.Engine.Globals[lua.Engine.CreateString(name)] = lua.Engine.CreateFunction(name, body);
        return lua;
    }

    [Fact]
    public void The_call_returns_what_the_continuation_makes_of_the_answer()
    {
        var lua = WithFunction("fetch", Fetch);
        var thread = lua.Engine.CreateThread(lua.Compile("return 'got ' .. fetch('score')"));
        var results = new LuaValue[1];

        var r = thread.Resume([], results);
        Assert.Equal((LuaResumeKind.Yielded, "score"), (r.Kind, results[0].ToString()));

        r = thread.Resume([42], results);
        Assert.Equal((LuaResumeKind.Completed, "got answer: 42"), (r.Kind, results[0].ToString()));
    }

    [Fact]
    public void A_continuation_can_yield_again_and_keeps_the_state_pushed_before()
    {
        // count(n): pushes its state (the total so far), then yields n times, adding each resume's value.
        var lua = WithFunction("sum", static (ref LuaCallContext c) =>
        {
            c.Push(0);
            c.Push(c.CheckNumber(0));
            return c.Yield([], Next);

            static int Next(ref LuaCallContext c, bool succeeded, int count)
            {
                var added = c.Pushed(count)[0].AsNumber();
                c.Pop(count);
                var state = c.Pushed(2);
                var total = state[0].AsNumber() + added;
                var left = state[1].AsNumber() - 1;
                c.Pop(2);
                c.Push(total);
                c.Push(left);
                return left > 0 ? c.Yield([], Next) : c.Return(total);
            }
        });

        Assert.Equal("6\n", lua.Run("""
            local co = coroutine.wrap(function() return sum(3) end)
            co()
            co(1)
            co(2)
            print(co(3))
            """));
    }

    [Fact]
    public void Pcall_catches_an_exception_from_the_continuation()
    {
        var lua = WithFunction("fetch", static (ref LuaCallContext c) =>
            c.Yield([], static (ref LuaCallContext c, bool succeeded, int count) => throw new InvalidOperationException("lost")));

        Assert.Equal("false\tuserdata\tlost\n", lua.Run("""
            local co = coroutine.wrap(function()
              local ok, e = pcall(fetch)
              return ok, type(e)
            end)
            co()
            local ok, kind = co()
            print(ok, kind, "lost")
            """));
    }

    [Fact]
    public void Pcall_catches_a_lua_error_from_the_continuation()
    {
        var lua = WithFunction("fetch", static (ref LuaCallContext c) =>
            c.Yield([], static (ref LuaCallContext c, bool succeeded, int count) =>
            {
                c.ThrowError("timed out");
                return 0;
            }));

        var printed = lua.Run("""
            local co = coroutine.wrap(function()
              return pcall(fetch)
            end)
            co()
            print(co())
            """);
        Assert.StartsWith("false\t", printed, StringComparison.Ordinal);
        Assert.EndsWith("timed out\n", printed, StringComparison.Ordinal);
    }

    [Fact]
    public void A_function_that_does_not_yield_allocates_nothing_inside_a_coroutine()
    {
        var lua = WithFunction("plain", static (ref LuaCallContext c) => c.Return(c.CheckNumber(0) + 1));
        var loop = lua.Engine.Call(lua.Compile("""
            return coroutine.wrap(function()
              while true do
                for i = 1, 100000 do plain(i) end
                coroutine.yield()
              end
            end)
            """));
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Yielding_outside_a_coroutine_is_a_lua_error()
    {
        var lua = WithFunction("fetch", Fetch);
        Assert.Equal("false\tattempt to yield across a .NET call boundary\n", lua.Run("print(pcall(fetch, 'x'))"));
    }

    [Fact]
    public void Returning_without_the_marker_after_yielding_is_a_host_bug()
    {
        var lua = WithFunction("broken", static (ref LuaCallContext c) =>
        {
            c.Yield([], static (ref LuaCallContext c, bool succeeded, int count) => 0);
            return 0;
        });

        // Not a Lua error: a host bug reaches the host (types-and-errors R6), and the coroutine is dead.
        var thread = lua.Engine.CreateThread(lua.Compile("broken()"));
        Assert.Throws<InvalidOperationException>(() => thread.Resume([], []));
        Assert.Equal(LuaThreadStatus.Dead, thread.Status);
    }

    [Theory]
    [InlineData("print(pcall(coroutine.resume, coroutine.create(function() broken() end)))")]
    [InlineData("print(pcall(coroutine.wrap(function() broken() end)))")]
    [InlineData("print(coroutine.resume(coroutine.create(function() broken() end)))")]
    public void A_fault_in_a_coroutine_reaches_the_host_through_resume_and_pcall(string script)
    {
        // Returning the marker without a request is the host's bug, not a Lua error (types-and-errors R6).
        var lua = WithFunction("broken", static (ref LuaCallContext c) => LuaCallContext.Continue);

        Assert.Throws<InvalidOperationException>(() => lua.Run(script));
        Assert.Equal("ok\n", lua.Run("print('ok')"));
    }

    [Fact]
    public void Values_pushed_after_the_yield_request_are_not_yielded()
    {
        var lua = WithFunction("y", static (ref LuaCallContext c) =>
        {
            var r = c.Yield([1], static (ref LuaCallContext c, bool succeeded, int count) => count);
            c.Push(99);
            return r;
        });

        Assert.Equal("true\t1\ntrue\t2\n", lua.Run("""
            local co = coroutine.create(function() return y() end)
            print(coroutine.resume(co))
            print(coroutine.resume(co, 2))
            """));
    }
}
