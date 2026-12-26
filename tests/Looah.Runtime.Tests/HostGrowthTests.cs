using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>What is remembered of the collections that scripts put something into (script-containment; D-088).</summary>
public sealed class HostGrowthTests
{
    private readonly HostGrowth _growth = new(new LuaEngine());

    private static HostGrowth.Entry Entry() => new(new object());

    [Fact]
    public void A_collection_is_forgotten_with_it()
    {
        var kept = new List<int>();
        var entry = Touch(_growth, kept);
        for (var i = 0; i < 200; i++)
        {
            Touch(_growth, []);
            GC.Collect();
        }

        Assert.InRange(_growth.Count, 1, 40);
        Assert.Same(entry, _growth.Known(kept));
        Assert.Null(_growth.Known(new List<int>()));
        GC.KeepAlive(kept);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static HostGrowth.Entry? Touch(HostGrowth growth, List<int> list) => growth.Prepare(list, ListKind<int>.Instance, 0, 8, 1, default);
    }

    [Fact]
    public void Elements_count_until_they_are_gone()
    {
        var entry = Entry();
        entry.Added(100, 0, 1);
        entry.Added(200, 0, 2);
        entry.Settle(5);
        Assert.Equal(300, entry.Total);
        entry.Settle(1);   // the host took one, and which can't be told
        Assert.Equal(150, entry.Total);
        entry.Removed(500, 0, 1);
        Assert.Equal(0, entry.Total);
    }

    // A script chooses what it replaces: small ones must not take a large one off the count.
    [Fact]
    public void An_element_of_unknown_size_takes_off_no_more_than_the_smallest()
    {
        var entry = Entry();
        entry.Added(1_000_000, 0, 1);
        entry.Added(10, 0, 2);
        for (var i = 0; i < 100; i++)
        {
            entry.Replaced(10, null, 2);
            entry.Added(10, 0, 3);
            entry.Removed(null, 0, 3);
        }

        Assert.Equal(1_000_010, entry.Total);
    }

    [Fact]
    public void An_element_that_may_be_the_hosts_takes_off_nothing()
    {
        var entry = Entry();
        entry.Added(1000, 0, 3);
        entry.Removed(null, 0, 3);
        Assert.Equal(1000, entry.Total);
        entry.Replaced(1000, null, 2);
        Assert.Equal(2000, entry.Total);
        entry.Replaced(1000, null, 2);
        Assert.Equal(2000, entry.Total);
    }

    [Fact]
    public void One_object_made_twice_counts_once()
    {
        object made = new();
        _growth.Track(made, null, 0, new(100, null));
        _growth.Track(made, null, 0, new(100, null));
        Assert.Equal(100, _growth.Known(made)!.Total);
    }
}
