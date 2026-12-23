extern alias baseline;
extern alias keyed;
using System.Diagnostics;
using keyed::Looah;
using Base = baseline::Looah.Harness;
using Keyed = keyed::Looah.Harness;

namespace HashFlooding.Tests;

public class PrototypeTests
{
    private static LuaValue S(byte[] bytes) => LuaString.Create(bytes);

    private static LuaTable Weak(string mode)
    {
        var meta = new LuaTable();
        meta[LuaString.FromString("__mode")] = LuaString.FromString(mode);
        return new LuaTable { Metatable = meta };
    }

    // Leaving a dead node's chain changes no placement, so every honest table keeps its order.
    [Fact]
    public void Honest_tables_keep_todays_order()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var writes = Writes(new Random(seed), 2000);
            Assert.Equal(Base.Order(writes), Keyed.Order(writes));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_walk_passes_the_limit(bool weak)
    {
        LuaValue[][] sets =
        [
            [.. CollidingKeys.KnownSeed(5000, 1).Select(S)],
            [.. CollidingKeys.AnySeed(12).Select(S)],
            [.. CollidingKeys.Doubles(5000).Select(d => new LuaValue(d))],
            [.. CollidingKeys.Integers(5000).Select(d => new LuaValue(d))],
        ];
        foreach (var keys in sets)
        {
            var t = weak ? Weak("k") : new LuaTable();
            for (var i = 0; i < keys.Length; i++)
            {
                t[keys[i]] = i;
                if (i < 100 || i % 500 == 0)
                {
                    Assert.InRange(weak ? t.Weak!.LongestWalk() : t.LongestWalk(), 0, KeyedHash.MaxChain);   // 0: 1.0 is in the array part
                }
            }

            Assert.True(weak ? t.Weak!.IsKeyed : t.IsKeyed);
            Assert.Equal(Enumerable.Range(0, keys.Length).Select(i => (double)i), keys.Select(k => t[k].AsNumber()));
            Assert.Equal(keys.Length, t.Count());
        }
    }

    // Each chain here is short enough when its keys are inserted. Taking over the last node of one, dead, for the first
    // key of the next would join them, and a lookup in the first would walk them all: thousands of nodes, without the
    // unlinking in Insert.
    [Fact]
    public void Chains_cannot_be_strung_together_through_dead_nodes()
    {
        const int size = 4096;
        var made = 0;
        LuaValue KeyAt(int main) => S(CollidingKeys.KnownSeed(1, main + (size * ++made))[0]);

        var t = new LuaTable(0, size);
        var head = 0;
        var free = size;   // free slots are handed out from the top
        t[KeyAt(head)] = 1;
        while (free > 64)
        {
            var last = KeyAt(head);   // the first key after the head ends up last
            t[last] = 1;
            for (var i = 0; i < 29; i++)
            {
                t[KeyAt(head)] = 1;
            }

            t[last] = LuaValue.Nil;
            head = free - 1;
            free -= 30;
            t[KeyAt(head)] = 1;
        }

        Assert.False(t.IsKeyed);
        Assert.InRange(t.LongestWalk(), 30, KeyedHash.MaxChain);
    }

    [Fact]
    public void A_keyed_table_agrees_with_a_model()
    {
        for (var seed = 0; seed < 100; seed++)
        {
            var random = new Random(seed);
            var t = new LuaTable();
            var model = new Dictionary<LuaValue, LuaValue>();
            LuaValue[] crafted = [.. CollidingKeys.KnownSeed(200, 1).Select(S), .. CollidingKeys.Doubles(100).Select(d => new LuaValue(d))];
            for (var i = 0; i < 4000; i++)
            {
                var key = random.Next(3) == 0 ? new LuaValue((double)random.Next(-5, 60)) : crafted[random.Next(crafted.Length)];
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

                Assert.Equal(model.TryGetValue(key, out var v) ? v : LuaValue.Nil, t[key]);
                if (i % 1000 == 999)
                {
                    Assert.Equal(model.Count, t.Count());
                    Assert.All(t, e => Assert.Equal(model[e.Key], e.Value));

                    // Clearing during a traversal visits every key once.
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
                }
            }

            Assert.True(t.IsKeyed);
        }
    }

    // The keyed hash differs between processes; the order must not.
    [Fact]
    public void Attacked_tables_have_the_same_order_in_every_process()
    {
        var a = OrderInAnotherProcess();
        var b = OrderInAnotherProcess();
        Assert.NotEqual(a[0], b[0]);   // the first line is the keyed hash of one input: a secret each process has
        Assert.True(a.Length > 1000);
        Assert.Equal(a[1..], b[1..]);
    }

    [Fact]
    public void An_attacked_string_table_is_in_insertion_order()
    {
        var keys = CollidingKeys.KnownSeed(1000, 1);
        var t = new LuaTable();
        for (var i = 0; i < keys.Length; i++)
        {
            t[S(keys[i])] = i;
        }

        // The first 33 keys were placed by the fixed hash; the rest follow in the order they came.
        Assert.Equal(Enumerable.Range(33, 967).Select(i => (double)i), t.Select(e => e.Value.AsNumber()).Skip(33));
    }

    [Fact]
    public void Colliding_first_keys_give_up_shapes_not_time()
    {
        var tree = new ShapeTree();
        var tables = CollidingKeys.KnownSeed(1000, 1).Select(k =>
        {
            var t = new LuaTable(tree);
            t[S(k)] = 1;
            return t;
        }).ToList();
        Assert.Equal(KeyedHash.MaxChain, tables.Count(t => t.IsShaped));
        Assert.All(tables, t => Assert.Equal(1, t.Single().Value.AsNumber()));
    }

    [Fact]
    public void Colliding_constants_give_up_sharing_not_time()
    {
        var cache = new StringCache(recentSize: 1);
        var owner = new object();
        foreach (var key in CollidingKeys.KnownSeed(1000, 1))
        {
            Assert.Equal(key, cache.Pin(key, owner).ToArray());
        }

        Assert.Equal(StringCache.MaxProbes, cache.PinnedCount);
        GC.KeepAlive(owner);
    }

    private static List<(object, double?)> Writes(Random random, int count) => [.. Enumerable.Range(0, count).Select(_ => (
        random.Next(4) switch
        {
            0 => (object)("k" + random.Next(300)),
            1 => random.Next(100) + 0.5,
            2 => (double)random.Next(-20, 200),
            _ => random.Next(2) == 0,
        },
        random.Next(5) < 2 ? (double?)null : random.Next(100)))];

    private static string[] OrderInAnotherProcess()
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!.Contains("dotnet") ? Environment.ProcessPath : "dotnet") { RedirectStandardOutput = true };
        info.ArgumentList.Add(typeof(Studies).Assembly.Location);
        info.ArgumentList.Add("order");
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
