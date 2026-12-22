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
    }
}
