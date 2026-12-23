using System.Globalization;
using System.Text;

namespace Looah.Runtime.Tests;

/// <summary>Builds tables with shapes on or off; every table test runs both ways (add-tables task 2.2).</summary>
internal static class Tables
{
    public static TheoryData<bool> Shapes => [true, false];

    public static LuaTable New(bool shapes, int arrayCount = 0, int recordCount = 0) =>
        new(shapes ? new ShapeTree() : null, arrayCount, recordCount);

    public static LuaValue S(string s) => LuaString.FromString(s);

    /// <summary>A metatable whose <c>__mode</c> is <paramref name="mode"/>.</summary>
    public static LuaTable Mode(string mode)
    {
        var mt = new LuaTable();
        mt[S("__mode")] = S(mode);
        return mt;
    }

    /// <summary>A constructor such as <c>{1, 2, nil, 4}</c>: presized, then every item stored, nils included.</summary>
    public static LuaTable List(bool shapes, params LuaValue[] items)
    {
        var t = New(shapes, items.Length);
        for (var i = 0; i < items.Length; i++)
        {
            t[i + 1] = items[i];
        }

        return t;
    }

    public static bool IsBorder(LuaTable t, int n) => n == 0 ? t[1].IsNil : !t[n].IsNil && t[n + 1].IsNil;
}

/// <summary>The lua-tables spec: keys, removal, length, traversal and host access.</summary>
public class TableTests
{
    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Nil_and_NaN_keys_raise_on_write_and_read_as_nil(bool shapes)
    {
        var t = Tables.New(shapes);
        Assert.Equal("table index is nil", Assert.Throws<LuaException>(() => t.RawSet(LuaValue.Nil, 1)).Message);
        Assert.Equal("table index is NaN", Assert.Throws<LuaException>(() => t.RawSet(double.NaN, 1)).Message);
        Assert.True(t.RawGet(LuaValue.Nil).IsNil);
        Assert.True(t.RawGet(double.NaN).IsNil);
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Integer_valued_floats_and_negative_zero_share_a_slot(bool shapes)
    {
        var t = Tables.New(shapes);
        t[3.0] = S("three");
        t[-0.0] = S("zero");
        Assert.Equal(S("three"), t[3]);
        Assert.Equal(S("zero"), t[0]);
        t[0] = S("again");
        var count = 0;
        foreach (var _ in t)
        {
            count++;
        }

        Assert.Equal(2, count);
        Assert.Equal(S("again"), t[-0.0]);
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Storing_nil_removes_an_entry(bool shapes)
    {
        var t = Tables.New(shapes);
        t[S("a")] = 1;
        t[S("b")] = 2;
        t[1] = 3;
        t[true] = 4;
        t[S("a")] = LuaValue.Nil;
        t[1] = LuaValue.Nil;
        t[true] = LuaValue.Nil;
        Assert.True(t[S("a")].IsNil);
        var keys = t.Select(e => e.Key.ToString()).ToList();
        Assert.Equal(["b"], keys);
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void A_sequence_has_its_length(bool shapes)
    {
        var t = Tables.New(shapes);
        for (var i = 1; i <= 1000; i++)
        {
            t[i] = i;
        }

        Assert.Equal(1000, t.Length);
        Assert.Equal(0, Tables.New(shapes).Length);
    }

    public static TheoryData<string, bool> BorderCases()
    {
        var data = new TheoryData<string, bool>();
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Tables", "borders.puc")))
        {
            data.Add(line.Split('\t')[0], true);
            data.Add(line.Split('\t')[0], false);
        }

        return data;
    }

    // Each case of Fixtures/Tables/borders.lua, built by the same raw operations the Lua code performs.
    [Theory, MemberData(nameof(BorderCases))]
    public void Borders_match_PUC_Rio(string name, bool shapes)
    {
        var expected = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Tables", "borders.puc"))
            .Select(l => l.Split('\t')).Single(f => f[0] == name)[1];
        var t = BuildBorderCase(name, shapes);
        Assert.Equal(int.Parse(expected, CultureInfo.InvariantCulture), t.Length);
        Assert.True(Tables.IsBorder(t, t.Length));
    }

    private static LuaTable BuildBorderCase(string name, bool shapes)
    {
        var nil = LuaValue.Nil;
        LuaTable t;
        switch (name)
        {
            case "empty": return Tables.New(shapes);
            case "seq5": return Tables.List(shapes, 1, 2, 3, 4, 5);
            case "ctor_hole": return Tables.List(shapes, 1, 2, nil, 4);
            case "ctor_trailing_nil": return Tables.List(shapes, 1, 2, 3, nil);
            case "ctor_first_nil": return Tables.List(shapes, nil, 2, 3);
            case "fill10":
            case "fill10_pop":
            case "fill10_hole5":
                t = Tables.New(shapes);
                for (var i = 1; i <= 10; i++)
                {
                    t[i] = i;
                }

                if (name != "fill10")
                {
                    t[10] = nil;
                }

                if (name == "fill10_hole5")
                {
                    t[5] = nil;
                }

                return t;
            case "sparse124":
                t = Tables.New(shapes);
                t[1] = 1;
                t[2] = 2;
                t[4] = 4;
                return t;
            case "cleared8":
                t = Tables.New(shapes);
                for (var i = 1; i <= 8; i++)
                {
                    t[i] = i;
                }

                for (var i = 1; i <= 8; i++)
                {
                    t[i] = nil;
                }

                return t;
            case "reverse10":
                t = Tables.New(shapes);
                for (var i = 10; i >= 1; i--)
                {
                    t[i] = i;
                }

                return t;
            case "fill1352":
                t = Tables.New(shapes);
                t[1] = 1;
                t[3] = 3;
                t[5] = 5;
                t[2] = 2;
                return t;
            case "mixed_hole3":
                t = Tables.New(shapes, 0, 1);
                t[S("n")] = 1;
                for (var i = 1; i <= 6; i++)
                {
                    t[i] = i;
                }

                t[3] = nil;
                return t;
            case "odd_cleared100":
                t = Tables.New(shapes);
                for (var i = 1; i <= 100; i++)
                {
                    t[i] = i;
                }

                for (var i = 1; i <= 100; i += 2)
                {
                    t[i] = nil;
                }

                return t;
            case "gap4":
            case "gap_filled":
                t = Tables.List(shapes, 1, 2, 3);
                t[5] = 5;
                if (name == "gap_filled")
                {
                    t[4] = 4;
                }

                return t;
            case "only2":
                t = Tables.New(shapes);
                t[2] = 2;
                return t;
            case "hole33_of64":
                t = Tables.New(shapes);
                for (var i = 1; i <= 64; i++)
                {
                    t[i] = i;
                }

                t[33] = nil;
                return t;
            case "evens40":
                t = Tables.New(shapes);
                for (var i = 1; i <= 20; i++)
                {
                    t[i * 2] = i;
                }

                return t;
            case "big_tail_cleared":
                t = Tables.New(shapes);
                for (var i = 1; i <= 1000; i++)
                {
                    t[i] = i;
                }

                t[1000] = nil;
                t[999] = nil;
                t[500] = nil;
                return t;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Clearing_during_traversal_visits_every_key_once_and_empties_the_table(bool shapes)
    {
        var t = Tables.New(shapes);
        for (var i = 1; i <= 50; i++)
        {
            t[S("k" + i)] = i;
        }

        for (var i = 1; i <= 20; i++)
        {
            t[i] = i;
        }

        var seen = new HashSet<LuaValue>();
        var key = LuaValue.Nil;
        while (t.Next(ref key, out _))
        {
            Assert.True(seen.Add(key));
            t[key] = LuaValue.Nil;
        }

        Assert.Equal(70, seen.Count);
        key = LuaValue.Nil;
        Assert.False(t.Next(ref key, out _));
        Assert.True(key.IsNil);
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Next_from_a_key_never_in_the_table_raises(bool shapes)
    {
        var t = Tables.New(shapes);
        t[S("a")] = 1;
        t[1] = 2;
        foreach (var key in new LuaValue[] { S("b"), 2.5, true, new LuaTable() })
        {
            var k = key;
            Assert.Equal("invalid key to 'next'", Assert.Throws<LuaException>(() => t.Next(ref k, out _)).Message);
        }
    }

    // traversal.lua's lines that need no library functions, against the PUC-Rio output beside it.
    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Traversal_script_matches_PUC_Rio(bool shapes)
    {
        var expected = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Tables", "traversal.puc"))
            .ToDictionary(l => l.Split('\t')[0], l => l);
        var output = new List<string>();

        var t = Tables.New(shapes);
        for (var i = 1; i <= 50; i++)
        {
            t[S("k" + i)] = i;
        }

        for (var i = 1; i <= 20; i++)
        {
            t[i] = i;
        }

        int count = 0, sum = 0;
        foreach (var (k, v) in t.ToList())
        {
            t[k] = v.AsNumber() * 2;
            count++;
        }

        foreach (var (_, v) in t)
        {
            sum += (int)v.AsNumber();
        }

        output.Add($"assign\t{count}\t{sum}");

        int cleared = 0, left = 0;
        var key = LuaValue.Nil;
        while (t.Next(ref key, out var value))
        {
            if (value.AsNumber() % 4 == 0)
            {
                t[key] = LuaValue.Nil;
                cleared++;
            }
        }

        foreach (var _ in t)
        {
            left++;
        }

        output.Add($"clear\t{cleared}\t{left}");

        var f = Tables.New(shapes);
        f[1.0] = S("a");
        f[2] = S("b");
        output.Add($"float\t{f[1]}\t{f[2.0]}\t{f.Length}");
        f[Math.Pow(2, 53)] = S("big");
        output.Add($"big\t{f[Math.Pow(2, 53)]}");
        f[0.5] = S("half");
        output.Add($"half\t{f[0.5]}\t{f[1.0 / 2]}");
        f[0] = S("zero");
        output.Add($"negzero\t{f[-0.0]}");
        var nz = Tables.New(shapes);
        nz[-0.0] = 1;
        output.Add($"negzero_key\t{nz.Count()}\t{nz[0]}");

        var m = Tables.New(shapes);
        for (var i = 1; i <= 1000; i++)
        {
            m[i] = i;
        }

        for (var i = 1; i <= 1000; i++)
        {
            m[i] = LuaValue.Nil;
        }

        for (var i = 1; i <= 10; i++)
        {
            m[S("s" + i)] = i;
        }

        for (var i = 1; i <= 500; i++)
        {
            m[i * 3] = i;
        }

        int c1 = 0, s1 = 0, s2 = 0;
        foreach (var (_, v) in m)
        {
            c1++;
            s1 += (int)v.AsNumber();
        }

        for (var i = 1; i <= 1500; i++)
        {
            if (!m[i].IsNil)
            {
                s2 += (int)m[i].AsNumber();
            }
        }

        output.Add($"migrate\t{c1}\t{s1}");
        output.Add($"migrate_lookup\t{s2}");

        var b = Tables.New(shapes);
        var tk = new LuaTable();
        var fk = new LuaUserdata(new object());
        b[true] = 1;
        b[false] = 2;
        b[tk] = 3;
        b[fk] = 4;
        output.Add($"keys\t{b[true]}\t{b[false]}\t{b[tk]}\t{b[fk]}\t{b[new LuaTable()]}");
        b[tk] = LuaValue.Nil;
        output.Add($"keys_left\t{b.Count()}");

        var grow = Tables.New(shapes);
        for (var i = 1; i <= 300; i++)
        {
            grow[S("g" + i)] = i;
        }

        for (var i = 1; i <= 300; i++)
        {
            if (i % 3 != 0)
            {
                grow[S("g" + i)] = LuaValue.Nil;
            }
        }

        for (var i = 301; i <= 400; i++)
        {
            grow[S("g" + i)] = i;
        }

        int c3 = 0, s4 = 0;
        foreach (var (_, v) in grow)
        {
            c3++;
            s4 += (int)v.AsNumber();
        }

        output.Add($"churn\t{c3}\t{s4}");

        foreach (var line in output)
        {
            Assert.Equal(expected[line.Split('\t')[0]], line);
        }
    }

    // Recorded once from looah, not PUC-Rio: the order isn't specified and depends on the hash (design non-goals). The
    // test checks only that number, string and boolean keys traverse in this order in every process. Shapes are off,
    // since a shaped table's string keys traverse in insertion order.
    [Fact]
    public void Traversal_order_is_the_same_in_every_run()
    {
        var t = new LuaTable();
        foreach (var name in new[] { "alpha", "beta", "gamma", "delta", "epsilon" })
        {
            t[S(name)] = 1;
        }

        t[2.5] = 1;
        t[100] = 1;
        t[-7] = 1;
        t[true] = 1;
        t[1] = 1;
        var order = string.Join(" ", t.Select(e => e.Key.ToString()));
        Assert.Equal(ExpectedOrder, order);
    }

    // Recorded again for the string hash's last multiply (D-082).
    private const string ExpectedOrder = "true -7 epsilon beta delta 100 alpha 1 gamma 2.5";

    [Fact]
    public void A_presized_array_fills_without_allocating()
    {
        Fill(new LuaTable(1000, 0));
        var t = new LuaTable(1000, 0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Fill(t);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1000, t.Length);

        static void Fill(LuaTable t)
        {
            for (var i = 1; i <= 1000; i++)
            {
                t[i] = i;
            }
        }
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Enumerating_and_reading_do_not_allocate(bool shapes)
    {
        var t = Tables.New(shapes, 16, 16);
        var keys = Enumerable.Range(0, 16).Select(i => LuaString.FromString("k" + i)).ToArray();
        for (var i = 0; i < 16; i++)
        {
            t[i + 1] = i;
            t[keys[i]] = i;
        }

        Sum(t, keys);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var total = Sum(t, keys);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(total > 0);
        Assert.Equal(shapes, t.IsShaped);

        static double Sum(LuaTable t, LuaString[] keys)
        {
            double sum = 0;
            foreach (var (_, v) in t)
            {
                sum += v.AsNumber();
            }

            foreach (var k in keys)
            {
                sum += t.RawGet(k).AsNumber() + t.Length;
            }

            var key = LuaValue.Nil;
            while (t.Next(ref key, out var value))
            {
                sum += value.AsNumber();
            }

            return sum;
        }
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Presizing_keeps_entries_and_rejects_negative_sizes(bool shapes)
    {
        var t = Tables.New(shapes);
        t[1] = 1;
        t[S("a")] = 2;
        t.Presize(100, 10);
        Assert.Equal(1, t[1].AsNumber());
        Assert.Equal(2, t[S("a")].AsNumber());
        t[S("b")] = 3;
        Assert.Equal(shapes, t.IsShaped);
        Assert.Equal(3, t[S("b")].AsNumber());

        t.Metatable = Mode("k");
        t.Presize(200, 20);
        Assert.Equal(1, t[1].AsNumber());
        Assert.Equal(3, t.Count());
        Assert.Throws<ArgumentOutOfRangeException>(() => t.Presize(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuaTable(0, -1));
    }

    public static TheoryData<int, bool> ModelRuns()
    {
        var data = new TheoryData<int, bool>();
        foreach (var seed in new[] { 1234, 99, 20261221 })
        {
            data.Add(seed, true);
            data.Add(seed, false);
        }

        return data;
    }

    /// <summary>Random operations against a dictionary: values, borders and traversal agree across every resize.</summary>
    [Theory, MemberData(nameof(ModelRuns))]
    public void Random_operations_agree_with_a_model(int seed, bool shapes)
    {
        var random = new Random(seed);
        var objects = Enumerable.Range(0, 8).Select(_ => (LuaValue)new LuaTable()).ToArray();
        for (var round = 0; round < 20; round++)
        {
            var t = Tables.New(shapes, random.Next(0, 4), random.Next(0, 4));
            var model = new Dictionary<LuaValue, LuaValue>();
            for (var op = 0; op < 2000; op++)
            {
                LuaValue key = random.Next(6) switch
                {
                    0 => S("k" + random.Next(60)),
                    1 => random.Next(1, 200) + 0.5,
                    2 => random.Next(2) == 0,
                    3 => objects[random.Next(objects.Length)],
                    _ => random.Next(1, 80),
                };
                if (random.Next(3) == 0)
                {
                    t[key] = LuaValue.Nil;
                    model.Remove(key);
                }
                else
                {
                    t[key] = op;
                    model[key] = op;
                }

                if (op % 97 == 0)
                {
                    AssertAgrees(t, model);
                }
            }

            AssertAgrees(t, model);
        }
    }

    private static void AssertAgrees(LuaTable t, Dictionary<LuaValue, LuaValue> model)
    {
        foreach (var (k, v) in model)
        {
            Assert.Equal(v, t[k]);
        }

        var n = t.Length;
        Assert.True(Tables.IsBorder(t, n), $"#t = {n} is not a border");
        var seen = 0;
        var key = LuaValue.Nil;
        while (t.Next(ref key, out var value))
        {
            Assert.Equal(model[key], value);
            seen++;
        }

        Assert.Equal(model.Count, seen);
        Assert.Equal(model.Count, t.Count());
    }

    // Clear (add-luajit-extensions 3.2, design D4): every entry goes, the storage stays, so refilling allocates nothing.
    [Fact]
    public void Clearing_a_shaped_table_returns_it_to_the_empty_shape_and_keeps_its_slots()
    {
        var tree = new ShapeTree();
        var t = new LuaTable(tree);
        var keys = Enumerable.Range(0, 8).Select(i => LuaString.FromString("k" + i)).ToArray();
        Fill(t, keys);
        Assert.True(t.IsShaped);
        t.Clear();
        Assert.True(t.IsShaped);
        Assert.Same(tree.Root, t.Shape);
        AssertEmpty(t);

        Fill(t, keys); // the shapes on the way exist now
        t.Clear();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Fill(t, keys);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(7, t[keys[7]].AsNumber());

        static void Fill(LuaTable t, LuaString[] keys)
        {
            for (var i = 0; i < keys.Length; i++)
            {
                t[keys[i]] = i;
            }
        }
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Clearing_an_array_keeps_its_array_part(bool shapes)
    {
        var t = Tables.New(shapes);
        Fill(t);
        Assert.Equal(1000, t.Length);
        t.Clear();
        AssertEmpty(t);
        Assert.Equal(0, t.Length);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Fill(t);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1000, t.Length);

        static void Fill(LuaTable t)
        {
            for (var i = 1; i <= 1000; i++)
            {
                t[i] = i;
            }
        }
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Clearing_a_hash_part_removes_every_key_and_keeps_its_nodes(bool shapes)
    {
        var t = Tables.New(shapes);
        var objects = Enumerable.Range(0, 50).Select(_ => new LuaTable()).ToArray();
        Fill(t, objects);
        Assert.False(t.IsShaped);
        t.Clear();
        AssertEmpty(t);
        foreach (var o in objects)
        {
            Assert.True(t[o].IsNil);
        }

        Assert.True(t[2.5].IsNil);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Fill(t, objects);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(150, t.Count());

        static void Fill(LuaTable t, LuaTable[] objects)
        {
            for (var i = 0; i < objects.Length; i++)
            {
                t[objects[i]] = i;
                t[i + 0.5] = i;
                t[-i - 1] = i;
            }
        }
    }

    [Theory, MemberData(nameof(Tables.Shapes), MemberType = typeof(Tables))]
    public void Clearing_keeps_the_metatable_and_drops_the_metamethod_cache(bool shapes)
    {
        var mt = Tables.New(shapes);
        var handler = new LuaTable();
        mt[S("__index")] = handler;
        var meta = new LuaTable();
        mt.Metatable = meta;
        Assert.Same(handler, mt.GetMetamethod(MetaMethod.Index).AsTable());
        Assert.NotEqual(0u, mt.CachedMetamethods);

        mt.Clear();
        Assert.Equal(0u, mt.CachedMetamethods);
        Assert.True(mt.GetMetamethod(MetaMethod.Index).IsNil);
        Assert.Same(meta, mt.Metatable);
        mt[S("__index")] = 5;
        Assert.Equal(5, mt.GetMetamethod(MetaMethod.Index).AsNumber());
    }

    [Theory]
    [InlineData("k")]
    [InlineData("v")]
    [InlineData("kv")]
    public void Clearing_a_weak_table_leaves_it_weak_and_empty(string mode)
    {
        var t = new LuaTable { Metatable = Mode(mode) };
        var objects = Enumerable.Range(0, 20).Select(_ => new LuaTable()).ToArray();
        for (var i = 0; i < objects.Length; i++)
        {
            t[objects[i]] = objects[(i + 1) % objects.Length];
            t[i + 1] = objects[i];
            t[S("s" + i)] = i;
        }

        t.Clear();
        Assert.True(t.IsWeak);
        AssertEmpty(t);
        Assert.True(t[objects[0]].IsNil);
        Assert.True(t[1].IsNil);

        t[objects[0]] = objects[1];
        t[S("again")] = 1;
        Assert.Same(objects[1], t[objects[0]].AsTable());
        Assert.Equal(2, t.Count());
        GC.KeepAlive(objects);
    }

    [Fact]
    public void Clearing_an_empty_table_is_harmless()
    {
        var t = new LuaTable();
        t.Clear();
        t.Clear();
        AssertEmpty(t);
        t[1] = 1;
        Assert.Equal(1, t.Length);
    }

    private static void AssertEmpty(LuaTable t)
    {
        var key = LuaValue.Nil;
        Assert.False(t.Next(ref key, out _));
        Assert.Empty(t);
    }

    [Fact]
    public void Tables_text_is_their_type_and_identity() =>
        Assert.StartsWith("table: 0x", new LuaTable().ToString());

    [Fact]
    public void Host_code_reads_text_keys()
    {
        var t = new LuaTable();
        t[LuaString.FromString("name")] = LuaString.FromString("value");
        Assert.Equal("value", t.RawGet(LuaString.FromString("name")).ToString());
        Assert.Equal("value", Encoding.UTF8.GetString(t[S("name")].AsString().AsSpan()));
    }
}
