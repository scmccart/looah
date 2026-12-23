using System.Runtime.CompilerServices;

namespace Looah.StdLib.Tests;

/// <summary>The map behind <c>debug.upvalueid</c>, which must not use dependent handles (D-081).</summary>
[Collection(nameof(ProcessCollections))]
public sealed class UpvalueIdsTests
{
    [Fact]
    public void A_variable_keeps_its_id_across_growth_and_collections()
    {
        var ids = new UpvalueIds(new LuaEngine());
        var variables = Enumerable.Range(0, 1000).Select(_ => new object()).ToArray();
        var first = variables.Select(ids.Get).ToArray();
        GC.Collect();
        Assert.Equal(first, variables.Select(ids.Get));
        Assert.Equal(1000, first.Distinct().Count());
    }

    [Fact]
    public void Dead_variables_make_room_for_new_ones()
    {
        var ids = new UpvalueIds(new LuaEngine());
        for (var round = 0; round < 20; round++)
        {
            AddTemporaries(ids, 1000);
            GC.Collect();
        }

        Assert.InRange(ids.Capacity, 8, 8192);
    }

    [Fact]
    public void A_chain_through_ids_can_be_followed_after_a_collection()
    {
        // Each id's metatable leads to the next closure. In a ConditionalWeakTable this took quadratic time to collect.
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Debug);
        Assert.Equal("20000\n", lua.Run("""
            local function make() local x = {} return function() return x end end
            local root = make()
            local f = root
            for i = 1, 20000 do local g = make() debug.setmetatable(debug.upvalueid(f, 1), { g }) f = g end
            collectgarbage()
            local n = 0
            f = root
            while true do
              local mt = debug.getmetatable(debug.upvalueid(f, 1))
              if not mt then break end
              f, n = mt[1], n + 1
            end
            print(n)
            """));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddTemporaries(UpvalueIds ids, int count)
    {
        for (var i = 0; i < count; i++)
        {
            ids.Get(new object());
        }
    }
}
