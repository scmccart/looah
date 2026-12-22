namespace Looah.Runtime.Tests;

/// <summary>
/// The lua-values spec's examples of number text, through the runtime's entry points. The full comparison with
/// PUC-Rio's recorded results is in Looah.Frontend.Tests' NumberTextTests, where the shared implementation lives.
/// </summary>
public class NumberFormatTests
{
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
    public void A_formatted_number_is_a_shared_string()
    {
        var cache = new StringCache();
        var s = NumberFormatter.ToLuaString(12.5, cache);
        Assert.Equal("12.5", s.ToString());
        Assert.Same(s, cache.Get("12.5"));
    }
}

/// <summary>The lua-values spec's examples of text becoming numbers, through <see cref="LuaString.TryParseNumber"/>.</summary>
public class ToNumberTests
{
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
}
