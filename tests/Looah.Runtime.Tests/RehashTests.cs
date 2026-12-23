using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>
/// Adding and removing keys in turn costs a bounded number of nodes visited per write, however full the table was
/// (add-official-test-suite, script-containment). Counted from the node array, which each rehash replaces.
/// </summary>
public sealed class RehashTests
{
    private double _lastKey;   // so that Replace's keys are always new

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replacing_one_key_in_a_full_table_does_not_rehash_it_each_time(bool keyed)
    {
        const int Size = 1 << 16, Writes = 20_000;
        var t = new LuaTable();
        var crafted = keyed ? CollidingKeys.WholeNumbers(Size) : null;
        for (var i = 0; i < Size - 1; i++)
        {
            t[crafted is null ? i + 0.5 : crafted[i]] = i;
        }

        Assert.Equal(keyed, t.IsKeyed);
        Assert.Equal(Size, t.NodeStorage.Length);
        var (rehashes, nodes) = Replace(t, Writes);

        // The first doubles the nodes. The next is at least a quarter of them away: No_size_is_a_bad_one goes further.
        Assert.Equal(1, rehashes);
        Assert.Equal(3 * Size, nodes);
        Assert.Equal(2 * Size, t.NodeStorage.Length);
        Assert.Equal(Size - 1, t.Count());
    }

    [Fact]
    public void No_size_is_a_bad_one()
    {
        for (var live = 1; live <= 300; live++)
        {
            var t = new LuaTable();
            for (var i = 0; i < live; i++)
            {
                t[i + 0.5] = i;
            }

            var (_, nodes) = Replace(t, 5000);
            Assert.InRange(nodes, 0, 8 * 5000);
            Assert.InRange(t.NodeStorage.Length, live, Math.Max(4, live * 4));
        }
    }

    // Lua 5.1's sizes, on which traversal order rests: only a table that had a key removed gets others.
    [Fact]
    public void A_table_that_only_grows_doubles_when_it_is_full()
    {
        var t = new LuaTable();
        for (var i = 1; i <= 5000; i++)
        {
            t[i + 0.5] = i;
            Assert.Equal((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)i), t.NodeStorage.Length);
        }
    }

    [Fact]
    public void A_table_that_is_emptied_still_shrinks()
    {
        var t = new LuaTable();
        for (var i = 0; i < 16_384; i++)
        {
            t[i + 0.5] = i;
        }

        for (var i = 0; i < 16_384; i++)
        {
            t[i + 0.5] = LuaValue.Nil;
        }

        // Two keys that collide: one alone takes a removed key's node, and nothing rehashes.
        Assert.Equal(16_384, t.NodeStorage.Length);
        foreach (var key in CollidingKeys.WholeNumbers(2))
        {
            t[key] = 1;
        }

        Assert.Equal(4, t.NodeStorage.Length);   // two would be full
    }

    [Fact]
    public void The_doubled_nodes_are_charged()
    {
        var engine = TestLua.Engine();
        var t = new LuaTable(engine.Shapes, 0, 1024);
        engine.Globals[1] = t;
        for (var i = 0; i < 1023; i++)
        {
            t[i + 0.5] = i;
        }

        Assert.Equal(1024, t.NodeStorage.Length);
        var measured = engine.MeasureMemory();
        var remaining = engine.Memory.Remaining;
        while (t.NodeStorage.Length == 1024)
        {
            Replace(t, 1);
        }

        const int NodeSize = 40;
        Assert.Equal(2048, t.NodeStorage.Length);
        Assert.Equal(MemoryBudget.ArrayHeader + (2048 * NodeSize), remaining - engine.Memory.Remaining);
        Assert.Equal(1024 * NodeSize, engine.MeasureMemory() - measured);   // the old nodes no longer count
    }

    // Adds a new key and removes it, over and over; returns the rehashes, and the nodes they read and wrote.
    private (int Rehashes, long Nodes) Replace(LuaTable t, int writes)
    {
        var rehashes = 0;
        long nodes = 0;
        var storage = t.NodeStorage;
        for (var i = 0; i < writes; i++)
        {
            var key = -(++_lastKey) - 0.25;
            t[key] = 1;
            t[key] = LuaValue.Nil;
            if (!ReferenceEquals(storage, t.NodeStorage))
            {
                rehashes++;
                nodes += storage.Length + t.NodeStorage.Length;
                storage = t.NodeStorage;
            }
        }

        return (rehashes, nodes);
    }
}
