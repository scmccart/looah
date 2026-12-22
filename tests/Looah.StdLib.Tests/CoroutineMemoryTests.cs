using System.Diagnostics;

namespace Looah.StdLib.Tests;

/// <summary>Coroutines are cheap and can be collected (the <c>coroutines</c> spec, design D1).</summary>
[Collection(nameof(ProcessCollections))]
public sealed class CoroutineMemoryTests
{
    [Fact]
    public void A_dropped_suspended_coroutine_is_collected_with_what_only_its_stack_held()
    {
        var lua = new Lua();
        Assert.Equal("1\n0\n", lua.Run("""
            local weak = setmetatable({}, { __mode = 'k' })
            local co = coroutine.create(function()
              local held = {}
              weak[held] = true
              coroutine.yield()
              return held
            end)
            coroutine.resume(co)
            local n = 0 for _ in pairs(weak) do n = n + 1 end print(n)
            co = nil
            collectgarbage()
            n = 0 for _ in pairs(weak) do n = n + 1 end print(n)
            """));
    }

    [Fact]
    public void A_dropped_coroutine_object_is_collected()
    {
        var lua = new Lua();
        var weak = CreateAndDrop(lua);
        lua.Engine.Collect();
        Assert.False(weak.TryGetTarget(out _));
    }

    private static WeakReference<LuaThread> CreateAndDrop(Lua lua)
    {
        var thread = lua.Engine.Call(lua.Compile("local co = coroutine.create(function() coroutine.yield() end) coroutine.resume(co) return co")).AsThread();
        return new WeakReference<LuaThread>(thread);
    }

    [Fact]
    public void A_hundred_thousand_suspended_coroutines_take_under_two_kilobytes_each_and_no_threads()
    {
        const int count = 100_000;
        var lua = new Lua();
        var make = lua.Engine.Call(lua.Compile("""
            local all = {}
            return function(n)
              for i = 1, n do
                local co = coroutine.create(function(x) local y = coroutine.yield(x) return y end)
                coroutine.resume(co, i)
                all[i] = co
              end
              return all
            end
            """));
        var threadsBefore = Process.GetCurrentProcess().Threads.Count;
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var all = lua.Engine.Call(make, count);
        var after = GC.GetTotalMemory(forceFullCollection: true);
        var threadsAfter = Process.GetCurrentProcess().Threads.Count;

        var each = (after - before) / (double)count;
        Assert.True(each <= 2048, $"{each:F0} bytes per suspended coroutine");
        Assert.True(threadsAfter <= threadsBefore + 2, $"{threadsAfter - threadsBefore} more threads");
        GC.KeepAlive(all);
    }
}
