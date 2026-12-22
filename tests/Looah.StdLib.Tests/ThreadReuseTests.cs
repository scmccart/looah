namespace Looah.StdLib.Tests;

/// <summary>
/// Finished <c>coroutine.wrap</c> threads are reused, unless something may still hold them (design D4, the "reusing a
/// thread that is still referenced" risk).
/// </summary>
public sealed class ThreadReuseTests
{
    [Fact]
    public void A_finished_wrap_gives_its_thread_to_the_next_one()
    {
        // A new thread is an object and two arrays; reuse leaves the wrap function itself.
        var lua = new Lua();
        var wraps = lua.Engine.Call(lua.Compile("""
            local f = function(x) coroutine.yield(x) return x end
            return function() for i = 1, 100 do local w = coroutine.wrap(f) w(i) w() end end
            """));
        var creates = lua.Engine.Call(lua.Compile("""
            local f = function(x) coroutine.yield(x) return x end
            return function() for i = 1, 100 do local co = coroutine.create(f) coroutine.resume(co, i) coroutine.resume(co) end end
            """));
        lua.Engine.Call(wraps);
        lua.Engine.Call(creates);

        var reused = Measure(() => lua.Engine.Call(wraps)) / 100;
        var fresh = Measure(() => lua.Engine.Call(creates)) / 100;
        Assert.True(reused < fresh / 2, $"wrap {reused} B, create {fresh} B per coroutine");
    }

    [Fact]
    public void A_wrap_that_makes_a_traceback_still_gives_its_thread_back()
    {
        // debug.traceback reads the running thread through the context, which doesn't make it visible. Both loops make
        // the same tracebacks, so what wrap saves over create is the thread, as without them.
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Debug);
        LuaFunction Loop(string start) => (LuaFunction)lua.Engine.Call(lua.Compile($$"""
            local f = function() local t = debug.traceback() coroutine.yield(t) return t end
            return function() for i = 1, 100 do {{start}} end end
            """)).AsObject()!;
        var wraps = Loop("local w = coroutine.wrap(f) w() w()");
        var creates = Loop("local co = coroutine.create(f) coroutine.resume(co) coroutine.resume(co)");
        var plainWraps = Loop("local w = coroutine.wrap(function() coroutine.yield() end) w() w()");
        var plainCreates = Loop("local co = coroutine.create(function() coroutine.yield() end) coroutine.resume(co) coroutine.resume(co)");
        foreach (var loop in new[] { wraps, creates, plainWraps, plainCreates })
        {
            lua.Engine.Call(loop);
        }

        var saved = Measure(() => lua.Engine.Call(creates)) - Measure(() => lua.Engine.Call(wraps));
        var thread = Measure(() => lua.Engine.Call(plainCreates)) - Measure(() => lua.Engine.Call(plainWraps));
        Assert.True(saved > thread / 2, $"wrap saved {saved / 100} B per coroutine with tracebacks, {thread / 100} B without");
    }

    [Fact]
    public void A_thread_the_coroutine_handed_out_is_never_reused()
    {
        Assert.Equal("false\ndead\tdead\n", new Lua().Run("""
            local kept
            local w = coroutine.wrap(function() kept = coroutine.running() end)
            w()
            local others = {}
            for i = 1, 10 do
              local o = coroutine.wrap(function() coroutine.yield() return coroutine.running() end)
              o()
              others[i] = o()
            end
            local same = false
            for i = 1, 10 do same = same or others[i] == kept end
            print(same)
            print(coroutine.status(kept), coroutine.status(others[1]))
            """));
    }

    [Fact]
    public void A_dead_wrap_stays_dead_after_its_thread_is_reused()
    {
        Assert.Equal("1\tfalse\tcannot resume dead coroutine\t2\n", new Lua().Run("""
            local a = coroutine.wrap(function() return 1 end)
            local first = a()
            local b = coroutine.wrap(function() coroutine.yield(2) end)
            local ok, e = pcall(a)
            print(first, ok, e, b())
            """));
    }

    [Fact]
    public void A_reused_thread_shows_nothing_of_its_past()
    {
        Assert.Equal("0\tnil\tnil\n0\n", new Lua().Run("""
            local weak = setmetatable({}, { __mode = 'k' })
            local failing = coroutine.wrap(function(...)
              local held = {}
              weak[held] = true
              local a, b, c = 1, 2, 3
              error("stop")
            end)
            pcall(failing, "x", "y", "z")
            local fresh = coroutine.wrap(function(...)
              local a, b
              return select('#', ...), a, b
            end)
            print(fresh())
            collectgarbage()
            local n = 0 for _ in pairs(weak) do n = n + 1 end
            print(n)
            """));
    }

    [Fact]
    public void A_wrap_that_failed_to_resume_keeps_its_coroutine()
    {
        Assert.Equal("false\ttrue\n1\n", new Lua().Run("""
            local w
            w = coroutine.wrap(function()
              -- Resuming itself fails without killing it: it still yields afterwards.
              local ok = pcall(w)
              print(ok, true)
              coroutine.yield(1)
            end)
            print(w())
            """));
    }

    private static long Measure(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
