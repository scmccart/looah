using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Looah.Frontend;

/// <summary>
/// Lua's number syntax, read exactly (design D5). One parser serves the lexer and, later, <c>tonumber</c> and string
/// coercion, so that a constant is the same at build time and at run time on every platform.
/// </summary>
/// <remarks>
/// It accepts what PUC-Rio 5.1.5 accepts through the C library's <c>strtod</c> on Linux, without white space or sign:
/// decimal <c>digits[.digits][(e|E)[+|-]digits]</c> with at least one digit, and hexadecimal
/// <c>0(x|X)hexdigits[.hexdigits][(p|P)[+|-]digits]</c> with at least one hex digit, and LuaJIT 2.1's binary
/// <c>0(b|B)bits</c> (add-luajit-extensions D3). The result is the nearest double,
/// ties to even, saturating to infinity and flushing to zero as IEEE 754 does. No framework parser is used, because
/// .NET Framework's isn't correctly rounded (pure-core R4).
/// </remarks>
internal static class LuaNumber
{
    // Up to 15 digits fit a double exactly, as do the powers of ten up to 1e22 (Clinger's fast path).
    private const int FastDigits = 15;
#if !NET
    private const int MaxDecimalDigits = 800;   // beyond ~768 significant digits only "nonzero or not" matters
#endif
    private const int MaxHexDigits = 300;
    private const int ExponentCap = 1_000_000;

    private static readonly double[] PowersOfTen =
    [
        1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
        1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22,
    ];

    /// <summary>Reads a whole span as a number.</summary>
    /// <returns>False, with <paramref name="value"/> 0, if the span isn't a number in Lua's syntax.</returns>
    public static bool TryParse(ReadOnlySpan<byte> text, out double value)
    {
        value = 0;
        if (text.Length >= 2 && text[0] == '0' && (text[1] | 0x20) == 'x')
        {
            return TryParseHex(text.Slice(2), out value);
        }

        if (text.Length >= 2 && text[0] == '0' && (text[1] | 0x20) == 'b')
        {
            return TryParseBinary(text.Slice(2), out value);
        }

        return TryParseDecimal(text, out value);
    }

    /// <summary>
    /// LuaJIT 2.1's binary numerals (its commit eb050f9e, through the scanner its lexer and <c>tonumber</c> share):
    /// binary digits, at least one, with no more than 64 after the leading zeros, and no point or exponent. The value
    /// is rounded to the nearest double, ties to even.
    /// </summary>
    private static bool TryParseBinary(ReadOnlySpan<byte> s, out double value)
    {
        value = 0;
        if (s.IsEmpty)
        {
            return false;
        }

        var i = 0;
        while (i < s.Length && s[i] == '0')
        {
            i++;
        }

        if (s.Length - i > 64)
        {
            return false;
        }

        ulong x = 0;
        for (; i < s.Length; i++)
        {
            if ((s[i] & ~1) != '0')
            {
                return false;
            }

            x = (x << 1) | (uint)(s[i] & 1);
        }

        value = ToDouble(x);
        return true;
    }

    // ulong to double, rounding to nearest even, without relying on the framework's conversion (pure-core R4).
    private static double ToDouble(ulong x)
    {
        if (x < (1UL << 53))
        {
            return (long)x;   // exact
        }

        var shift = 0;
        while ((x >> shift) >= (1UL << 53))
        {
            shift++;
        }

        var kept = x >> shift;
        var rest = x & ((1UL << shift) - 1);
        var half = 1UL << (shift - 1);
        if (rest > half || (rest == half && (kept & 1) != 0))
        {
            kept++;   // may reach 2^53, still exact
        }

        return (double)(long)kept * (1L << shift);   // both exact, and the product is a double
    }

    /// <summary>
    /// Reads text as Lua 5.1 converts a string to a number, for <c>tonumber</c> and coercion: PUC-Rio's
    /// <c>luaO_str2d</c> over glibc's <c>strtod</c>. That is a numeral as <see cref="TryParse"/> reads it, or
    /// <c>inf</c>, <c>infinity</c>, <c>nan</c> or <c>nan(chars)</c> in any case, after an optional sign, with C white
    /// space on either side. The text ends at its first zero byte, as a C string does.
    /// </summary>
    /// <returns>False, with <paramref name="value"/> 0, if the text isn't a number.</returns>
    public static bool TryParseText(ReadOnlySpan<byte> text, out double value)
    {
        value = 0;
        text = ByteText.CString(text);
        var start = 0;
        var end = text.Length;
        while (start < end && IsCSpace(text[start]))
        {
            start++;
        }

        while (end > start && IsCSpace(text[end - 1]))
        {
            end--;
        }

        var s = text.Slice(start, end - start);
        if (s.IsEmpty)
        {
            return false;
        }

        var negative = s[0] == '-';
        if (negative || s[0] == '+')
        {
            s = s.Slice(1);
        }

        if (IsInfinityText(s))
        {
            value = double.PositiveInfinity;
        }
        else if (IsNaNText(s))
        {
            value = double.NaN;
        }
        else if (!TryParse(s, out value))
        {
            value = 0;
            return false;
        }

        if (negative)
        {
            value = -value;
        }

        return true;
    }

    /// <summary>Formats a number as C's <c>%.14g</c> does, which is how Lua 5.1 and <c>luac -l</c> print numbers.</summary>
    public static string FormatForListing(double value)
    {
        Span<byte> buffer = stackalloc byte[MaxFormattedLength];
        return ByteText.FromUtf8(buffer.Slice(0, Format(value, buffer)));
    }

    /// <summary>The most bytes <see cref="Format"/> writes: <c>-1.2345678901234e-308</c> is 21.</summary>
    public const int MaxFormattedLength = 24;

    /// <summary>
    /// Formats a number as Lua 5.1's <c>tostring</c> does: C's <c>%.14g</c>, without regard to culture. Infinities are
    /// <c>inf</c> and <c>-inf</c>, and every NaN is <c>nan</c>, as in LuaJIT (D-049). This is the one implementation:
    /// <c>luac</c>-style listings and the runtime both call it, and it doesn't allocate on <c>net10.0</c>.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <param name="destination">
    /// Room for the result, which <see cref="MaxFormattedLength"/> bytes always are. Nothing past the result is written.
    /// </param>
    /// <returns>The number of bytes written.</returns>
    public static int Format(double value, Span<byte> destination)
    {
        // No stackalloc here: with a span parameter it would make every call stall (D-083).
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            var text = double.IsNaN(value) ? "nan" : value > 0 ? "inf" : "-inf";
            return WriteAscii(text, destination);
        }

        var pos = 0;
        if (value < 0 || (value == 0 && BitConverter.DoubleToInt64Bits(value) < 0))
        {
            destination[pos++] = (byte)'-';
        }

        // An integer of up to 14 digits prints as itself; this covers most numbers scripts print.
        var magnitude = Math.Abs(value);
        if (magnitude < 1e14 && magnitude == Math.Floor(magnitude))
        {
            return pos + WriteInteger((long)magnitude, destination.Slice(pos));
        }

        return pos + FormatDigits(magnitude, destination.Slice(pos));
    }

    // %.14g of a positive number that isn't a short integer. Its buffers cost it the stall Format avoids, which is little
    // beside the formatting.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FormatDigits(double magnitude, Span<byte> destination)
    {
        const int Precision = 14;
        var pos = 0;

        // E13 gives the 14 significant digits correctly rounded: "d.dddddddddddddE+ddd".
        Span<byte> e = stackalloc byte[32];
#if NET
        magnitude.TryFormat(e, out var length, "E13", CultureInfo.InvariantCulture);
#else
        var length = WriteAscii(magnitude.ToString("E13", CultureInfo.InvariantCulture), e);
#endif
        Span<byte> digits = stackalloc byte[Precision];
        digits[0] = e[0];
        e.Slice(2, Precision - 1).CopyTo(digits.Slice(1));
        var exponent = 0;
        for (var i = Precision + 3; i < length; i++)
        {
            exponent = (exponent * 10) + (e[i] - '0');
        }

        if (e[Precision + 2] == '-')
        {
            exponent = -exponent;
        }

        // %g drops trailing zeros of the significand.
        var significant = Precision;
        while (significant > 1 && digits[significant - 1] == '0')
        {
            significant--;
        }

        if (exponent < -4 || exponent >= Precision)
        {
            destination[pos++] = digits[0];
            if (significant > 1)
            {
                destination[pos++] = (byte)'.';
                digits.Slice(1, significant - 1).CopyTo(destination.Slice(pos));
                pos += significant - 1;
            }

            destination[pos++] = (byte)'e';
            destination[pos++] = exponent < 0 ? (byte)'-' : (byte)'+';
            var abs = Math.Abs(exponent);
            if (abs < 10)
            {
                destination[pos++] = (byte)'0';
            }

            return pos + WriteInteger(abs, destination.Slice(pos));
        }

        if (exponent >= 0)
        {
            var integerDigits = exponent + 1;
            digits.Slice(0, integerDigits).CopyTo(destination.Slice(pos));
            pos += integerDigits;
            if (significant > integerDigits)
            {
                destination[pos++] = (byte)'.';
                digits.Slice(integerDigits, significant - integerDigits).CopyTo(destination.Slice(pos));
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

        digits.Slice(0, significant).CopyTo(destination.Slice(pos));
        return pos + significant;
    }

    private static int WriteInteger(long n, Span<byte> destination)
    {
        var count = 1;
        for (var rest = n / 10; rest != 0; rest /= 10)
        {
            count++;
        }

        for (var i = count - 1; i >= 0; i--)
        {
            destination[i] = (byte)('0' + (n % 10));
            n /= 10;
        }

        return count;
    }

    private static int WriteAscii(string text, Span<byte> destination)
    {
        for (var i = 0; i < text.Length; i++)
        {
            destination[i] = (byte)text[i];
        }

        return text.Length;
    }

    /// <summary>
    /// Clinger's fast path without allocating: <c>digits[.digits][(e|E)[+|-]digits]</c> whose significant digits fit 15
    /// and whose scale is within the exact powers of ten. Returns false when the input needs the general path, which
    /// then also decides whether it is a number at all.
    /// </summary>
    private static bool TryParseSimpleDecimal(ReadOnlySpan<byte> s, out double value)
    {
        value = 0;
        ulong mantissa = 0;
        var significant = 0;
        var scale = 0;   // value = mantissa * 10^scale
        var i = 0;
        var sawDigit = false;
        for (; i < s.Length && IsDigit(s[i]); i++)
        {
            sawDigit = true;
            if (mantissa != 0 || s[i] != '0')
            {
                if (++significant > FastDigits)
                {
                    return false;
                }

                mantissa = (mantissa * 10) + (uint)(s[i] - '0');
            }
        }

        if (i < s.Length && s[i] == '.')
        {
            for (i++; i < s.Length && IsDigit(s[i]); i++)
            {
                sawDigit = true;
                if (mantissa != 0 || s[i] != '0')
                {
                    if (++significant > FastDigits)
                    {
                        return false;
                    }

                    mantissa = (mantissa * 10) + (uint)(s[i] - '0');
                }

                scale--;
            }
        }

        if (!sawDigit)
        {
            return false;
        }

        if (i < s.Length && (s[i] | 0x20) == 'e')
        {
            i++;
            var negative = false;
            if (i < s.Length && (s[i] == '+' || s[i] == '-'))
            {
                negative = s[i] == '-';
                i++;
            }

            var exponent = 0;
            var digits = 0;
            for (; i < s.Length && IsDigit(s[i]); i++)
            {
                if (++digits > 4)
                {
                    return false;
                }

                exponent = (exponent * 10) + (s[i] - '0');
            }

            if (digits == 0)
            {
                return false;
            }

            scale += negative ? -exponent : exponent;
        }

        if (i != s.Length)
        {
            return false;
        }

        if (mantissa == 0)
        {
            return true;   // value is 0
        }

        if (scale < -22 || scale > 22)
        {
            return false;
        }

        double d = mantissa;   // exact: at most 15 digits
        value = scale >= 0 ? d * PowersOfTen[scale] : d / PowersOfTen[-scale];
        return true;
    }

    private static bool TryParseDecimal(ReadOnlySpan<byte> s, out double value)
    {
        if (TryParseSimpleDecimal(s, out value))
        {
            return true;
        }

#if NET
        // .NET's parser is correctly rounded too, so this is the same result, faster (pure-core R4). The syntax is
        // checked here first, so that what counts as a number is the same in both builds.
        if (!IsDecimalSyntax(s))
        {
            value = 0;
            return false;
        }

        return double.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out value);
#else
        return TryParseDecimalExactly(s, out value);
#endif
    }

#if NET
    /// <summary><c>digits[.digits][(e|E)[+|-]digits]</c> with at least one mantissa digit.</summary>
    private static bool IsDecimalSyntax(ReadOnlySpan<byte> s)
    {
        var i = 0;
        var digits = 0;
        for (; i < s.Length && IsDigit(s[i]); i++)
        {
            digits++;
        }

        if (i < s.Length && s[i] == '.')
        {
            for (i++; i < s.Length && IsDigit(s[i]); i++)
            {
                digits++;
            }
        }

        if (digits == 0)
        {
            return false;
        }

        if (i == s.Length)
        {
            return true;
        }

        if ((s[i] | 0x20) != 'e')
        {
            return false;
        }

        i++;
        if (i < s.Length && (s[i] == '+' || s[i] == '-'))
        {
            i++;
        }

        if (i == s.Length)
        {
            return false;
        }

        for (; i < s.Length; i++)
        {
            if (!IsDigit(s[i]))
            {
                return false;
            }
        }

        return true;
    }
#else
    private static bool TryParseDecimalExactly(ReadOnlySpan<byte> s, out double value)
    {
        value = 0;
        var i = 0;
        var digits = new StringBuilder();
        var sawDigit = false;
        var sticky = false;
        var pointExponent = 0;   // value = 0.digits * 10^pointExponent before the exponent part
        var leading = true;

        for (; i < s.Length && IsDigit(s[i]); i++)
        {
            sawDigit = true;
            if (leading && s[i] == '0')
            {
                continue;
            }

            leading = false;
            pointExponent++;
            Append(digits, s[i], MaxDecimalDigits, ref sticky);
        }

        if (i < s.Length && s[i] == '.')
        {
            i++;
            for (; i < s.Length && IsDigit(s[i]); i++)
            {
                sawDigit = true;
                if (leading && s[i] == '0')
                {
                    pointExponent--;
                    continue;
                }

                leading = false;
                Append(digits, s[i], MaxDecimalDigits, ref sticky);
            }
        }

        if (!sawDigit)
        {
            return false;
        }

        if (i < s.Length && (s[i] | 0x20) == 'e')
        {
            if (!TryParseExponent(s.Slice(i + 1), out var exp))
            {
                return false;
            }

            pointExponent = Saturate((long)pointExponent + exp);
        }
        else if (i != s.Length)
        {
            return false;
        }

        if (digits.Length == 0)
        {
            value = 0;
            return true;
        }

        if (sticky)
        {
            digits.Append('1');
        }

        var n = digits.Length;
        var e = pointExponent - n;   // value = D * 10^e
        if (pointExponent - 1 > 309)
        {
            value = double.PositiveInfinity;
            return true;
        }

        if (pointExponent < -324)
        {
            value = 0;
            return true;
        }

        var big = BigInteger.Parse(digits.ToString(), NumberStyles.None, CultureInfo.InvariantCulture);
        value = e >= 0
            ? RoundRatio(big * BigInteger.Pow(10, e), BigInteger.One)
            : RoundRatio(big, BigInteger.Pow(10, -e));
        return true;
    }

    private static void Append(StringBuilder digits, byte digit, int max, ref bool sticky)
    {
        if (digits.Length < max)
        {
            digits.Append((char)digit);
        }
        else
        {
            sticky |= digit != '0';
        }
    }
#endif

    private static bool TryParseHex(ReadOnlySpan<byte> s, out double value)
    {
        value = 0;

        // An integer of up to 13 hex digits fits a double exactly; anything else takes the exact path.
        if (s.Length is > 0 and <= 13)
        {
            ulong small = 0;
            var all = true;
            foreach (var b in s)
            {
                var digit = HexValue(b);
                if (digit < 0)
                {
                    all = false;
                    break;
                }

                small = (small << 4) | (uint)digit;
            }

            if (all)
            {
                value = small;
                return true;
            }
        }

        var i = 0;
        var mantissa = BigInteger.Zero;
        var count = 0;
        var sticky = false;
        var sawDigit = false;
        var binaryExponent = 0L;

        for (; i < s.Length && HexValue(s[i]) >= 0; i++)
        {
            sawDigit = true;
            AppendHex(ref mantissa, ref count, ref sticky, ref binaryExponent, HexValue(s[i]), fraction: false);
        }

        if (i < s.Length && s[i] == '.')
        {
            i++;
            for (; i < s.Length && HexValue(s[i]) >= 0; i++)
            {
                sawDigit = true;
                AppendHex(ref mantissa, ref count, ref sticky, ref binaryExponent, HexValue(s[i]), fraction: true);
            }
        }

        if (!sawDigit)
        {
            return false;
        }

        if (i < s.Length && (s[i] | 0x20) == 'p')
        {
            if (!TryParseExponent(s.Slice(i + 1), out var exp))
            {
                return false;
            }

            binaryExponent += exp;
        }
        else if (i != s.Length)
        {
            return false;
        }

        if (mantissa.IsZero)
        {
            value = 0;
            return true;
        }

        if (sticky)
        {
            mantissa = (mantissa << 4) | BigInteger.One;
            binaryExponent -= 4;
        }

        var e = Saturate(binaryExponent);
        var bits = BitLength(mantissa);
        if (bits - 1L + e > 1024)
        {
            value = double.PositiveInfinity;
            return true;
        }

        if (bits + (long)e < -1076)
        {
            value = 0;
            return true;
        }

        value = e >= 0 ? RoundRatio(mantissa << e, BigInteger.One) : RoundRatio(mantissa, BigInteger.One << -e);
        return true;
    }

    private static void AppendHex(ref BigInteger mantissa, ref int count, ref bool sticky, ref long binaryExponent, int digit, bool fraction)
    {
        if (count == 0 && digit == 0)
        {
            if (fraction)
            {
                binaryExponent -= 4;
            }

            return;
        }

        if (count < MaxHexDigits)
        {
            mantissa = (mantissa << 4) | digit;
            count++;
            if (fraction)
            {
                binaryExponent -= 4;
            }
        }
        else
        {
            sticky |= digit != 0;
            if (!fraction)
            {
                binaryExponent += 4;
            }
        }
    }

    private static bool TryParseExponent(ReadOnlySpan<byte> s, out int exponent)
    {
        exponent = 0;
        var i = 0;
        var negative = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-'))
        {
            negative = s[i] == '-';
            i++;
        }

        if (i == s.Length)
        {
            return false;
        }

        for (; i < s.Length; i++)
        {
            if (!IsDigit(s[i]))
            {
                return false;
            }

            if (exponent < ExponentCap)
            {
                exponent = (exponent * 10) + (s[i] - '0');
            }
        }

        exponent = Math.Min(exponent, ExponentCap);
        if (negative)
        {
            exponent = -exponent;
        }

        return true;
    }

    /// <summary>The double nearest <c>num / den</c> for positive integers, ties to even.</summary>
    private static double RoundRatio(BigInteger num, BigInteger den)
    {
        // Scale so the quotient q has 53 bits: value = (q + r/d) * 2^k.
        var k = BitLength(num) - BitLength(den) - 53;
        BigInteger q, r, d;
        while (true)
        {
            if (k < -1074)
            {
                k = -1074;   // subnormal: fewer significant bits
            }

            d = k >= 0 ? den << k : den;
            var n = k >= 0 ? num : num << -k;
            q = BigInteger.DivRem(n, d, out r);
            if (q >= TwoPow53)
            {
                k++;
                continue;
            }

            if (q < TwoPow52 && k > -1074)
            {
                k--;
                continue;
            }

            break;
        }

        var twice = r << 1;
        var cmp = twice.CompareTo(d);
        if (cmp > 0 || (cmp == 0 && !q.IsEven))
        {
            q += BigInteger.One;
            if (q == TwoPow53)
            {
                q = TwoPow52;
                k++;
            }
        }

        if (k > 971)
        {
            return double.PositiveInfinity;
        }

        var mantissa = (long)q;
        if (mantissa >= 1L << 52)
        {
            var biased = (long)(k + 52 + 1023);
            return BitConverter.Int64BitsToDouble((biased << 52) | (mantissa - (1L << 52)));
        }

        return BitConverter.Int64BitsToDouble(mantissa);   // subnormal, k == -1074
    }

    private static readonly BigInteger TwoPow52 = BigInteger.One << 52;
    private static readonly BigInteger TwoPow53 = BigInteger.One << 53;

    private static int BitLength(BigInteger x)
    {
        var bytes = x.ToByteArray();   // little-endian, positive
        var top = bytes.Length - 1;
        while (top > 0 && bytes[top] == 0)
        {
            top--;
        }

        var bits = top * 8;
        for (int b = bytes[top]; b != 0; b >>= 1)
        {
            bits++;
        }

        return bits;
    }

    private static int Saturate(long x) => (int)Math.Max(-ExponentCap * 4L, Math.Min(ExponentCap * 4L, x));

    private static bool IsDigit(byte b) => (uint)(b - '0') <= 9;

    // C's isspace in the C locale: space, \t, \n, \v, \f and \r.
    private static bool IsCSpace(byte b) => b == ' ' || (uint)(b - '\t') <= '\r' - '\t';

    private static bool IsInfinityText(ReadOnlySpan<byte> s) =>
        EqualsIgnoreCase(s, "inf") || EqualsIgnoreCase(s, "infinity");

    private static bool IsNaNText(ReadOnlySpan<byte> s)
    {
        if (s.Length < 3 || !EqualsIgnoreCase(s.Slice(0, 3), "nan"))
        {
            return false;
        }

        if (s.Length == 3)
        {
            return true;
        }

        // nan(n-char-sequence), where the sequence is letters, digits and underscores.
        if (s[3] != '(' || s[s.Length - 1] != ')')
        {
            return false;
        }

        foreach (var b in s.Slice(4, s.Length - 5))
        {
            if (!(IsDigit(b) || (uint)((b | 0x20) - 'a') <= 'z' - 'a' || b == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool EqualsIgnoreCase(ReadOnlySpan<byte> s, string lower)
    {
        if (s.Length != lower.Length)
        {
            return false;
        }

        for (var i = 0; i < s.Length; i++)
        {
            if ((s[i] | 0x20) != lower[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A hexadecimal digit's value, or -1 for any other byte.</summary>
    internal static int HexValue(byte b) => b switch
    {
        >= (byte)'0' and <= (byte)'9' => b - '0',
        >= (byte)'a' and <= (byte)'f' => b - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => b - 'A' + 10,
        _ => -1,
    };
}
