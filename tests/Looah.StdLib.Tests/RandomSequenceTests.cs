using System.Globalization;

namespace Looah.StdLib.Tests;

/// <summary>
/// <c>math.random</c> draws exactly LuaJIT 2.1's sequence for a seed, and its unseeded sequence by default
/// (add-table-and-math-libraries D5, open questions 1 and 2). The fixture was recorded from LuaJIT by
/// <c>tools/record-luajit-random.sh</c> (testing R1).
/// </summary>
public sealed class RandomSequenceTests
{
    private const int Count = 1000;

    public static TheoryData<string> Seeds() => [.. Blocks().Keys];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Matches_LuaJIT(string seed)
    {
        var (values, ranges) = Blocks()[seed];
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Math);
        var setup = seed == "none" ? "" : $"math.randomseed({seed})\n";
        var output = lua.Run(setup + """
            for _ = 1, 1000 do print(string.format("%.17g", math.random())) end
            local ranges = "range"
            for _ = 1, 20 do ranges = ranges .. string.format(" %d", math.random(1, 100)) end
            for _ = 1, 20 do ranges = ranges .. string.format(" %d", math.random(7)) end
            for _ = 1, 20 do ranges = ranges .. string.format(" %d", math.random(-5, 5)) end
            print(ranges)
            """);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(values, lines[..Count]);
        Assert.Equal(ranges, lines[Count]);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void LuaRandom_matches_LuaJIT_directly(string seed)
    {
        var (values, _) = Blocks()[seed];
        var random = new LuaRandom(seed == "none" ? 0 : double.Parse(seed, CultureInfo.InvariantCulture));
        foreach (var expected in values)
        {
            Assert.Equal(double.Parse(expected, CultureInfo.InvariantCulture), random.NextDouble());
        }
    }

    [Fact]
    public void Default_engine_seed_is_LuaJITs_unseeded_state()
    {
        var (values, _) = Blocks()["none"];
        var engine = new LuaEngine();
        Assert.Equal(double.Parse(values[0], CultureInfo.InvariantCulture), engine.Random.NextDouble());
    }

    // seed label -> (1,000 values as %.17g, the "range ..." line)
    private static Dictionary<string, (string[] Values, string Ranges)> Blocks()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Random", "LuaJitRandom.txt"));
        var blocks = new Dictionary<string, (string[], string)>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Length; i += Count + 2)
        {
            Assert.StartsWith("seed ", lines[i], StringComparison.Ordinal);
            blocks[lines[i]["seed ".Length..]] = (lines[(i + 1)..(i + 1 + Count)], lines[i + 1 + Count]);
        }

        return blocks;
    }
}
