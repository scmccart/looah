using System.Runtime.CompilerServices;
using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>
/// The values of dead weak keys are dropped, and no script can make that costly (D-081). Work is counted in slots
/// visited, not seconds.
/// </summary>
[Collection(nameof(ProcessMemory))]
public sealed class WeakSweepTests
{
    private static WeakSweeper Sweeper(LuaEngine engine) => engine.Memory.WeakSweeper;

    private static LuaTable Weak(LuaEngine engine)
    {
        var t = engine.CreateTable();
        t.Metatable = Mode("k");
        return t;
    }

    [Theory]
    [InlineData(1, 50_000)]
    [InlineData(50_000, 1)]
    [InlineData(200, 200)]
    public void A_write_visits_a_bounded_number_of_slots(int tables, int entries)
    {
        var engine = TestLua.Engine();
        var kept = Enumerable.Range(0, tables).Select(_ => Weak(engine)).ToArray();
        foreach (var t in kept)
        {
            FillWithTemporaries(t, entries);
        }

        // Overwrites an entry, so no write rehashes, with a collection before every tenth.
        var sweeper = Sweeper(engine);
        var target = Weak(engine);
        target[1] = 0;
        for (var i = 0; i < 200; i++)
        {
            if (i % 10 == 0)
            {
                GC.Collect();
            }

            var before = sweeper.Work;
            target[1] = i;
            Assert.InRange(sweeper.Work - before, 0, WeakSweeper.SlotsPerWrite);
        }

        GC.KeepAlive(kept);
    }

    [Fact]
    public void Collections_between_writes_do_not_keep_a_pass_from_finishing()
    {
        var engine = TestLua.Engine();
        var first = Weak(engine);
        FillWithTemporaries(first, 3000);
        var last = Weak(engine);
        var value = AddTemporary(last);
        var writes = Weak(engine);
        for (var i = 0; i < 1000 && value.IsAlive; i++)
        {
            GC.Collect();
            writes[1] = i;
        }

        Assert.False(value.IsAlive);
        GC.KeepAlive(first);
        GC.KeepAlive(last);
    }

    [Fact]
    public void Without_a_collection_a_write_sweeps_nothing()
    {
        var engine = TestLua.Engine();
        var t = Weak(engine);
        FillWithTemporaries(t, 1000);
        engine.Collect();
        var before = Sweeper(engine).Work;
        var collections = GC.CollectionCount(2);
        t[1] = 1;
        Assert.SkipUnless(GC.CollectionCount(2) == collections, "The runtime collected during the test.");
        Assert.Equal(0, Sweeper(engine).Work - before);
    }

    [Fact]
    public void Adding_and_removing_one_key_does_not_rehash_a_large_table_each_time()
    {
        // Filled to just under every size it could be left at.
        var engine = TestLua.Engine();
        for (var entries = 3000; entries <= 6200; entries += 25)
        {
            var t = Weak(engine);
            for (var i = 1; i <= entries; i++)
            {
                t[i] = i;
            }

            var before = Sweeper(engine).Work;
            for (var i = 0; i < 1000; i++)
            {
                t[entries + 1 + i] = 1;
                t[entries + 1 + i] = LuaValue.Nil;
            }

            Assert.InRange(Sweeper(engine).Work - before, 0, 4 * 16_384);
        }
    }

    [Fact]
    public void Filling_tables_costs_work_in_proportion_to_the_writes()
    {
        var engine = TestLua.Engine();
        engine.RunAll("""
            local h = setmetatable({}, { __mode = 'k' })
            H, R = h, {}
            local k = R
            for i = 1, 100000 do local n = {} h[k] = n k = n end
            """);
        Assert.InRange(Sweeper(engine).Work, 0, 100_000L * (WeakSweeper.SlotsPerWrite + 12));
    }

    [Fact]
    public void A_collected_key_s_value_is_dropped_by_the_next_writes()
    {
        var engine = TestLua.Engine();
        var idle = Weak(engine);
        var value = AddTemporary(idle);
        GC.Collect();
        Assert.True(value.IsAlive);   // the entry is gone, but the table isn't touched
        Assert.Empty(idle);
        Weak(engine)[1] = 1;          // any weak table of the engine
        GC.Collect();
        Assert.False(value.IsAlive);
        GC.KeepAlive(idle);
    }

    [Fact]
    public void Collect_takes_one_link_of_a_dead_chain_at_a_time_as_in_5_1()
    {
        var engine = TestLua.Engine();
        var t = Weak(engine);
        AddChain(t, 100);
        engine.Collect();
        var left = t.Count();
        Assert.InRange(left, 98, 99);   // 98 if the runtime collected again before the count
        engine.Collect();
        Assert.InRange(t.Count(), left - 2, left - 1);
    }

    [Fact]
    public void A_traversal_continues_across_a_sweep()
    {
        var engine = TestLua.Engine();
        var t = Weak(engine);
        var kept = Enumerable.Range(0, 50).Select(_ => (LuaValue)new LuaTable()).ToArray();
        foreach (var key in kept)
        {
            t[key] = new LuaTable();
        }

        FillWithTemporaries(t, 200);
        var seen = new HashSet<LuaValue>();
        var at = LuaValue.Nil;
        while (t.Next(ref at, out _))
        {
            Assert.True(seen.Add(at));
            if (seen.Count == 10)
            {
                engine.Collect();
            }
        }

        Assert.All(kept, k => Assert.Contains(k, seen));
    }

    // In a kv table only the value of the entry was collected: the traversal stands on a key that is alive.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_traversal_continues_from_a_live_key_whose_value_was_swept(bool objectKeys)
    {
        var engine = TestLua.Engine();
        var t = engine.CreateTable();
        t.Metatable = Mode("kv");
        var kept = new LuaTable();
        t[kept] = S("a string, so that the table is swept");
        var keys = Enumerable.Range(0, 3).Select(i => objectKeys ? (LuaValue)new LuaTable() : S("key" + i)).ToArray();
        AddTemporaryValues(t, keys);
        var last = new LuaTable();
        t[S("last")] = last;

        var at = keys[1];
        engine.Collect();
        Assert.Equal(LuaValue.Nil, t[at]);
        Assert.True(t.Next(ref at, out var value));
        Assert.Equal(S("last"), at);
        Assert.Equal((LuaValue)last, value);

        // The key can be used again, and a key that dies later leaves nothing.
        t[keys[0]] = last;
        Assert.Equal((LuaValue)last, t[keys[0]]);
        Assert.Equal(3, t.Count());
        GC.KeepAlive(kept);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddTemporaryValues(LuaTable t, LuaValue[] keys)
    {
        foreach (var key in keys)
        {
            t[key] = new LuaTable();
        }
    }

    // A dead weak table (a) holds another (b) strongly. .NET runs both finalizers, which free the handles b reads, after
    // the collection that found them dead; b must be out of reach by then.
    [Fact]
    public void A_dead_weak_table_is_never_found_again()
    {
        var engine = TestLua.Engine();
        var found = Weak(engine);
        found.Metatable = Mode("v");
        var key = new LuaTable();
        AddDeadTables(engine, found, key);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.Equal(LuaValue.Nil, found[1]);
        GC.KeepAlive(key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddDeadTables(LuaEngine engine, LuaTable found, LuaTable key)
    {
        var a = Weak(engine);
        var b = Weak(engine);
        b[key] = new LuaTable();
        a[S("b")] = b;
        found[1] = b;
    }

    [Fact]
    public void Dropped_tables_leave_the_sweeper()
    {
        var engine = TestLua.Engine();
        for (var i = 0; i < 10_000; i++)
        {
            FillWithTemporaries(Weak(engine), 1);
        }

        engine.Collect();
        Assert.InRange(Sweeper(engine).Tables, 0, 10);
    }

    [Fact]
    public void A_table_made_without_an_engine_sweeps_itself()
    {
        var t = new LuaTable { Metatable = Mode("k") };
        var value = AddTemporary(t);
        GC.Collect();
        t[1] = 1;
        GC.Collect();
        Assert.False(value.IsAlive);
        GC.KeepAlive(t);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FillWithTemporaries(LuaTable t, int count)
    {
        for (var i = 0; i < count; i++)
        {
            t[new LuaTable()] = new LuaTable();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddTemporary(LuaTable t)
    {
        var value = new LuaTable();
        t[new LuaTable()] = value;
        return new WeakReference(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddChain(LuaTable t, int links)
    {
        var key = new LuaTable();
        for (var i = 0; i < links; i++)
        {
            var next = new LuaTable();
            t[key] = next;
            key = next;
        }
    }
}
