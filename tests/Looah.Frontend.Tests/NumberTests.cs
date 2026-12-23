using System.Globalization;
using System.Numerics;
using System.Text;

namespace Looah.Frontend.Tests;

/// <summary>
/// <c>LuaNumber.TryParse</c> gives the correctly rounded double, checked against .NET 10's parser (which is correctly
/// rounded), and both builds of the front end agree bit for bit (design D5, pure-core R4).
/// </summary>
public class NumberTests
{
    private const int RandomPatterns = 1_000_000;

    public static TheoryData<string> Builds => FrontendBuilds.Names;

    [Theory, MemberData(nameof(Builds))]
    public void Random_bit_patterns_round_trip(string build)
    {
        var parse = FrontendBuilds.Get(build).TryParseNumber;
        var random = new Random(5_1_5);
        Span<byte> buffer = stackalloc byte[64];
        for (var i = 0; i < RandomPatterns; i++)
        {
            var expected = RandomFinite(random);
            var written = Encoding.ASCII.GetBytes(expected.ToString("R", CultureInfo.InvariantCulture).TrimStart('-'), buffer);
            Assert.True(parse(buffer[..written], out var actual), Encoding.ASCII.GetString(buffer[..written]));
            AssertSameBits(Math.Abs(expected), actual, buffer[..written]);
        }
    }

    [Theory, MemberData(nameof(Builds))]
    public void Random_short_decimals_match_the_framework(string build)
    {
        var parse = FrontendBuilds.Get(build).TryParseNumber;
        var random = new Random(51);
        for (var i = 0; i < 100_000; i++)
        {
            var all = random.NextInt64(1, long.MaxValue).ToString(CultureInfo.InvariantCulture);
            var digits = all[..random.Next(1, all.Length + 1)];
            var text = random.Next(3) switch
            {
                0 => digits,
                1 => digits.Insert(random.Next(digits.Length + 1), "."),
                _ => digits + "e" + random.Next(-330, 330).ToString(CultureInfo.InvariantCulture),
            };
            AssertParsesLikeFramework(parse, text);
        }
    }

    [Theory, MemberData(nameof(Builds))]
    public void Halfway_cases_round_to_even(string build)
    {
        var parse = FrontendBuilds.Get(build).TryParseNumber;
        var random = new Random(52);
        for (var i = 0; i < 2_000; i++)
        {
            var low = Math.Abs(RandomFinite(random));
            if (double.IsInfinity(Math.BitIncrement(low)))
            {
                continue;
            }

            var midpoint = ExactDecimal(low, halfUlpAbove: true);
            AssertParsesLikeFramework(parse, midpoint);
            AssertParsesLikeFramework(parse, midpoint + "0000000000000000000001");   // just above: rounds up
            AssertParsesLikeFramework(parse, LowerLast(midpoint));                   // just below: rounds down
        }
    }

    [Theory, MemberData(nameof(Builds))]
    public void Long_exact_expansions_are_read_exactly(string build)
    {
        var parse = FrontendBuilds.Get(build).TryParseNumber;
        var random = new Random(53);
        var long700 = 0;
        for (var i = 0; i < 500; i++)
        {
            var value = Math.Abs(RandomFinite(random));
            var exact = ExactDecimal(value, halfUlpAbove: false);
            long700 += exact.Length >= 700 ? 1 : 0;
            AssertSameBits(value, Parse(parse, exact), Encoding.ASCII.GetBytes(exact));
        }

        AssertParsesLikeFramework(parse, "1" + new string('0', 700));
        AssertParsesLikeFramework(parse, "0." + new string('0', 700) + "1");
        AssertParsesLikeFramework(parse, new string('9', 700) + "e-700");
        Assert.True(long700 > 0, "no expansion reached 700 digits");
    }

    [Theory]
    [InlineData("0.1", 0x3FB999999999999AL)]
    [InlineData("2.2250738585072011e-308", 0x000FFFFFFFFFFFFFL)]
    [InlineData("2.2250738585072012e-308", 0x0010000000000000L)]
    [InlineData("9007199254740993", 0x4340000000000000L)]
    [InlineData("4.9e-324", 1L)]
    [InlineData("2.4e-324", 0L)]
    [InlineData("2.5e-324", 1L)]
    [InlineData("1.7976931348623157e308", 0x7FEFFFFFFFFFFFFFL)]
    [InlineData("1.7976931348623159e308", 0x7FF0000000000000L)]
    [InlineData("1e400", 0x7FF0000000000000L)]
    [InlineData("1e-400", 0L)]
    [InlineData("0", 0L)]
    [InlineData("000.000e99999999999", 0L)]
    [InlineData(".5", 0x3FE0000000000000L)]
    [InlineData("5.", 0x4014000000000000L)]
    [InlineData("1E+2", 0x4059000000000000L)]
    [InlineData("0xff", 0x406FE00000000000L)]
    [InlineData("0XFF", 0x406FE00000000000L)]
    [InlineData("0x.8", 0x3FE0000000000000L)]
    [InlineData("0x1p-1074", 1L)]
    [InlineData("0x1p1024", 0x7FF0000000000000L)]
    [InlineData("0x1.fffffffffffff8p0", 0x4000000000000000L)]
    [InlineData("0xffffffffffffffffff", 0x4470000000000000L)]
    [InlineData("0x10000000000000081", 0x43F0000000000000L)]   // 2^64 + 129: below half an ulp (2048)
    [InlineData("0x10000000000000801", 0x43F0000000000001L)]   // 2^64 + 2049: above it
    [InlineData("0b101", 0x4014000000000000L)]   // LuaJIT's binary numerals (add-luajit-extensions D3)
    [InlineData("0B11", 0x4008000000000000L)]
    [InlineData("0b0", 0L)]
    [InlineData("0b000000000000000000000000000000000000000000000000000000000000000000000000001", 0x3FF0000000000000L)]
    [InlineData("0b1111111111111111111111111111111111111111111111111111111111111111", 0x43F0000000000000L)]
    [InlineData("0b100000000000000000000000000000000000000000000000000001", 0x4340000000000000L)]   // 2^53+1: tie, to even
    [InlineData("0b100000000000000000000000000000000000000000000000000011", 0x4340000000000002L)]   // 2^53+3: tie, to even
    public void Known_values(string text, long bits)
    {
        foreach (var parse in FrontendBuilds.All)
        {
            Assert.True(parse.TryParseNumber(Encoding.ASCII.GetBytes(text), out var value), text);
            Assert.Equal(bits, BitConverter.DoubleToInt64Bits(value));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("e1")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData("1.2.3")]
    [InlineData("0x")]
    [InlineData("0x.")]
    [InlineData("0x1p")]
    [InlineData("1x")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("inf")]
    [InlineData("nan")]
    [InlineData("1_000")]
    [InlineData("0b")]
    [InlineData("0b2")]
    [InlineData("0b1.1")]
    [InlineData("0b.1")]
    [InlineData("0b1p2")]
    [InlineData("0b1e1")]
    [InlineData("0b1_0")]
    [InlineData("00b1")]
    [InlineData("0b10000000000000000000000000000000000000000000000000000000000000000")]   // 65 digits
    public void Rejects_what_is_not_a_number(string text)
    {
        foreach (var build in FrontendBuilds.All)
        {
            Assert.False(build.TryParseNumber(Encoding.ASCII.GetBytes(text), out var value), text);
            Assert.Equal(0, value);
        }
    }

    [Fact]
    public void Binary_rounds_to_nearest_even_on_both_builds()
    {
        var random = new Random(56);
        foreach (var build in FrontendBuilds.All)
        {
            for (var i = 0; i < 100_000; i++)
            {
                var x = (ulong)random.NextInt64() >> random.Next(0, 64) | (random.Next(2) == 0 ? 0 : 1UL << 63);
                var text = "0b" + Convert.ToString((long)x, 2);
                Assert.True(build.TryParseNumber(Encoding.ASCII.GetBytes(text), out var actual), text);
                Assert.Equal(BitConverter.DoubleToInt64Bits((double)x), BitConverter.DoubleToInt64Bits(actual));   // .NET 10's conversion is IEEE
            }
        }
    }

    [Theory, MemberData(nameof(Builds))]
    public void Source_has_LuaJITs_hex_floats_and_binary_literals(string build)
    {
        // The lua-syntax "Hexadecimal floating point" scenario, and binary literals: constants of the compiled chunk.
        var listing = FrontendBuilds.Get(build).Describe("return 0x1.8p-3, 0x.8, 0x1P2, 0x1p+4, 0xA.8P0, 0b101, 0B11, 0x1e+1");
        foreach (var constant in new[] { "0.1875", "0.5", "4", "16", "10.5", "5", "3", "31" })
        {
            Assert.Contains("\t" + constant + "\n", listing, StringComparison.Ordinal);
        }

        // A sign after p belongs to a hex numeral, after e to a decimal one; nowhere else.
        Assert.StartsWith("error: ", FrontendBuilds.Get(build).Describe("return 0x1p"), StringComparison.Ordinal);
        Assert.Contains("malformed number near '1e+e+1'", FrontendBuilds.Get(build).Describe("return 1e+e+1"), StringComparison.Ordinal);
        Assert.Contains("malformed number near '0x.p1'", FrontendBuilds.Get(build).Describe("return 0x.p1"), StringComparison.Ordinal);
    }

    [Fact]
    public void Hex_matches_the_exact_value()
    {
        var random = new Random(54);
        foreach (var build in FrontendBuilds.All)
        {
            var parse = build.TryParseNumber;
            for (var i = 0; i < 20_000; i++)
            {
                // A random integer of up to 128 bits, possibly with a binary exponent, rounded by BigInteger's own
                // conversion as the oracle (exact for values up to 2^53, then checked by rounding below).
                var mantissa = new BigInteger(random.NextInt64()) << random.Next(0, 64) | random.NextInt64(0, long.MaxValue);
                var exponent = random.Next(-1100, 900);
                var text = "0x" + mantissa.ToString("x", CultureInfo.InvariantCulture) + "p" + exponent.ToString(CultureInfo.InvariantCulture);
                Assert.True(parse(Encoding.ASCII.GetBytes(text), out var actual), text);
                var expected = ScaleExactly(mantissa, exponent);
                Assert.True(BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual), $"{text}: {expected:R} != {actual:R}");
            }
        }
    }

    [Fact]
    public void Both_builds_agree_bit_for_bit()
    {
        var net10 = FrontendBuilds.Get(FrontendBuilds.Net10).TryParseNumber;
        var netStandard = FrontendBuilds.Get(FrontendBuilds.NetStandard).TryParseNumber;
        var random = new Random(55);
        const string alphabet = "0123456789.eE+-xXpPabcdefABCDEF";
        var text = new byte[24];
        for (var i = 0; i < 200_000; i++)
        {
            var length = random.Next(1, text.Length);
            for (var j = 0; j < length; j++)
            {
                text[j] = (byte)alphabet[random.Next(j == 0 ? 10 : alphabet.Length)];
            }

            var span = text.AsSpan(0, length);
            var a = net10(span, out var x);
            var b = netStandard(span, out var y);
            Assert.True(a == b && BitConverter.DoubleToInt64Bits(x) == BitConverter.DoubleToInt64Bits(y), Encoding.ASCII.GetString(span));
        }
    }

    private static double RandomFinite(Random random)
    {
        while (true)
        {
            var value = BitConverter.Int64BitsToDouble(random.NextInt64(long.MinValue, long.MaxValue));
            if (double.IsFinite(value))
            {
                return value;
            }
        }
    }

    private static double Parse(NumberParser parse, string text)
    {
        Assert.True(parse(Encoding.ASCII.GetBytes(text), out var value), text);
        return value;
    }

    private static void AssertParsesLikeFramework(NumberParser parse, string text)
    {
        var expected = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        AssertSameBits(expected, Parse(parse, text), Encoding.ASCII.GetBytes(text));
    }

    private static void AssertSameBits(double expected, double actual, ReadOnlySpan<byte> text)
    {
        if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual))
        {
            Assert.Fail($"{Encoding.ASCII.GetString(text)}: expected {expected:R}, got {actual:R}");
        }
    }

    /// <summary>The exact decimal value of a non-negative double, or of the midpoint between it and the next one.</summary>
    private static string ExactDecimal(double value, bool halfUlpAbove)
    {
        var bits = BitConverter.DoubleToInt64Bits(value);
        var biased = (int)(bits >> 52) & 0x7FF;
        var fraction = bits & ((1L << 52) - 1);
        var mantissa = new BigInteger(biased == 0 ? fraction : fraction | (1L << 52));
        var exponent = (biased == 0 ? 1 : biased) - 1075;
        if (halfUlpAbove)
        {
            mantissa = (mantissa << 1) + 1;
            exponent--;
        }

        if (exponent >= 0)
        {
            return (mantissa << exponent).ToString(CultureInfo.InvariantCulture);
        }

        // m * 2^e = m * 5^-e / 10^-e
        var digits = (mantissa * BigInteger.Pow(5, -exponent)).ToString(CultureInfo.InvariantCulture);
        var scale = -exponent;
        digits = digits.PadLeft(scale + 1, '0');
        return digits[..^scale] + "." + digits[^scale..];
    }

    /// <summary>A decimal a little below the given one, by lowering its last nonzero digit and padding with nines.</summary>
    private static string LowerLast(string text)
    {
        var i = text.Length - 1;
        while (text[i] == '0' || text[i] == '.')
        {
            i--;
        }

        return text[..i] + (char)(text[i] - 1) + (text.Contains('.') ? "" : ".") + "9999999999999999999999";
    }

    /// <summary>mantissa * 2^exponent rounded to nearest even, computed with exact integer arithmetic.</summary>
    private static double ScaleExactly(BigInteger mantissa, int exponent)
    {
        if (mantissa.IsZero)
        {
            return 0;
        }

        var text = exponent >= 0
            ? (mantissa << exponent).ToString(CultureInfo.InvariantCulture)
            : ExactRatio(mantissa, -exponent);
        return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static string ExactRatio(BigInteger mantissa, int negativeExponent)
    {
        var digits = (mantissa * BigInteger.Pow(5, negativeExponent)).ToString(CultureInfo.InvariantCulture).PadLeft(negativeExponent + 1, '0');
        return digits[..^negativeExponent] + "." + digits[^negativeExponent..];
    }
}
