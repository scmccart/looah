using System.Runtime.CompilerServices;
using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>
/// Keys crafted to collide cost a bounded number of comparisons each, and change no order between processes (D-082,
/// engine R4). Everything is counted in nodes, never timed.
/// </summary>
public sealed class HashFloodingTests
{
    public static TheoryData<string, bool> Attacks
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var kind in new[] { "strings", "long strings", "fractions", "whole numbers" })
            {
                data.Add(kind, false);
                data.Add(kind, true);
            }

            return data;
        }
    }

    private static LuaValue[] Keys(string kind, int count) => kind switch
    {
        "strings" => [.. CollidingKeys.Strings(count).Select(k => (LuaValue)LuaString.Create(k))],
        "long strings" => [.. CollidingKeys.LongStrings(12).Select(k => (LuaValue)LuaString.Create(k))],
        "fractions" => [.. CollidingKeys.Fractions(count).Select(k => (LuaValue)k)],
        "whole numbers" => [.. CollidingKeys.WholeNumbers(count).Select(k => (LuaValue)k)],
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static LuaTable NewTable(bool weak) => weak ? new LuaTable { Metatable = Mode("k") } : new LuaTable();

    private static int LongestWalk(LuaTable t) => t.Weak is { } weak ? weak.LongestWalk() : t.LongestWalk();

    private static bool IsKeyed(LuaTable t) => t.Weak is { } weak ? weak.IsKeyed : t.IsKeyed;

    // Without this the tests below would attack nothing.
    [Fact]
    public void The_crafted_keys_do_collide()
    {
        foreach (var kind in new[] { "strings", "long strings", "fractions", "whole numbers" })
        {
            var keys = Keys(kind, 4096);
            Assert.Single(keys.Select(LuaTable.Hash).Distinct());
            Assert.Equal(4096, keys.Distinct().Count());
        }

        Assert.Equal(CollidingKeys.HashOfState(5), LuaString.Create(CollidingKeys.Strings(1, 5)[0]).GetHashCode());
    }

    [Theory, MemberData(nameof(Attacks))]
    public void No_walk_passes_the_limit(string kind, bool weak)
    {
        var keys = Keys(kind, 100_000);
        var t = NewTable(weak);
        for (var i = 0; i < keys.Length; i++)
        {
            t[keys[i]] = i;
            if (i < 100 || i % 5000 == 0)
            {
                Assert.InRange(LongestWalk(t), 1, KeyedHash.MaxChain);
            }
        }

        Assert.True(IsKeyed(t));
        Assert.InRange(LongestWalk(t), 1, KeyedHash.MaxChain);
        for (var i = 0; i < keys.Length; i++)
        {
            Assert.Equal(i, t[keys[i]].AsNumber());
        }

        // A traversal looks up each key in turn. It gives them all once, in the order they came, but for the first few,
        // which the fixed hash had placed.
        var first = weak ? 0 : KeyedHash.MaxChain + 1;
        var order = t.Select(e => (int)e.Value.AsNumber()).ToArray();
        Assert.Equal(Enumerable.Range(0, first), order.Take(first).Order());
        Assert.Equal(Enumerable.Range(first, keys.Length - first), order.Skip(first));
    }

    [Fact]
    public void Honest_tables_stay_as_they_were()
    {
        foreach (var weak in new[] { false, true })
        {
            var t = NewTable(weak);
            for (var i = 0; i < 100_000; i++)
            {
                t[S("entity_name_" + i)] = i;
                t[i + 0.5] = i;
            }

            Assert.False(IsKeyed(t));
            Assert.InRange(LongestWalk(t), 1, 20);
        }
    }

    // Each chain here is short enough when its keys are inserted. Taking over the last node of one, dead, for the first
    // key of the next would join them, and a lookup in the first would walk them all: thousands of nodes, without the
    // unlinking in Insert.
    [Fact]
    public void Chains_cannot_be_strung_together_through_dead_nodes()
    {
        const int Size = 4096;
        var states = new int[Size];   // for each main position, a state that hashes to it
        for (int state = 1, found = 0; found < Size; state++)
        {
            ref var slot = ref states[CollidingKeys.HashOfState(state) & (Size - 1)];
            if (slot == 0)
            {
                slot = state;
                found++;
            }
        }

        var t = new LuaTable(0, Size);
        var head = 0;
        var free = Size;   // free nodes are handed out from the end
        IEnumerator<LuaValue> KeysAt(int main) => CollidingKeys.Strings(40, states[main]).Select(k => (LuaValue)LuaString.Create(k)).GetEnumerator();
        static LuaValue Take(IEnumerator<LuaValue> keys) => keys.MoveNext() ? keys.Current : throw new InvalidOperationException();

        var keys = KeysAt(head);
        t[Take(keys)] = 1;
        while (free > 64)
        {
            var last = Take(keys);   // the first key after the head ends up last
            t[last] = 1;
            for (var i = 0; i < 29; i++)
            {
                t[Take(keys)] = 1;
            }

            t[last] = LuaValue.Nil;
            head = free - 1;
            free -= 30;
            keys = KeysAt(head);
            t[Take(keys)] = 1;
        }

        Assert.False(t.IsKeyed);
        Assert.InRange(t.LongestWalk(), 30, KeyedHash.MaxChain);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_attacked_table_agrees_with_a_model(bool weak)
    {
        LuaValue[] crafted = [.. Keys("strings", 200), .. Keys("fractions", 100)];
        for (var seed = 0; seed < 50; seed++)
        {
            var random = new Random(seed);
            var t = NewTable(weak);
            var model = new Dictionary<LuaValue, LuaValue>();
            for (var i = 0; i < 4000; i++)
            {
                var key = random.Next(3) == 0 ? new LuaValue(random.Next(-5, 60)) : crafted[random.Next(crafted.Length)];
                if (random.Next(5) < 2)
                {
                    t[key] = LuaValue.Nil;
                    model.Remove(key);
                }
                else
                {
                    t[key] = i;
                    model[key] = i;
                }

                Assert.Equal(model.GetValueOrDefault(key), t[key]);
                if (i % 1000 == 999)
                {
                    Assert.Equal(model.Count, t.Count());
                    Assert.All(t, e => Assert.Equal(model[e.Key], e.Value));
                    Assert.InRange(LongestWalk(t), 0, KeyedHash.MaxChain);

                    // Removing during a traversal visits every key once. Then the table is refilled, the last time after
                    // a clear, which keeps the storage.
                    if (i % 2000 == 1999)
                    {
                        var seen = 0;
                        var at = LuaValue.Nil;
                        while (t.Next(ref at, out _))
                        {
                            t[at] = LuaValue.Nil;
                            seen++;
                        }

                        Assert.Equal(model.Count, seen);
                        model.Clear();
                    }
                    else if (i == 2999)
                    {
                        t.Clear();
                        model.Clear();
                        Assert.Empty(t);
                    }
                }
            }

            Assert.True(IsKeyed(t));

            // To the other mode and back.
            t.Metatable = weak ? null : Mode("k");
            Assert.Equal(model.Count, t.Count());
            t.Metatable = weak ? Mode("k") : null;
            Assert.Equal(model.OrderBy(e => e.Value.AsNumber()), t.OrderBy(e => e.Value.AsNumber()));
        }
    }

    // A weak table that shrinks joins the chains of keys whose hashes are only alike in their low bits.
    [Fact]
    public void A_weak_table_that_shrinks_keeps_its_walks_short()
    {
        const int Kept = 200;
        var t = NewTable(weak: true);
        var alike = Enumerable.Range(1, int.MaxValue).Where(s => (CollidingKeys.HashOfState(s) & 1023) == 0).Take(Kept)
            .Select(s => (LuaValue)LuaString.Create(CollidingKeys.Strings(1, s)[0])).ToArray();
        for (var i = 0; i < 100_000; i++)
        {
            t[i] = 1;
        }

        foreach (var key in alike)
        {
            t[key] = 1;
        }

        Assert.False(IsKeyed(t));
        for (var i = 0; i < 100_000; i++)
        {
            t[i] = LuaValue.Nil;
        }

        for (var i = 0.5; t.Weak!.Capacity > 1024; i++)
        {
            t[i] = 1;
            t[i] = LuaValue.Nil;
        }

        Assert.True(IsKeyed(t));
        Assert.InRange(LongestWalk(t), 1, KeyedHash.MaxChain);
        Assert.All(alike, k => Assert.Equal(1, t[k].AsNumber()));
    }

    // Objects, picked for hashes that are near each other: one long run under linear probing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Objects_whose_hashes_are_near_each_other_do_not_make_long_walks(bool weak)
    {
        var picked = new List<LuaTable>();
        while (picked.Count < 5000)
        {
            var o = new LuaTable();
            if ((LuaTable.Hash(o) & 8191) < 512)
            {
                picked.Add(o);
            }
        }

        var t = NewTable(weak);
        foreach (var o in picked)
        {
            t[o] = 1;
        }

        Assert.InRange(LongestWalk(t), 1, KeyedHash.MaxChain);
        Assert.All(picked, o => Assert.Equal(1, t[o].AsNumber()));
    }

    // Dead entries may be in the chains when a weak table becomes keyed.
    [Fact]
    public void Collected_keys_survive_neither_becoming_keyed_nor_a_traversal()
    {
        var engine = TestLua.Engine();
        var t = engine.CreateTable();
        t.Metatable = Mode("k");
        var kept = new LuaTable();
        t[kept] = 1;
        AddTemporaries(t);
        GC.Collect();
        foreach (var key in Keys("strings", 1000))
        {
            t[key] = 1;
        }

        Assert.True(t.Weak!.IsKeyed);
        Assert.InRange(LongestWalk(t), 1, KeyedHash.MaxChain);
        Assert.Equal(1001, t.Count());
        Assert.Equal(1, t[kept].AsNumber());

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void AddTemporaries(LuaTable t)
        {
            for (var i = 0; i < 20; i++)
            {
                t[new LuaTable()] = new LuaTable();
            }
        }
    }

    // The first line is the keyed hash of one string: were it the same, the secret would be none, and a script could
    // craft keys for it too. The AOT harness checks this under NativeAOT.
    [Fact]
    public void The_keyed_hash_differs_between_processes_and_no_order_does()
    {
        const string Program = "Looah.Runtime.Tests.dll";
        var a = HashProbe.FromAnotherProcess(Program);
        var b = HashProbe.FromAnotherProcess(Program);
        Assert.NotEqual(a[0], b[0]);
        Assert.Equal(2, a.Count(line => line == "keyed True"));
        Assert.True(a.Length > 5000);
        Assert.Equal(a[1..], b[1..]);
        Assert.Equal(a[1..], HashProbe.Lines().Skip(1));
    }

    [Fact]
    public void A_warm_keyed_table_allocates_nothing()
    {
        LuaValue[] keys = [.. Keys("strings", 500), .. Keys("long strings", 0).Take(500), .. Keys("fractions", 500), true, new LuaTable()];
        foreach (var weak in new[] { false, true })
        {
            var t = NewTable(weak);
            Work(t, keys);
            Assert.True(IsKeyed(t));
            var before = GC.GetAllocatedBytesForCurrentThread();
            var sum = Work(t, keys);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(sum > 0);

            t.Clear();   // which keeps the storage, the buckets too
            before = GC.GetAllocatedBytesForCurrentThread();
            Work(t, keys);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        static double Work(LuaTable t, LuaValue[] keys)
        {
            double sum = 0;
            foreach (var key in keys)
            {
                t[key] = 1;
                sum += t[key].AsNumber();
                t[key] = LuaValue.Nil;
                t[key] = 2;
            }

            foreach (var (_, value) in t)
            {
                sum += value.AsNumber();
            }

            return sum;
        }
    }

    // The buckets and all: what is charged, what a measurement counts and what .NET allocates agree.
    [Fact]
    public void Becoming_keyed_is_charged_and_measured()
    {
        var engine = TestLua.Engine();
        var keys = Keys("fractions", KeyedHash.MaxChain + 1);
        var empty = engine.MeasureMemory();
        var remaining = engine.Memory.Remaining;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var t = new LuaTable(engine.Shapes, 0, 64);
        foreach (var key in keys)
        {
            t[key] = 1;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(t.IsKeyed);
        Assert.Equal(64, t.NodeStorage.Length);
        Assert.Equal(allocated, remaining - engine.Memory.Remaining);
        engine.Globals[1] = t;
        Assert.InRange(engine.MeasureMemory() - empty, allocated, allocated + 100);   // 100: the array part of the globals

        // Growing replaces the nodes and the buckets.
        remaining = engine.Memory.Remaining;
        before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; t.NodeStorage.Length == 64; i++)
        {
            t[i + 0.5] = 1;
        }

        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(allocated, remaining - engine.Memory.Remaining);
        Assert.Equal((2 * MemoryBudget.ArrayHeader) + (128 * (40 + 4)), allocated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_keyed_table_that_grows_is_charged_for_what_it_holds(bool weak)
    {
        var engine = TestLua.Engine();
        var t = engine.CreateTable();
        engine.Globals[1] = t;
        if (weak)
        {
            t.Metatable = Mode("k");
        }

        var empty = engine.MeasureMemory();
        var remaining = engine.Memory.Remaining;
        foreach (var key in Keys("whole numbers", 10_000))
        {
            t[key] = 1;
        }

        var charged = remaining - engine.Memory.Remaining;
        var grown = engine.MeasureMemory() - empty;
        Assert.True(IsKeyed(t));
        Assert.InRange(charged, grown, grown * 3);
    }

    // The refusal comes in a rehash or never: a table is not left without the entries it had.
    [Theory]
    [InlineData("")]
    [InlineData("setmetatable(t, { __mode = 'k' })")]
    public void A_refusal_while_keyed_loses_nothing(string prepare)
    {
        var engine = TestLua.Engine(new LuaEngineOptions { MaxMemory = 1 << 20 });
        Assert.Equal("false\tnot enough memory\ttrue", engine.Eval($$"""
            t = {} {{prepare}}
            local n = 0
            local ok, e = pcall(function() while true do t[2^52 + n * (2^32 + 1)] = n n = n + 1 end end)
            local all = true
            for i = 0, n - 1 do all = all and t[2^52 + i * (2^32 + 1)] == i end
            return ok, e, all
            """));
        Assert.True(IsKeyed(engine.Globals[engine.CreateString("t")].AsTable()));
    }

    [Fact]
    public void Colliding_first_keys_give_up_shapes_not_time()
    {
        var tree = new ShapeTree();
        var tables = CollidingKeys.Strings(1000).Select(k =>
        {
            var t = new LuaTable(tree);
            t[LuaString.Create(k)] = 1;
            return t;
        }).ToList();
        Assert.Equal(KeyedHash.MaxChain, tables.Count(t => t.IsShaped));
        Assert.All(tables, t => Assert.Equal(1, t.Single().Value.AsNumber()));

        // Other keys still get shapes, and records of the first types still share theirs.
        var honest = new LuaTable(tree);
        honest[S("x")] = 1;
        Assert.True(honest.IsShaped);
        var again = new LuaTable(tree);
        again[LuaString.Create(CollidingKeys.Strings(1)[0])] = 1;
        Assert.Same(tables[0].Shape, again.Shape);
    }

    // Whether a table is shaped decides its order, so it mustn't depend on when .NET collected other tables.
    [Fact]
    public void Colliding_first_keys_give_up_shapes_whether_or_not_the_others_were_collected()
    {
        var tree = new ShapeTree();
        AddTemporaries(tree);
        GC.Collect();
        var t = new LuaTable(tree);
        t[LuaString.Create(CollidingKeys.Strings(KeyedHash.MaxChain + 1)[^1])] = 1;
        Assert.False(t.IsShaped);

        // A key that had a transition gets it back.
        var first = new LuaTable(tree);
        first[LuaString.Create(CollidingKeys.Strings(1)[0])] = 1;
        Assert.True(first.IsShaped);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void AddTemporaries(ShapeTree tree)
        {
            foreach (var key in CollidingKeys.Strings(KeyedHash.MaxChain))
            {
                new LuaTable(tree)[LuaString.Create(key)] = 1;
            }
        }
    }

    [Fact]
    public void Colliding_constants_give_up_sharing_not_time()
    {
        var cache = new StringCache(recentSize: 1);
        var owner = new object();
        foreach (var key in CollidingKeys.Strings(1000))
        {
            Assert.Equal(key, cache.Pin(key, owner).ToArray());
        }

        Assert.Equal(StringCache.MaxProbes, cache.PinnedCount);

        // Honest constants keep theirs, in the same cache, but for a few whose places the crafted ones have taken.
        for (var i = 0; i < 1000; i++)
        {
            cache.Pin(System.Text.Encoding.ASCII.GetBytes("entity_name_" + i), owner);
        }

        Assert.InRange(cache.PinnedCount - StringCache.MaxProbes, 980, 1000);
        GC.KeepAlive(owner);
    }

    [Fact]
    public void A_string_s_mark_and_its_keyed_hash_do_not_disturb_each_other()
    {
        var s = LuaString.FromString("a key");
        s.MemoryMark = 255;
        var hash = s.GetKeyedHash();
        Assert.Equal(255, s.MemoryMark);
        s.MemoryMark = 1;
        Assert.Equal(hash, s.GetKeyedHash());
        Assert.Equal(hash, LuaString.FromString("a key").GetKeyedHash());
        Assert.Equal(1, s.MemoryMark);
    }

    // The strings' marks have 8 bits and go round; a trace must count a string all the same.
    [Fact]
    public void Strings_are_counted_by_every_trace()
    {
        var engine = TestLua.Engine();
        engine.Globals[1] = LuaString.Create(new byte[100_000]);
        var expected = engine.MeasureMemory();
        for (var i = 0; i < 600; i++)
        {
            Assert.Equal(expected, engine.MeasureMemory());
        }
    }
}
