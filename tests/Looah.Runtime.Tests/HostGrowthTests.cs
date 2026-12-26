using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>What is remembered of the collections that scripts add to (script-containment; D-088).</summary>
public sealed class HostGrowthTests
{
    private readonly HostGrowth _growth = new(new LuaEngine().Memory, static l => ((List<int>)l).Count, null);

    [Fact]
    public void A_collection_is_forgotten_with_it()
    {
        var kept = new List<int>();
        var entry = _growth.Charge(kept, 8);
        for (var i = 0; i < 200; i++)
        {
            Touch(_growth);
            GC.Collect();
        }

        Assert.InRange(_growth.Count, 1, 40);
        Assert.Same(entry, _growth.Known(kept));
        Assert.Null(_growth.Known(new List<int>()));
        GC.KeepAlive(kept);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Touch(HostGrowth growth) => growth.Charge(new List<int>(), 8).Added(8);
    }

    [Fact]
    public void Elements_count_until_they_are_gone()
    {
        var entry = _growth.Charge(new List<int>(), 300);
        entry.Added(100);
        entry.Added(200);
        Assert.Equal(300, entry.Settle(5));
        Assert.Equal(150, entry.Settle(1));   // the host took one, and which can't be told
        entry.Removed(500);
        Assert.Equal(0, entry.Settle(1));
    }

    [Fact]
    public void A_replaced_element_no_longer_counts()
    {
        var entry = _growth.Charge(new List<int>(), 0);
        for (var i = 0; i < 100; i++)
        {
            entry.Replaced(1000, null, count: 3);
        }

        Assert.Equal(3000, entry.Settle(3));
        entry.Replaced(10, 1000, count: 3);
        Assert.Equal(2010, entry.Settle(3));
    }
}
