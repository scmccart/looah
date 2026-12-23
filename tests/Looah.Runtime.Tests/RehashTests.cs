using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>
/// Adding and removing keys in turn costs a bounded number of slots visited per write, however large and full the table
/// was (add-official-test-suite, script-containment). Counted from the node array, which each rehash replaces, and the
/// array part, which it reads and may replace.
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

    // A rehash reads the whole array part, whose size a few other keys say nothing about.
    [Theory]
    [InlineData(1 << 20, 1)]
    [InlineData(1 << 20, 2)]
    [InlineData(1 << 20, 24)]
    [InlineData(1 << 20, 1000)]
    [InlineData(1 << 20, 40_000)]
    [InlineData(700_000, 2)]
    [InlineData(1 << 16, 2)]
    [InlineData(1 << 16, 3000)]
    [InlineData(1000, 3)]
    [InlineData(33, 2)]
    [InlineData(0, 2)]
    public void Replacing_keys_beside_an_array_does_not_visit_it_each_time(int items, int others)
    {
        const int Writes = 200_000;
        foreach (var crafted in new[] { false, true })
        {
            // Crafted keys make the table keyed, where every insert takes a free node: the most rehashes there can be.
            var keys = crafted ? CollidingKeys.WholeNumbers(others + Writes) : null;
            var t = new LuaTable();
            for (var i = 1; i <= items; i++)
            {
                t[i] = i;
            }

            for (var i = 0; i < others; i++)
            {
                t[keys is null ? i + 0.5 : keys[i]] = i;
            }

            Assert.Equal(others, t.NodeStorage.Length == 0 ? 0 : t.Count() - items);
            var count = new Counter(t);
            for (var i = 0; i < Writes; i++)
            {
                var key = keys is null ? -i - 0.25 : keys[others + i];
                t[key] = 1;
                t[key] = LuaValue.Nil;
                count.Look();
            }

            // The first two may come at once: before one of them has made room.
            Assert.InRange(count.Slots, 0, (4L * (t.ArraySize + t.NodeStorage.Length)) + (48L * Writes));
            Assert.Equal(items + others, t.Count());
            Assert.InRange(t.NodeStorage.Length, 1, Math.Max(4, Math.Max(4 * others, t.ArraySize / 16)));
        }
    }

    // The array part grows and shrinks by one item more or less than half, and each key is removed after it has moved out
    // of the nodes, or by a new key in its node, so no rehash sees a removed one.
    [Fact]
    public void An_array_cannot_be_made_to_grow_and_shrink_each_time()
    {
        const int Size = 1 << 18, Cycles = 2000;
        var t = new LuaTable();
        for (var i = 1; i <= Size / 2; i++)
        {
            t[i] = i;
        }

        var count = new Counter(t);
        for (var i = 0; i < Cycles; i++)
        {
            foreach (var (key, value) in new (double, LuaValue)[]
            {
                (Size, 1), (Size - 1, 1), (Size, LuaValue.Nil), (Size - 1, LuaValue.Nil), (0.5, 1), (0.5, LuaValue.Nil),
            })
            {
                t[key] = value;
                count.Look();
            }
        }

        Assert.InRange(count.Slots, 0, (10L * Size) + (100L * 6 * Cycles));
    }

    [Fact]
    public void An_array_alone_gets_no_nodes()
    {
        var t = new LuaTable();
        var top = 0;
        for (var round = 1; round <= 5; round++)
        {
            // As a stack: up, half down, up further.
            for (var i = 0; i < 1000 * round; i++)
            {
                t[++top] = i;
            }

            for (var i = 0; i < 500 * round; i++)
            {
                t[top--] = LuaValue.Nil;
            }

            Assert.Empty(t.NodeStorage);
        }

        // Emptied and refilled, from both ends, and past where it ended.
        var size = t.ArraySize;
        for (var round = 0; round < 3; round++)
        {
            for (var i = 1; i <= size; i++)
            {
                t[round == 1 ? size + 1 - i : i] = LuaValue.Nil;
            }

            for (var i = 1; i <= size; i++)
            {
                t[round == 2 ? size + 1 - i : i] = i;
            }

            Assert.Empty(t.NodeStorage);
            Assert.Equal(size, t.ArraySize);
        }

        t[size + 1] = 1;
        Assert.Empty(t.NodeStorage);
        Assert.Equal(2 * size, t.ArraySize);
    }

    // A queue leaves its array behind, by Lua 5.1's rule, and then needs nodes for what it holds and no more.
    [Fact]
    public void A_queue_gets_nodes_only_for_what_it_holds()
    {
        const int Held = 1000;
        var t = new LuaTable();
        var count = new Counter(t);
        for (var i = 1; i <= 100_000; i++)
        {
            t[i] = i;
            if (i > Held)
            {
                t[i - Held] = LuaValue.Nil;
            }

            count.Look();
            Assert.InRange(t.NodeStorage.Length, 0, 4 * Held);
        }

        Assert.InRange(count.Slots, 0, 16 * 100_000);
    }

    [Fact]
    public void Keys_added_beside_an_array_get_Lua_s_sizes()
    {
        var t = new LuaTable();
        for (var i = 1; i <= 10_000; i++)
        {
            t[i] = i;
            t[i / 2 + 0.5] = i;
            var others = (i / 2) + 1;
            Assert.InRange(t.NodeStorage.Length, others, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(2 * others)));
        }

        var mostlyArray = new LuaTable();
        for (var i = 1; i <= 1 << 16; i++)
        {
            mostlyArray[i] = i;
        }

        for (var i = 1; i <= 100; i++)
        {
            mostlyArray[i + 0.5] = i;
            Assert.Equal((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)i), mostlyArray.NodeStorage.Length);
        }
    }

    [Fact]
    public void Nodes_kept_free_for_an_array_are_charged()
    {
        var engine = TestLua.Engine();
        var t = new LuaTable(engine.Shapes, 4096, 1 + ShapeTree.MaxKeys);   // too many for a shape, so it has nodes
        engine.Globals[1] = t;
        for (var i = 1; i <= 4096; i++)
        {
            t[i] = i;
        }

        for (var i = 0; i < 32; i++)
        {
            t[i + 0.5] = i;
        }

        t[0.5] = LuaValue.Nil;
        Assert.Equal(32, t.NodeStorage.Length);
        var measured = engine.MeasureMemory();
        var remaining = engine.Memory.Remaining;
        for (var i = 0; t.NodeStorage.Length == 32; i++)
        {
            t[-i - 0.5] = 1;
            t[-i - 0.5] = LuaValue.Nil;
        }

        const int NodeSize = 40;
        Assert.Equal(256, t.NodeStorage.Length);   // 32 live, and one free for every 32 of 4,096
        Assert.Equal(MemoryBudget.ArrayHeader + (256 * NodeSize), remaining - engine.Memory.Remaining);
        Assert.Equal((256 - 32) * NodeSize, engine.MeasureMemory() - measured);
    }

    // Adds a new key and removes it, over and over; returns the rehashes, and the slots they read and wrote.
    private (int Rehashes, long Slots) Replace(LuaTable t, int writes)
    {
        var count = new Counter(t);
        for (var i = 0; i < writes; i++)
        {
            var key = -(++_lastKey) - 0.25;
            t[key] = 1;
            t[key] = LuaValue.Nil;
            count.Look();
        }

        return (count.Rehashes, count.Slots);
    }

    // Counts a table's rehashes when it is asked after each write: one replaces the nodes, or, if there are none before
    // and after, the array.
    private sealed class Counter(LuaTable t)
    {
        private Array _nodes = t.NodeStorage;
        private int _array = t.ArraySize;

        public int Rehashes { get; private set; }

        public long Slots { get; private set; }

        public void Look()
        {
            if (!ReferenceEquals(_nodes, t.NodeStorage) || _array != t.ArraySize)
            {
                Rehashes++;
                Slots += _nodes.Length + t.NodeStorage.Length + _array + (_array == t.ArraySize ? 0 : t.ArraySize);
                _nodes = t.NodeStorage;
                _array = t.ArraySize;
            }
        }
    }
}
