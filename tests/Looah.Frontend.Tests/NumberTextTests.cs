using System.Globalization;
using System.Text;

namespace Looah.Frontend.Tests;

/// <summary>
/// Number text against PUC-Rio 5.1.5 on both builds (pure-core R4): <c>tostring</c> of numbers and <c>tonumber</c> of
/// strings, recorded by tools/record-number-text.lua into Fixtures/NumberText (D-049).
/// </summary>
public class NumberTextTests
{
    [Theory, MemberData(nameof(FrontendBuilds.Names), MemberType = typeof(FrontendBuilds))]
    public void Every_recorded_number_formats_as_PUC_Rio_does(string build)
    {
        var format = FrontendBuilds.Get(build).Format;
        var failures = new List<string>();
        var count = 0;
        Span<byte> buffer = stackalloc byte[LuaNumber.MaxFormattedLength];
        foreach (var (input, expected, line) in Pairs("NumberFormat.txt"))
        {
            count++;
            var actual = Encoding.ASCII.GetString(buffer[..format(Parse(input), buffer)]);
            if (actual != expected)
            {
                failures.Add($"line {line}: {input} -> {actual}, expected {expected}");
            }
        }

        Assert.True(count >= 10_000, $"only {count} recorded values");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(30)));
    }

    [Theory, MemberData(nameof(FrontendBuilds.Names), MemberType = typeof(FrontendBuilds))]
    public void Every_recorded_string_converts_as_PUC_Rio_does(string build)
    {
        var parse = FrontendBuilds.Get(build).TryParseText;
        var failures = new List<string>();
        var rejected = 0;
        foreach (var (hex, recorded, line) in Pairs("ToNumber.txt"))
        {
            var expected = LuaJitBinary.TryGetValue(hex, out var luajit) ? luajit : recorded;
            var bytes = hex == "-" ? [] : Convert.FromHexString(hex);
            var ok = parse(bytes, out var value);
            rejected += ok ? 0 : 1;
            var matches = expected == "nil"
                ? !ok && value == 0
                : ok && (expected == "nan" ? double.IsNaN(value) : BitConverter.DoubleToInt64Bits(value) == BitConverter.DoubleToInt64Bits(Parse(expected)));
            if (!matches)
            {
                failures.Add($"line {line}: {ByteText.Escape(bytes)} -> {(ok ? value.ToString("R", CultureInfo.InvariantCulture) : "nil")}, expected {expected}");
            }
        }

        Assert.True(rejected > 1000, "the fixture should exercise rejection");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(30)));
    }

    [Theory, MemberData(nameof(FrontendBuilds.Names), MemberType = typeof(FrontendBuilds))]
    public void Formatting_ignores_the_culture(string build)
    {
        var format = FrontendBuilds.Get(build).Format;
        var text = TestThread.Run(
            () =>
            {
                Span<byte> buffer = stackalloc byte[LuaNumber.MaxFormattedLength];
                return Encoding.ASCII.GetString(buffer[..format(1.5e20, buffer)]) + " " + Encoding.ASCII.GetString(buffer[..format(0.5, buffer)]);
            },
            culture: new CultureInfo("de-DE"));
        Assert.Equal("1.5e+20 0.5", text);
    }

    // Binary numerals are LuaJIT 2.1's, through the scanner tonumber shares with its lexer (add-luajit-extensions D3), so
    // the fixture's one valid binary string follows LuaJIT, whose tonumber("0b1") is 1. Its other 0b strings are nil in
    // both. Binary text is covered by NumberTests and the recorded luajit/syntax/numbers.lua.
    private static readonly Dictionary<string, string> LuaJitBinary = new() { ["306231"] = "1" };

    // The fixtures' %.17g reads back exactly with .NET's correctly rounded parser.
    private static double Parse(string text) => text switch
    {
        "inf" => double.PositiveInfinity,
        "-inf" => double.NegativeInfinity,
        _ => double.Parse(text, CultureInfo.InvariantCulture),
    };

    private static IEnumerable<(string Left, string Right, int Line)> Pairs(string name)
    {
        var line = 0;
        foreach (var text in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "NumberText", name)))
        {
            line++;
            var tab = text.IndexOf('\t', StringComparison.Ordinal);
            yield return (text[..tab], text[(tab + 1)..], line);
        }
    }
}
