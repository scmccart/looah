namespace MiniVm.Tables.Tests;

/// <summary>Design D2: the semantics every layout must pass, whatever its speed.</summary>
public class TableSemanticsTests(ITestOutputHelper output)
{
    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Every_border_is_valid(TableLayout layout)
    {
        var lines = Support.Run(layout, Support.Read("tables", "borders")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(20, lines.Length);
        foreach (var line in lines) Assert.EndsWith("\ttrue", line);
    }

    /// <summary>
    /// The exact border is implementation-defined; how often each layout picks PUC-Rio 5.1's border is recorded,
    /// not required. The fixture comes from spikes/mini-vm/tools/puc-lua.ps1; without it, MoonSharp stands in.
    /// </summary>
    [Fact]
    public void Border_agreement_with_the_reference_is_reported()
    {
        var source = Support.Read("tables", "borders");
        var pucPath = Path.Combine(Support.Dir("tables"), "borders.puc");
        var (refName, reference) = File.Exists(pucPath)
            ? ("PUC-Rio 5.1.5", File.ReadAllText(pucPath).ReplaceLineEndings("\n"))
            : ("MoonSharp", Support.MoonSharp(source));
        var refLines = reference.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var layout in Support.Layouts)
        {
            var lines = Support.Run(layout, source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var same = lines.Zip(refLines).Count(p => p.First == p.Second);
            var diffs = string.Join(", ", lines.Zip(refLines).Where(p => p.First != p.Second).Select(p => $"{p.First.Split('\t')[0]} {p.First.Split('\t')[1]} vs {p.Second.Split('\t')[1]}"));
            output.WriteLine($"{layout}: {same}/{refLines.Length} borders equal to {refName}. {diffs}");
        }
    }

    [Theory]
    [InlineData("traversal", TableLayout.Dictionary)]
    [InlineData("traversal", TableLayout.Node)]
    [InlineData("traversal", TableLayout.Open)]
    [InlineData("metatables", TableLayout.Dictionary)]
    [InlineData("metatables", TableLayout.Node)]
    [InlineData("metatables", TableLayout.Open)]
    public void Script_output_matches_expected(string name, TableLayout layout)
    {
        var expected = Support.Expected("tables", name);
        Assert.NotNull(expected);
        Assert.Equal(expected, Support.Run(layout, Support.Read("tables", name)));
    }

    /// <summary>The expectations are independent of mini-vm: they must agree with MoonSharp (MINIVM_BLESS=1 writes missing ones).</summary>
    [Theory]
    [InlineData("traversal")]
    [InlineData("metatables")]
    public void Expected_output_matches_MoonSharp(string name)
    {
        var oracle = Support.MoonSharp(Support.Read("tables", name));
        var path = Path.Combine(Support.SourceDir("tables"), name + ".expected");
        if (Environment.GetEnvironmentVariable("MINIVM_BLESS") == "1" && !File.Exists(path)) File.WriteAllText(path, oracle);
        Assert.Equal(Support.Expected("tables", name), oracle);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Nil_and_NaN_keys_raise_and_read_as_nil(TableLayout layout)
    {
        var t = LuaTable.Create(layout);
        Assert.Equal("table index is nil", Assert.Throws<LuaException>(() => t.Set(Value.Nil, 1)).Message);
        Assert.Equal("table index is NaN", Assert.Throws<LuaException>(() => t.Set(double.NaN, 1)).Message);
        Assert.True(t.Get(Value.Nil).IsNil);
        Assert.True(t.Get(double.NaN).IsNil);
        Assert.Equal("error: table index is nil\n", Support.Run(layout, "local t = {} t[nil] = 1"));
        Assert.Equal("error: table index is NaN\n", Support.Run(layout, "local t = {} t[0/0] = 1"));
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Integer_valued_floats_and_negative_zero_share_a_slot(TableLayout layout)
    {
        var t = LuaTable.Create(layout);
        t.Set(3.0, "a");
        Assert.Equal("a", t.Get(3).ToString());
        t.Set(-0.0, "z");
        Assert.Equal("z", t.Get(0).ToString());
        t.Set(1e300, "huge");
        Assert.Equal("huge", t.Get(1e300).ToString());
        t.Set(0.5, "half");
        Assert.True(t.Get(1).IsNil);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Next_with_a_key_not_in_the_table_raises(TableLayout layout)
    {
        var t = LuaTable.Create(layout);
        t.Set("a", 1);
        Value k = "missing";
        Assert.Equal("invalid key to 'next'", Assert.Throws<LuaException>(() => t.Next(ref k, out _)).Message);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Traversal_survives_assigning_and_clearing_existing_keys(TableLayout layout)
    {
        var t = LuaTable.Create(layout);
        for (var i = 1; i <= 40; i++) t.Set(i, i);
        for (var i = 1; i <= 40; i++) t.Set("s" + i, i);
        var seen = new HashSet<string>();
        Value k = default;
        while (t.Next(ref k, out var v))
        {
            Assert.True(seen.Add(k.ToString()), $"key {k} seen twice");
            if (v.Number % 2 == 0) t.Set(k, Value.Nil);
            else t.Set(k, v.Number * 10);
        }

        Assert.Equal(80, seen.Count);
        var sum = 0.0;
        k = default;
        while (t.Next(ref k, out var v)) sum += v.Number;
        Assert.Equal(2 * 10 * 400, sum); // odd 1..39 sum to 400, times 10, for both halves
    }

    /// <summary>Random operations against a model dictionary: values, borders and traversal must agree throughout, across array/hash migration.</summary>
    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Random_operations_agree_with_a_model(TableLayout layout)
    {
        var rng = new Random(1234);
        for (var round = 0; round < 20; round++)
        {
            var t = LuaTable.Create(layout, rng.Next(0, 4), rng.Next(0, 4));
            var model = new Dictionary<Value, Value>();
            for (var op = 0; op < 2000; op++)
            {
                Value key = rng.Next(4) switch
                {
                    0 => (Value)("k" + rng.Next(60)),
                    1 => rng.Next(1, 200) + 0.5,
                    _ => rng.Next(1, 80),
                };
                if (rng.Next(3) == 0)
                {
                    t.Set(key, Value.Nil);
                    model.Remove(key);
                }
                else
                {
                    Value v = op;
                    t.Set(key, v);
                    model[key] = v;
                }

                if (op % 97 == 0) AssertAgrees(t, model);
            }

            AssertAgrees(t, model);
        }
    }

    private static void AssertAgrees(LuaTable t, Dictionary<Value, Value> model)
    {
        foreach (var (k, v) in model) Assert.Equal(v, t.Get(k));
        var n = t.Length;
        Assert.True(n == 0 ? t.Get(1).IsNil : !t.Get(n).IsNil && t.Get(n + 1).IsNil, $"#t = {n} is not a border");
        var seen = 0;
        Value key = default;
        while (t.Next(ref key, out var value))
        {
            Assert.Equal(model[key], value);
            seen++;
        }

        Assert.Equal(model.Count, seen);
    }
}
