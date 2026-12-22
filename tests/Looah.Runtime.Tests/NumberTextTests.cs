using System.Globalization;
using System.Text;

namespace Looah.Runtime.Tests;

internal static class Fixtures
{
    public static IEnumerable<(string Left, string Right, int Line)> Pairs(string name)
    {
        var line = 0;
        foreach (var text in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)))
        {
            line++;
            var tab = text.IndexOf('\t', StringComparison.Ordinal);
            yield return (text[..tab], text[(tab + 1)..], line);
        }
    }
}

/// <summary>Numbers as text, against tostring in PUC-Rio 5.1.5 (Fixtures/NumberFormat.txt, tools/record-number-text.lua).</summary>
public class NumberFormatTests
{
    [Fact]
    public void Every_recorded_number_formats_as_PUC_Rio_does()
    {
        var failures = new List<string>();
        var count = 0;
        foreach (var (input, expected, line) in Fixtures.Pairs("NumberFormat.txt"))
        {
            count++;
            var value = input switch
            {
                "inf" => double.PositiveInfinity,
                "-inf" => double.NegativeInfinity,
                _ => double.Parse(input, CultureInfo.InvariantCulture),
            };
            var actual = NumberFormatter.ToString(value);
            if (actual != expected)
            {
                failures.Add($"line {line}: {input} -> {actual}, expected {expected}");
            }
        }

        Assert.True(count >= 10_000, $"only {count} recorded values");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(30)));
    }

    [Theory]
    [InlineData(1e14, "1e+14")]
    [InlineData(1e15, "1e+15")]
    [InlineData(0.1, "0.1")]
    [InlineData(1.0 / 3, "0.33333333333333")]
    [InlineData(9007199254740992.0, "9.007199254741e+15")]
    [InlineData(1e100, "1e+100")]
    [InlineData(double.PositiveInfinity, "inf")]
    [InlineData(double.NegativeInfinity, "-inf")]
    [InlineData(-0.0, "-0")]
    [InlineData(99999999999999.5, "1e+14")]
    [InlineData(1e-5, "1e-05")]
    [InlineData(0.0001, "0.0001")]
    public void Spec_examples(double value, string expected)
    {
        Assert.Equal(expected, NumberFormatter.ToString(value));
        Assert.Equal(expected, new LuaValue(value).ToString());
    }

    [Fact]
    public void Every_NaN_is_nan_whatever_its_sign()
    {
        Assert.Equal("nan", NumberFormatter.ToString(double.NaN));
        Assert.Equal("nan", NumberFormatter.ToString(BitConverter.UInt64BitsToDouble(0xFFF8_0000_0000_0000UL)));
        Assert.Equal("nan", NumberFormatter.ToString(-double.NaN));
    }

    [Fact]
    public void Formatting_ignores_the_culture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("0.5", NumberFormatter.ToString(0.5));
            Assert.Equal("1.5e+20", NumberFormatter.ToString(1.5e20));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void A_formatted_number_is_a_shared_string()
    {
        var cache = new StringCache();
        var s = NumberFormatter.ToLuaString(12.5, cache);
        Assert.Equal("12.5", s.ToString());
        Assert.Same(s, cache.Get("12.5"));
    }
}

/// <summary>Text as numbers, against tonumber in PUC-Rio 5.1.5 (Fixtures/ToNumber.txt, tools/record-number-text.lua).</summary>
public class ToNumberTests
{
    [Fact]
    public void Every_recorded_string_converts_as_PUC_Rio_does()
    {
        var failures = new List<string>();
        var rejected = 0;
        foreach (var (hex, expected, line) in Fixtures.Pairs("ToNumber.txt"))
        {
            var bytes = hex == "-" ? [] : Convert.FromHexString(hex);
            var ok = LuaString.Create(bytes).TryParseNumber(out var value);
            var actual = !ok ? "nil" : double.IsNaN(value) ? "nan" : Format17(value);
            rejected += ok ? 0 : 1;
            if (actual != expected)
            {
                failures.Add($"line {line}: {Escape(bytes)} -> {actual}, expected {expected}");
            }
        }

        Assert.True(rejected > 1000, "the fixture should exercise rejection");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(30)));
    }

    [Theory]
    [InlineData("  12  ", 12)]
    [InlineData("1e1", 10)]
    [InlineData("0x10", 16)]
    [InlineData("-0x10", -16)]
    [InlineData("0x1p4", 16)]
    [InlineData("12\0", 12)]
    [InlineData("inf", double.PositiveInfinity)]
    [InlineData("-inf", double.NegativeInfinity)]
    public void Accepted(string text, double expected)
    {
        Assert.True(LuaString.FromString(text).TryParseNumber(out var value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void NaN_is_accepted() =>
        Assert.True(LuaString.FromString("nan").TryParseNumber(out var value) && double.IsNaN(value));

    [Theory]
    [InlineData("")]
    [InlineData("0x")]
    [InlineData("1 2")]
    [InlineData("1e")]
    public void Rejected(string text)
    {
        Assert.False(LuaString.FromString(text).TryParseNumber(out var value));
        Assert.Equal(0, value);
    }

    // C's %.17g, which reads back exactly, for comparing with the fixture.
    private static string Format17(double value)
    {
        if (double.IsInfinity(value))
        {
            return value > 0 ? "inf" : "-inf";
        }

        if (value == 0)
        {
            return double.IsNegative(value) ? "-0" : "0";
        }

        var e = value.ToString("E16", CultureInfo.InvariantCulture);
        var mantissa = e[..e.IndexOf('E', StringComparison.Ordinal)];
        var exponent = int.Parse(e[(e.IndexOf('E', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture);
        var negative = mantissa[0] == '-';
        var digits = mantissa.Replace("-", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal);
        var sb = new StringBuilder();
        if (negative)
        {
            sb.Append('-');
        }

        var significant = digits.TrimEnd('0');
        if (significant.Length == 0)
        {
            significant = "0";
        }

        if (exponent < -4 || exponent >= 17)
        {
            sb.Append(significant[0]);
            if (significant.Length > 1)
            {
                sb.Append('.').Append(significant, 1, significant.Length - 1);
            }

            sb.Append('e').Append(exponent < 0 ? '-' : '+').Append(Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture));
        }
        else if (exponent >= 0)
        {
            var padded = significant.PadRight(exponent + 1, '0');
            sb.Append(padded, 0, exponent + 1);
            if (padded.Length > exponent + 1)
            {
                sb.Append('.').Append(padded, exponent + 1, padded.Length - exponent - 1);
            }
        }
        else
        {
            sb.Append("0.").Append('0', -exponent - 1).Append(significant);
        }

        return sb.ToString();
    }

    private static string Escape(byte[] bytes) =>
        "\"" + string.Concat(bytes.Select(b => b is >= 0x20 and < 0x7F ? ((char)b).ToString() : $"\\{b}")) + "\"";
}
