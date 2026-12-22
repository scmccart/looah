using System.Globalization;
using System.Text;

namespace Looah;

/// <summary>
/// Numbers as text, the way Lua 5.1's <c>tostring</c> and <c>..</c> make it: C's <c>%.14g</c>, without regard to
/// culture (design D4). Infinities are <c>inf</c> and <c>-inf</c>, and every NaN is <c>nan</c>, as in LuaJIT.
/// </summary>
internal static class NumberFormatter
{
    /// <summary>Enough bytes for any result: <c>-1.2345678901234e-308</c> is 21.</summary>
    public const int MaxLength = 24;

    private const int Precision = 14;

    /// <summary>Formats <paramref name="value"/> into <paramref name="destination"/>, returning the byte count.</summary>
    /// <param name="value">The number.</param>
    /// <param name="destination">At least <see cref="MaxLength"/> bytes.</param>
    public static int Format(double value, Span<byte> destination)
    {
        if (!double.IsFinite(value))
        {
            ReadOnlySpan<byte> text = double.IsNaN(value) ? "nan"u8 : value > 0 ? "inf"u8 : "-inf"u8;
            text.CopyTo(destination);
            return text.Length;
        }

        // An integer of up to 14 digits prints as itself; this covers most numbers scripts print.
        if (Math.Abs(value) < 1e14 && value == Math.Floor(value))
        {
            if (value == 0 && double.IsNegative(value))
            {
                "-0"u8.CopyTo(destination);
                return 2;
            }

            ((long)value).TryFormat(destination, out var written, default, CultureInfo.InvariantCulture);
            return written;
        }

        // E13 gives the 14 significant digits correctly rounded: "-d.dddddddddddddE+ddd".
        Span<byte> e = stackalloc byte[32];
        value.TryFormat(e, out var length, "E13", CultureInfo.InvariantCulture);
        var pos = 0;
        var negative = e[0] == '-';
        var start = negative ? 1 : 0;
        Span<byte> digits = stackalloc byte[Precision];
        digits[0] = e[start];
        e.Slice(start + 2, Precision - 1).CopyTo(digits[1..]);
        var exponent = ParseExponent(e[(start + 1 + Precision)..length]);

        // %g drops trailing zeros of the significand.
        var significant = Precision;
        while (significant > 1 && digits[significant - 1] == '0')
        {
            significant--;
        }

        if (negative)
        {
            destination[pos++] = (byte)'-';
        }

        if (exponent < -4 || exponent >= Precision)
        {
            destination[pos++] = digits[0];
            if (significant > 1)
            {
                destination[pos++] = (byte)'.';
                digits[1..significant].CopyTo(destination[pos..]);
                pos += significant - 1;
            }

            destination[pos++] = (byte)'e';
            destination[pos++] = exponent < 0 ? (byte)'-' : (byte)'+';
            var abs = Math.Abs(exponent);
            if (abs < 10)
            {
                destination[pos++] = (byte)'0';
            }

            abs.TryFormat(destination[pos..], out var written, default, CultureInfo.InvariantCulture);
            return pos + written;
        }

        if (exponent >= 0)
        {
            var integerDigits = exponent + 1;
            digits[..integerDigits].CopyTo(destination[pos..]);
            pos += integerDigits;
            if (significant > integerDigits)
            {
                destination[pos++] = (byte)'.';
                digits[integerDigits..significant].CopyTo(destination[pos..]);
                pos += significant - integerDigits;
            }

            return pos;
        }

        destination[pos++] = (byte)'0';
        destination[pos++] = (byte)'.';
        for (var i = -1; i > exponent; i--)
        {
            destination[pos++] = (byte)'0';
        }

        digits[..significant].CopyTo(destination[pos..]);
        return pos + significant;
    }

    /// <summary>The number as a .NET string.</summary>
    public static string ToString(double value)
    {
        Span<byte> buffer = stackalloc byte[MaxLength];
        return Encoding.ASCII.GetString(buffer[..Format(value, buffer)]);
    }

    /// <summary>The number as a Lua string from <paramref name="cache"/>.</summary>
    public static LuaString ToLuaString(double value, StringCache cache)
    {
        Span<byte> buffer = stackalloc byte[MaxLength];
        return cache.Get(buffer[..Format(value, buffer)]);
    }

    private static int ParseExponent(ReadOnlySpan<byte> text)
    {
        // "E+ddd" or "E-ddd".
        var result = 0;
        for (var i = 2; i < text.Length; i++)
        {
            result = (result * 10) + (text[i] - '0');
        }

        return text[1] == '-' ? -result : result;
    }
}
