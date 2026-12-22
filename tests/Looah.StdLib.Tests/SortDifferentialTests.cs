namespace Looah.StdLib.Tests;

/// <summary>
/// <c>sort</c>'s inline path for numbers and strings against the general one, a comparator that compares every pair
/// through <see cref="LuaCallContext.LessThan"/>, and against a Lua comparator doing the same with <c>&lt;</c>
/// (add-table-and-math-libraries D2, task 2.4): for 10,000 random arrays, the same order and the same error, and the
/// two comparators make the same number of comparisons. The test sees only the public API (host-ports R9, D-072).
/// </summary>
public sealed class SortDifferentialTests
{
    private enum Kind
    {
        Inline,
        General,
        Lua,
    }

    private sealed class Path
    {
        private long _comparisons;

        public Path(Kind kind)
        {
            Engine = new LuaEngine();
            Engine.Open(LuaLibraries.Base, LuaLibraries.Table);
            Sort = Engine.Globals[Engine.CreateString("table")].AsTable()[Engine.CreateString("sort")];
            if (kind == Kind.General)
            {
                Comparator = Engine.CreateFunction("lt", (ref LuaCallContext c) =>
                {
                    _comparisons++;
                    return c.Return(c.LessThan(c[0], c[1]));
                });
            }
            else if (kind == Kind.Lua)
            {
                var count = Engine.CreateFunction("count", (ref LuaCallContext c) =>
                {
                    _comparisons++;
                    return 0;
                });
                var chunk = (LuaLoadResult.Loaded)Engine.Load(
                    "local count = ... return function(a, b) count() return a < b end", "=cmp");
                Comparator = Engine.Call(chunk.Function, count);
            }
        }

        public LuaEngine Engine { get; }

        public LuaValue Sort { get; }

        public LuaValue Comparator { get; }

        // Sorts a copy of the values; returns the order, or the error, and the comparisons made.
        public (string Result, long Comparisons) Run(object[] values)
        {
            var t = Engine.CreateTable(values.Length, 0);
            for (var i = 0; i < values.Length; i++)
            {
                t[i + 1] = values[i] switch
                {
                    double d => d,
                    string s => Engine.CreateString(s),
                    _ => throw new InvalidOperationException(),
                };
            }

            _comparisons = 0;
            string result;
            try
            {
                if (Comparator.IsNil)
                {
                    Engine.Call(Sort, t);
                }
                else
                {
                    Engine.Call(Sort, t, Comparator);
                }

                result = string.Join(",", Enumerable.Range(1, values.Length).Select(i => Engine.ToText(t[i]).ToString()));
            }
            catch (LuaException e)
            {
                result = "error: " + Engine.ToText(e.Value);
            }

            return (result, _comparisons);
        }
    }

    [Fact]
    public void The_inline_and_general_paths_agree_on_10000_random_arrays()
    {
        var inline = new Path(Kind.Inline);
        var general = new Path(Kind.General);
        var lua = new Path(Kind.Lua);
        var random = new Random(20261222);
        var comparisons = 0L;
        for (var trial = 0; trial < 10_000; trial++)
        {
            var values = RandomArray(random, trial);
            var expected = general.Run(values);
            Assert.Equal(expected.Result, inline.Run(values).Result);
            Assert.Equal(expected, lua.Run(values));
            comparisons += expected.Comparisons;
        }

        Assert.True(comparisons > 0);
    }

    private static object[] RandomArray(Random random, int trial)
    {
        var length = trial % 10 == 0 ? random.Next(200, 1000) : random.Next(0, 64);
        var range = random.Next(1, 3) == 1 ? 8 : 100_000; // few distinct values, or many
        var values = new object[length];
        switch (trial % 4)
        {
            case 0:
            case 1:
                for (var i = 0; i < length; i++)
                {
                    values[i] = (double)random.Next(range) - range / 2.0;
                }

                break;
            case 2:
                for (var i = 0; i < length; i++)
                {
                    values[i] = "k" + random.Next(range).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                break;
            default:
                // Presorted, reversed or mostly equal numbers: the quicksort's awkward inputs.
                for (var i = 0; i < length; i++)
                {
                    values[i] = (trial / 4 % 3) switch
                    {
                        0 => (double)i,
                        1 => (double)(length - i),
                        _ => (double)(random.Next(10) == 0 ? i : 1),
                    };
                }

                break;
        }

        return values;
    }
}
