namespace Looah.StdLib.Tests;

/// <summary>Tests that count the process's collections, so they don't run beside others (testing R7).</summary>
[CollectionDefinition(nameof(ProcessCollections), DisableParallelization = true)]
public sealed class ProcessCollections;

/// <summary>collectgarbage and <see cref="LuaEngineOptions.AllowCollect"/> (add-base-library D5).</summary>
[Collection(nameof(ProcessCollections))]
public sealed class CollectGarbageTests
{
    [Fact]
    public void A_dropped_weak_key_is_gone_after_a_collection()
    {
        var lua = new Lua();
        Assert.Equal("nil\t2\n", lua.Run("""
            local weak = setmetatable({}, { __mode = 'k' })
            local kept = {}
            weak[kept] = 2
            for i = 1, 10 do weak[{}] = i end
            collectgarbage()
            local k, v = next(weak)
            print(next(weak, k), v)
            """));
    }

    [Fact]
    public void A_dropped_weak_value_is_gone_after_a_collection()
    {
        var lua = new Lua();
        Assert.Equal("nil\n", lua.Run("local weak = setmetatable({}, { __mode = 'v' }) weak[1] = {} collectgarbage('collect') print(weak[1])"));
    }

    [Fact]
    public void Without_AllowCollect_no_collection_runs()
    {
        var lua = new Lua(new LuaEngineOptions { AllowCollect = false });
        var loop = lua.Engine.Call(lua.Compile("return function() for i = 1, 20 do collectgarbage() collectgarbage('step') end return collectgarbage() end"));
        lua.Engine.Call(loop);
        var before = GC.CollectionCount(2);
        var result = lua.Engine.Call(loop);
        Assert.Equal(before, GC.CollectionCount(2));
        Assert.Equal(0, result.AsNumber());
    }

    [Fact]
    public void A_collection_runs_with_AllowCollect()
    {
        var lua = new Lua();
        var before = GC.CollectionCount(2);
        lua.Run("collectgarbage()");
        Assert.True(GC.CollectionCount(2) > before);
    }

    [Fact]
    public void Count_is_the_heap_in_kilobytes()
    {
        var lua = new Lua();
        var count = lua.Engine.Call(lua.Compile("return collectgarbage('count')")).AsNumber();
        Assert.InRange(count, 1, GC.GetTotalMemory(false) / 1024.0 * 4);
        var info = lua.Engine.Call(lua.Compile("return gcinfo()")).AsNumber();
        Assert.Equal(Math.Floor(info), info);
        Assert.InRange(info, 1, GC.GetTotalMemory(false) / 1024.0 * 4);
    }

    // newproxy's record of its metatables must not keep them (engine R4).
    [Fact]
    public void Dropped_proxies_and_their_metatables_are_collected()
    {
        var lua = new Lua();
        Assert.Equal("0\ttrue\n", lua.Run("""
            local kept = newproxy(true)
            local weak = setmetatable({}, { __mode = 'k' })
            for i = 1, 1000 do
              local p = newproxy(true)
              weak[p], weak[getmetatable(p)] = true, true
            end
            collectgarbage()
            local n = 0
            for _ in pairs(weak) do n = n + 1 end
            print(n, getmetatable(newproxy(kept)) == getmetatable(kept))
            """));
    }

    [Fact]
    public void A_proxy_of_another_engine_is_refused()
    {
        var first = new Lua();
        var second = new Lua();
        var proxy = first.Engine.Call(first.Compile("return newproxy(true)"));
        var error = Assert.Throws<LuaException>(() => second.Engine.Call(second.Compile("newproxy(...)"), proxy));
        Assert.Equal("test:1: bad argument #1 to 'newproxy' (boolean or proxy expected)", error.Message);
    }

    // What gc.lua:88-94 does: allocate until gcinfo falls. Each turn allocates, so .NET must collect once its
    // allocation budget is spent, and that frees every table but the last.
    [Fact]
    public void Gcinfo_falls_when_the_garbage_of_a_loop_is_collected()
    {
        var lua = new Lua();
        GC.Collect(); // waits for a background collection that an earlier test started: its end lowers gcinfo without counting
        var before = GC.CollectionCount(0);
        var turns = lua.Engine.Call(lua.Compile("""
            local bytes, turns = gcinfo(), 0
            while true do
              local now = gcinfo()
              if now < bytes then return turns end
              bytes, turns = now, turns + 1
              a = {}
            end
            """)).AsNumber();
        Assert.InRange(turns, 1, 1e9);
        Assert.True(GC.CollectionCount(0) > before);
    }
}
