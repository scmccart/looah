using System.Text;
using Looah.Frontend.Compiling;
using Looah.Frontend.Ir;
using Looah.Frontend.Lexing;

namespace Looah.Frontend.Tests;

/// <summary>
/// Names and constants crafted to collide under a fixed hash cost the compiler no more than others (D-082, engine R4).
/// Counted, not timed. The bounds are far above what a good hash gives, since the hash differs in every process, and far
/// below the thousands the attack is for.
/// </summary>
public class HashFloodingTests
{
    private const int Count = 40_000;

    [Fact]
    public void Colliding_names_do_not_make_long_searches()
    {
        var names = CollidingKeys.Names(Count);
        Assert.Equal(Count, names.Distinct().Count());
        Assert.Single(names.Select(Fnv).Distinct());

        var table = new NameTable();
        foreach (var name in names)
        {
            table.Intern(Encoding.ASCII.GetBytes(name));
        }

        Assert.InRange(table.LongestProbe(), 1, 1000);
        Assert.Equal(TokenKind.While, table.Intern("while"u8).Kind);
        Assert.Equal((names[5], TokenKind.Name), table.Intern(Encoding.ASCII.GetBytes(names[5])));
    }

    [Theory]
    [InlineData("names")]
    [InlineData("fractions")]
    [InlineData("whole numbers")]
    public void Colliding_constants_have_different_hashes(string kind)
    {
        FuncState.ConstantKey[] keys = kind switch
        {
            "names" => [.. CollidingKeys.Names(Count).Select(n => FuncState.ConstantKey.ForString(Encoding.ASCII.GetBytes(n)))],
            "fractions" => [.. CollidingKeys.Fractions(Count).Select(FuncState.ConstantKey.ForNumber)],
            _ => [.. CollidingKeys.WholeNumbers(Count).Select(FuncState.ConstantKey.ForNumber)],
        };

        // As the compiler's dictionary has them: a bucket for every key, about, by the remainder.
        Assert.InRange(keys.GroupBy(k => (uint)k.GetHashCode() % Count).Max(g => g.Count()), 1, 100);
        Assert.Equal(FuncState.ConstantKey.ForNumber(0).GetHashCode(), FuncState.ConstantKey.ForNumber(-0.0).GetHashCode());
    }

    // The two builds hash differently, and nothing in the output may show it.
    [Fact]
    public void Both_builds_compile_colliding_names_and_constants_alike()
    {
        var names = CollidingKeys.Names(200);
        var source = new StringBuilder("local t = {}\n");
        for (var i = 0; i < names.Length; i++)
        {
            source.Append(System.Globalization.CultureInfo.InvariantCulture, $"{names[i]} = \"{names[^(i + 1)]}\" t.{names[i]} = {4503599627370496 + (i * 4294967297)}\n");
        }

        var listings = FrontendBuilds.All.Select(b => b.Describe(source.ToString())).ToArray();
        Assert.DoesNotContain("error: ", listings[0], StringComparison.Ordinal);
        Assert.Equal(listings[0], listings[1]);
    }

    private static uint Fnv(string name) => name.Aggregate(2166136261u, (h, c) => (h ^ c) * 16777619u);
}
