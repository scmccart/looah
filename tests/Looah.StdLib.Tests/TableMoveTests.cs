namespace Looah.StdLib.Tests;

/// <summary>
/// <c>table.move</c> over ranges with far more positions than the tables have entries (D-076, engine R4): the same result
/// as copying element by element, without the loop, which no count hook could stop. What ordinary ranges do is recorded
/// in <c>tests/conformance/luajit/move.lua</c>. Nothing here is timed: an unbounded loop shows as a test that never ends.
/// </summary>
public sealed class TableMoveTests
{
    /// <summary>Random moves over sparse tables equal the plain loop, in the same table and another.</summary>
    [Fact]
    public void Equals_an_element_by_element_copy()
    {
        var random = new Random(20261222);
        var lua = new Lua();
        var move = lua.Engine.Globals[lua.Engine.CreateString("table")].AsTable()[lua.Engine.CreateString("move")];

        // Around 0, both ends of the 32-bit keys, and the last positions that adding 1 still changes.
        double[] bases = [0, 0, 0, 0, 0, int.MinValue, int.MaxValue, -9007199254740000, 9007199254736000];
        double[] fractions = [0, 0, 0, 0.5, -0.5, 0.25, 0.9];
        double Position(int spread) =>
            bases[random.Next(bases.Length)] + random.Next(-spread, spread + 1) + fractions[random.Next(fractions.Length)];

        for (var round = 0; round < 20_000; round++)
        {
            var span = random.Next(4) == 0 ? random.Next(3 * TableLibrary.MaxIdleSteps) : random.Next(12);
            var f = Position(20);
            var e = f + span + fractions[random.Next(fractions.Length)];
            var t = random.Next(3) == 0 ? Position(20) : f + random.Next(-span - 2, span + 3) + fractions[random.Next(fractions.Length)];
            var same = random.Next(2) == 0;

            // Entries where the move reads and writes, and one at the key that every position out of range has.
            var source = new Dictionary<int, double>();
            var target = same ? source : [];
            void Add(Dictionary<int, double> entries, double near)
            {
                for (var n = random.Next(10); n > 0; n--)
                {
                    entries[ToKey(near + random.Next(-3, span + 4))] = random.Next(1, 1000);
                }

                if (random.Next(3) == 0)
                {
                    entries[int.MinValue] = random.Next(1, 1000);
                }
            }

            Add(source, f);
            Add(target, t);
            var a1 = Table(lua.Engine, source);
            var a2 = same ? a1 : Table(lua.Engine, target);
            Assert.Equal(new LuaValue(a2), lua.Engine.Call(move, a1, f, e, t, a2));
            CopyOneByOne(source, f, e, t, target);

            var what = FormattableString.Invariant($"round {round}: move({f:R}, {e:R}, {t:R}), {(same ? "same table" : "two tables")}");
            Assert.True(Text(target) == Text(a2), $"{what}\nexpected {Text(target)}\nactual   {Text(a2)}");
            Assert.True(Text(source) == Text(a1), what);
        }
    }

    [Theory]
    // The infinite and 2^32-wide ranges of the spec, into another table and the same one, up and down. A nil in the
    // source clears the target's entry.
    [InlineData("move({ 1, 2, 3, x = 4 }, 1, 1/0, 1, { 9, 9, 9, 9, [0] = 8, [100] = 9, y = 5 })", "{0=8 1=1 2=2 3=3 y=5}")]
    [InlineData("move({ 1, 2, [1000000] = 3 }, 1, 1/0, 1)", "{1=1 2=2 1000000=3}")]
    [InlineData("move({ 1, 2, 3 }, 2, 1/0, 1)", "{1=2 2=3}")]
    [InlineData("move({ 1, 2, 3 }, 1, 1/0, 3)", "{1=1 2=2 3=1 4=2 5=3}")]
    [InlineData("move({ 1, 2, 3, [-7] = 4, [3000] = 5 }, -2^31, 2^31, 5, { [4] = 6, [5] = 7, [2000000] = 8, [-9] = 9 })", "{-9=9 4=6 2147483646=4}")]
    [InlineData("move({ 1, 2 }, 1, 2^31, 2, { 7, 8, 9, [50] = 1 })", "{1=7 2=1 3=2}")]
    [InlineData("move({ 1, 2 }, -1/0, 1/0, 1, { 7 })", "{1=7}")]
    [InlineData("move({ 1, 2 }, 1/0, 1/0, 1, { 7 })", "{1=7}")]
    [InlineData("move({ 1, 2 }, 1, 1/0, 1/0, { 7 })", "{1=7}")]
    [InlineData("move({ 1, 2 }, 1, 1/0, -1/0, { 7 })", "{1=7}")]
    [InlineData("move({ 1, 2 }, 1, 1/0, 0/0, { 7 })", "{1=7}")]
    [InlineData("move({ 1, 2 }, 1, 1/0, 0/0)", "{-2147483648=1 1=1 2=2}")]
    // Positions that adding 1 doesn't change, however small the range is.
    [InlineData("move({}, 2^53, 2^53 + 2, 1, {})", "{}")]
    [InlineData("move({ 1 }, 2^53, 2^53 + 2, 1, { 7, 8 })", "{2=8}")]
    [InlineData("move({ 1 }, 2^53, 2^53 + 2, 2^53 + 1)", "{1=1}")]
    [InlineData("move({ 1 }, 1e300, 1e300, 1, { 7, [0] = 8 })", "{1=7}")]   // 1e300 + (1 - 1e300) is 0
    [InlineData("move({ 1 }, -1e300, 1e300, 1, { 7 })", "{1=7}")]
    public void A_range_far_larger_than_the_tables_returns(string call, string expected)
    {
        var lua = new Lua();
        Assert.Equal(expected, Text(lua.Engine.Call(lua.Compile("local move = table.move return " + call)).AsTable()));
    }

    /// <summary>One entry at the key of every position out of range can't be copied to more entries than a cap.</summary>
    [Fact]
    public void Repeating_one_entry_past_the_cap_is_an_error()
    {
        var lua = new Lua();
        Assert.Equal("false\ttable overflow\tnil\n3\t3\n", lua.Run("""
            local t, u = { [-2^31] = 3 }, {}
            local ok, e = pcall(table.move, t, 2^31, 2^32, 1, u)
            print(ok, e, next(u))
            table.move(t, 2^31, 2^31 + 999, 1, u)
            print(u[1], u[1000])
            """));
    }

    // Copies ordinary and nil-heavy ranges alike without allocating (testing R5): only a switch to the entries may.
    [Fact]
    public void A_range_with_fewer_nils_than_the_limit_allocates_nothing()
    {
        new Lua().AssertWarmLoopAllocatesNothing("""
            local t, u = {}, {}
            for i = 1, 5000 do t[i] = i u[i] = 0 end
            for i = 1, 1000 do t[i * 3] = nil end
            return function() table.move(t, 1, 5000, 1, u) table.move(u, 1, 4999, 1, u) end
            """);
    }

    private static int ToKey(double d) => d is > -2147483649.0 and < 2147483648.0 ? (int)d : int.MinValue;

    // LuaJIT's loop.
    private static void CopyOneByOne(Dictionary<int, double> a1, double f, double e, double t, Dictionary<int, double> a2)
    {
        var d = t - f;
        if (t > e || t <= f || a1 != a2)
        {
            for (var i = f; i <= e; i++)
            {
                Copy(i);
            }
        }
        else
        {
            for (var i = e; i >= f; i--)
            {
                Copy(i);
            }
        }

        void Copy(double i)
        {
            if (a1.TryGetValue(ToKey(i), out var value))
            {
                a2[ToKey(i + d)] = value;
            }
            else
            {
                a2.Remove(ToKey(i + d));
            }
        }
    }

    private static LuaTable Table(LuaEngine engine, Dictionary<int, double> entries)
    {
        var table = engine.CreateTable();
        foreach (var (key, value) in entries)
        {
            table[key] = value;
        }

        return table;
    }

    private static string Text(Dictionary<int, double> entries) =>
        "{" + string.Join(' ', entries.OrderBy(entry => entry.Key).Select(entry => $"{entry.Key}={entry.Value}")) + "}";

    private static string Text(LuaTable table) =>
        "{" + string.Join(' ', table
            .OrderBy(entry => entry.Key.IsNumber ? 0 : 1).ThenBy(entry => entry.Key.IsNumber ? entry.Key.AsNumber() : 0)
            .Select(entry => $"{entry.Key}={entry.Value}")) + "}";
}
