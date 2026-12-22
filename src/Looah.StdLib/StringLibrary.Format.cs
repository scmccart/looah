using System.Globalization;
using System.Numerics;

namespace Looah;

// string.format (add-string-library D7): C's printf conversions as PUC-Rio 5.1.5 on x86-64 glibc uses them, written
// without C. Each conversion is laid out in a stack buffer, then appended to the result scope, which caps it (D3).
internal sealed partial class StringLibrary
{
    // PUC-Rio's MAX_ITEM. The longest conversion, "%99.99f" of the largest double, is 410 bytes.
    private const int ItemSize = 512;

    // A plain "%s" of a string this long or longer is copied whole, as lstrlib does instead of calling sprintf.
    private const int LongString = 100;

    private const double TwoTo63 = 9223372036854775808.0;

    /// <summary>One conversion's flags, width and precision (<c>-1</c> when absent).</summary>
    private struct FormatSpec
    {
        public bool Minus;
        public bool Plus;
        public bool Space;
        public bool Hash;
        public bool Zero;
        public int Width;
        public int Precision;
    }

    private static int Format(ref LuaCallContext c, StringState state)
    {
        var format = c.CheckString(0);
        var f = format.AsSpan();
        Span<byte> item = stackalloc byte[ItemSize];
        using var result = state.Begin();
        var arg = 0;
        var i = 0;
        while (i < f.Length)
        {
            var literal = f[i..].IndexOf((byte)'%');
            if (literal != 0)
            {
                var run = literal < 0 ? f.Length - i : literal;
                result.Append(f.Slice(i, run));
                i += run;
                continue;
            }

            i++;
            if (i < f.Length && f[i] == '%')
            {
                result.Append((byte)'%');
                i++;
                continue;
            }

            // lstrlib checks for the argument before it reads the conversion, so "%" with nothing after it and no
            // argument is "no value".
            if (++arg >= c.ArgumentCount)
            {
                c.ArgumentError(arg, "no value");
            }

            var spec = ScanFormat(ref c, f, ref i);

            // The end of the format reads as C's terminating zero, which no conversion matches.
            var conversion = i < f.Length ? f[i++] : (byte)0;
            int length;
            switch (conversion)
            {
                case (byte)'c':
                    length = FormatChar(CToInt(c.CheckNumber(arg)), spec, item);
                    break;
                case (byte)'d' or (byte)'i':
                    length = FormatSigned(CToLong(c.CheckNumber(arg)), spec, item);
                    break;
                case (byte)'o' or (byte)'u' or (byte)'x' or (byte)'X':
                    length = FormatUnsigned(CToULong(c.CheckNumber(arg)), conversion, spec, item);
                    break;
                case (byte)'e' or (byte)'E' or (byte)'f' or (byte)'g' or (byte)'G':
                    length = FormatFloat(c.CheckNumber(arg), conversion, spec, item);
                    break;
                case (byte)'a' or (byte)'A':
                    length = FormatHexFloat(c.CheckNumber(arg), conversion == 'A', spec, item);
                    break;
                case (byte)'q':
                    AppendQuoted(result, ToText(ref c, arg).AsSpan());
                    continue;
                case (byte)'s':
                    var s = ToText(ref c, arg).AsSpan();
                    if (spec.Precision < 0 && s.Length >= LongString)
                    {
                        result.Append(s);
                        continue;
                    }

                    if (spec.Precision < 0 && spec.Width == 0)
                    {
                        // Nothing to pad: straight to the result, up to the zero byte sprintf stops at.
                        var zero = s.IndexOf((byte)0);
                        result.Append(zero < 0 ? s : s[..zero]);
                        continue;
                    }

                    length = FormatString(s, spec, item);
                    break;
                default:
                    InvalidOption(ref c, conversion);
                    return 0;
            }

            result.Append(item[..length]);
        }

        return c.Return(result.ToLuaString());
    }

    // %s's and %q's argument as LuaJIT 2.1 converts it (add-luajit-extensions D4): a string or number as it is, any
    // other value through its __tostring, called through LuaCallContext.Call, whose first result is shown as tostring
    // shows a value without one; with no __tostring, the text tostring gives.
    private static LuaString ToText(ref LuaCallContext c, int index)
    {
        var value = c[index];
        if (value.IsString || value.IsNumber)
        {
            return c.CheckString(index);
        }

        var tostring = c.Engine.GetMetatable(value)?.RawGet(c.Engine.CreateString("__tostring")) ?? default;
        if (tostring.IsNil)
        {
            return c.Engine.ToText(value);
        }

        Span<LuaValue> result = [default];
        c.Call(tostring, [value], result);
        return c.Engine.ToText(result[0]);
    }

    // lstrlib's scanformat: up to five flags, then a width and a precision of at most two digits each.
    private static FormatSpec ScanFormat(ref LuaCallContext c, ReadOnlySpan<byte> f, ref int i)
    {
        var spec = new FormatSpec { Precision = -1 };
        var flags = 0;
        for (; i < f.Length; i++, flags++)
        {
            switch (f[i])
            {
                case (byte)'-': spec.Minus = true; continue;
                case (byte)'+': spec.Plus = true; continue;
                case (byte)' ': spec.Space = true; continue;
                case (byte)'#': spec.Hash = true; continue;
                case (byte)'0': spec.Zero = true; continue;
            }

            break;
        }

        if (flags > 5)
        {
            c.Error("invalid format (repeated flags)");
        }

        spec.Width = ScanDigits(f, ref i);
        if (i < f.Length && f[i] == '.')
        {
            i++;
            spec.Precision = ScanDigits(f, ref i);
        }

        if (i < f.Length && IsDigit(f[i]))
        {
            c.Error("invalid format (width or precision too long)");
        }

        return spec;
    }

    private static int ScanDigits(ReadOnlySpan<byte> f, ref int i)
    {
        var value = 0;
        for (var n = 0; n < 2 && i < f.Length && IsDigit(f[i]); n++, i++)
        {
            value = (value * 10) + (f[i] - '0');
        }

        return value;
    }

    private static bool IsDigit(byte b) => b is >= (byte)'0' and <= (byte)'9';

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void InvalidOption(ref LuaCallContext c, byte conversion)
    {
        // "invalid option '%a' to 'format'": the byte as it is, and nothing for the terminating zero, as C's %c
        // into Lua's message buffer gives it.
        Span<byte> message = stackalloc byte[32];
        var prefix = "invalid option '%"u8;
        var suffix = "' to 'format'"u8;
        prefix.CopyTo(message);
        var at = prefix.Length;
        if (conversion != 0)
        {
            message[at++] = conversion;
        }

        suffix.CopyTo(message[at..]);
        c.Error(c.Engine.CreateString(message[..(at + suffix.Length)]));
    }

    // The C casts lstrlib applies, as gcc compiles them on x86-64: cvttsd2si gives the "integer indefinite" value
    // (the smallest integer) for NaN and anything out of range.
    private static long CToLong(double x) => x is >= -TwoTo63 and < TwoTo63 ? (long)x : long.MinValue;

    private static int CToInt(double x) => x is > -2147483649.0 and < 2147483648.0 ? (int)x : int.MinValue;

    // (unsigned long)x: below 2^63 (negatives included) it converts as a signed value; from 2^63 it converts x - 2^63
    // and sets the top bit, so 2^64 and up wrap to 0.
    private static ulong CToULong(double x) => x >= TwoTo63
        ? unchecked((ulong)CToLong(x - TwoTo63) ^ 0x8000000000000000UL)
        : unchecked((ulong)CToLong(x));

    // Lays out a conversion in printf's way: the prefix (sign or 0x), then the body, padded to the width with spaces
    // on the left, spaces on the right ("-"), or zeros between the prefix and the body.
    private static int Pad(Span<byte> destination, ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> body, in FormatSpec spec, bool zeros)
    {
        var length = prefix.Length + body.Length;
        var fill = Math.Max(0, spec.Width - length);
        var at = 0;
        if (!spec.Minus && !zeros)
        {
            destination[..fill].Fill((byte)' ');
            at = fill;
        }

        prefix.CopyTo(destination[at..]);
        at += prefix.Length;
        if (!spec.Minus && zeros)
        {
            destination.Slice(at, fill).Fill((byte)'0');
            at += fill;
        }

        body.CopyTo(destination[at..]);
        at += body.Length;
        if (spec.Minus)
        {
            destination.Slice(at, fill).Fill((byte)' ');
            at += fill;
        }

        return at;
    }

    // %c: lstrlib keeps the conversion up to its first zero byte, so a zero character leaves only the padding before it.
    private static int FormatChar(int value, in FormatSpec spec, Span<byte> destination)
    {
        Span<byte> body = [unchecked((byte)value)];
        var length = Pad(destination, default, body, spec, zeros: false);
        var zero = destination[..length].IndexOf((byte)0);
        return zero < 0 ? length : zero;
    }

    // %s through sprintf: the string ends at its first zero byte, as a C string does, then the precision cuts it.
    private static int FormatString(ReadOnlySpan<byte> s, in FormatSpec spec, Span<byte> destination)
    {
        var zero = s.IndexOf((byte)0);
        if (zero >= 0)
        {
            s = s[..zero];
        }

        if (spec.Precision >= 0 && s.Length > spec.Precision)
        {
            s = s[..spec.Precision];
        }

        return Pad(destination, default, s, spec, zeros: false);
    }

    // %q as LuaJIT 2.1 writes it (add-luajit-extensions D4), so that the result reads back as the same string: '"',
    // '\' and a newline after a backslash, and every other control character (0-31 and 127) as a decimal escape, of
    // three digits when a digit follows it. Flags and width are ignored.
    private static void AppendQuoted(StringBuilderScope result, ReadOnlySpan<byte> s)
    {
        result.Append((byte)'"');
        for (var i = 0; i < s.Length; i++)
        {
            var b = s[i];
            switch (b)
            {
                case (byte)'"' or (byte)'\\' or (byte)'\n':
                    result.Append((byte)'\\');
                    result.Append(b);
                    break;
                case < 32 or 127:
                    result.Append((byte)'\\');
                    var digitFollows = i + 1 < s.Length && IsDigit(s[i + 1]);
                    if (digitFollows || b >= 100)
                    {
                        result.Append((byte)('0' + (b / 100)));
                    }

                    if (digitFollows || b >= 10)
                    {
                        result.Append((byte)('0' + (b / 10 % 10)));
                    }

                    result.Append((byte)('0' + (b % 10)));
                    break;
                default:
                    result.Append(b);
                    break;
            }
        }

        result.Append((byte)'"');
    }

    private static int FormatSigned(long value, in FormatSpec spec, Span<byte> destination)
    {
        Span<byte> sign = stackalloc byte[1];
        var signLength = 1;
        if (value < 0)
        {
            sign[0] = (byte)'-';
        }
        else if (spec.Plus)
        {
            sign[0] = (byte)'+';
        }
        else if (spec.Space)
        {
            sign[0] = (byte)' ';
        }
        else
        {
            signLength = 0;
        }

        // The magnitude of the smallest long is 2^63, which still fits a ulong.
        var magnitude = value < 0 ? unchecked(0UL - (ulong)value) : (ulong)value;
        Span<byte> body = stackalloc byte[128];
        var length = IntegerDigits(magnitude, 10, upper: false, spec.Precision, body);
        return Pad(destination, sign[..signLength], body[^length..], spec, spec.Zero && spec.Precision < 0);
    }

    private static int FormatUnsigned(ulong value, byte conversion, in FormatSpec spec, Span<byte> destination)
    {
        var radix = conversion switch
        {
            (byte)'o' => 8,
            (byte)'u' => 10,
            _ => 16,
        };
        Span<byte> body = stackalloc byte[128];
        var length = IntegerDigits(value, radix, conversion == 'X', spec.Precision, body);

        // "#" makes an octal number start with 0, and puts 0x before a nonzero hexadecimal one.
        if (spec.Hash && radix == 8 && (length == 0 || body[^length] != '0'))
        {
            body[^++length] = (byte)'0';
        }

        ReadOnlySpan<byte> prefix = spec.Hash && radix == 16 && value != 0
            ? conversion == 'X' ? "0X"u8 : "0x"u8
            : default;
        return Pad(destination, prefix, body[^length..], spec, spec.Zero && spec.Precision < 0);
    }

    // Writes the digits right-aligned at the end of destination, at least precision of them (so 0 at precision 0 is
    // none), and returns how many.
    private static int IntegerDigits(ulong value, int radix, bool upper, int precision, Span<byte> destination)
    {
        var hex = upper ? "0123456789ABCDEF"u8 : "0123456789abcdef"u8;
        var at = destination.Length;
        while (value != 0)
        {
            destination[--at] = hex[(int)(value % (ulong)radix)];
            value /= (ulong)radix;
        }

        var minimum = precision < 0 ? 1 : precision;
        while (destination.Length - at < minimum)
        {
            destination[--at] = (byte)'0';
        }

        return destination.Length - at;
    }

    // %a and %A as LuaJIT 2.1 formats them (add-luajit-extensions D4, recorded in luajit/string/format.lua): a
    // subnormal is normalised (2^-1074 is 0x1p-1074), a precision rounds half away from zero and may carry into the
    // leading digit (%.0a of 1.5 is 0x2p+0), and a NaN takes no sign but a space flag's.
    private static int FormatHexFloat(double value, bool upper, in FormatSpec spec, Span<byte> destination)
    {
        Span<byte> prefix = stackalloc byte[3];
        var at = 0;
        if (double.IsNaN(value))
        {
            if (spec.Space)
            {
                prefix[at++] = (byte)' ';
            }

            return Pad(destination, prefix[..at], upper ? "NAN"u8 : "nan"u8, spec, zeros: false);
        }

        if (double.IsNegative(value))
        {
            prefix[at++] = (byte)'-';
        }
        else if (spec.Plus)
        {
            prefix[at++] = (byte)'+';
        }
        else if (spec.Space)
        {
            prefix[at++] = (byte)' ';
        }

        if (double.IsInfinity(value))
        {
            return Pad(destination, prefix[..at], upper ? "INF"u8 : "inf"u8, spec, zeros: false);
        }

        prefix[at++] = (byte)'0';
        prefix[at++] = upper ? (byte)'X' : (byte)'x';

        // The value as lead.fraction × 2^exponent, with 52 fraction bits (13 hex digits).
        var bits = BitConverter.DoubleToInt64Bits(value) & long.MaxValue;
        var fraction = (ulong)bits & ((1UL << 52) - 1);
        var biased = (int)(bits >> 52);
        ulong lead = 1;
        int exponent;
        if (biased != 0)
        {
            exponent = biased - 1023;
        }
        else if (fraction == 0)
        {
            lead = 0;
            exponent = 0;
        }
        else
        {
            // Subnormal: shift the highest set bit into the lead.
            var shift = BitOperations.LeadingZeroCount(fraction) - 11;
            fraction = (fraction << shift) & ((1UL << 52) - 1);
            exponent = -1022 - shift;
        }

        var digits = 13;
        if (spec.Precision >= 0 && spec.Precision < 13)
        {
            var drop = (13 - spec.Precision) * 4;
            var rest = fraction & ((1UL << drop) - 1);
            fraction >>= drop;
            if (rest >= 1UL << (drop - 1))
            {
                fraction++;
                if (fraction >> (spec.Precision * 4) != 0)
                {
                    fraction = 0;
                    lead++;
                }
            }

            digits = spec.Precision;
        }

        Span<byte> body = stackalloc byte[ItemSize];
        var hex = upper ? "0123456789ABCDEF"u8 : "0123456789abcdef"u8;
        var length = 0;
        body[length++] = hex[(int)lead];
        Span<byte> fractionDigits = stackalloc byte[13];
        for (var d = digits - 1; d >= 0; d--)
        {
            fractionDigits[d] = hex[(int)(fraction & 0xF)];
            fraction >>= 4;
        }

        var shown = digits;
        if (spec.Precision < 0)
        {
            while (shown > 0 && fractionDigits[shown - 1] == '0')
            {
                shown--;
            }
        }

        var padding = Math.Max(0, spec.Precision - 13);
        if (shown + padding > 0 || spec.Hash)
        {
            body[length++] = (byte)'.';
        }

        fractionDigits[..shown].CopyTo(body[length..]);
        length += shown;
        body.Slice(length, padding).Fill((byte)'0');
        length += padding;
        body[length++] = upper ? (byte)'P' : (byte)'p';
        body[length++] = exponent < 0 ? (byte)'-' : (byte)'+';
        Math.Abs(exponent).TryFormat(body[length..], out var written, provider: CultureInfo.InvariantCulture);
        length += written;
        return Pad(destination, prefix[..at], body[..length], spec, spec.Zero);
    }

    private static int FormatFloat(double value, byte conversion, in FormatSpec spec, Span<byte> destination)
    {
        // Every NaN prints as positive, as tostring prints it (D-049); glibc would print 0/0 as "-nan".
        var negative = !double.IsNaN(value) && double.IsNegative(value);
        Span<byte> sign = stackalloc byte[1];
        var signLength = 1;
        if (negative)
        {
            sign[0] = (byte)'-';
        }
        else if (spec.Plus && !double.IsNaN(value))
        {
            // LuaJIT 2.1 writes every NaN as "nan", even with '+' ("tostring() etc. canonicalize NaN"); the space
            // flag still gives " nan" (recorded in luajit/number/nan.lua).
            sign[0] = (byte)'+';
        }
        else if (spec.Space)
        {
            sign[0] = (byte)' ';
        }
        else
        {
            signLength = 0;
        }

        var upper = conversion is (byte)'E' or (byte)'G';
        if (!double.IsFinite(value))
        {
            var text = double.IsNaN(value) ? upper ? "NAN"u8 : "nan"u8 : upper ? "INF"u8 : "inf"u8;
            return Pad(destination, sign[..signLength], text, spec, zeros: false);
        }

        var magnitude = Math.Abs(value);
        Span<byte> body = stackalloc byte[ItemSize];
        var precision = spec.Precision < 0 ? 6 : spec.Precision;
        var length = conversion switch
        {
            (byte)'f' => FixedText(magnitude, precision, spec.Hash, body),
            (byte)'e' or (byte)'E' => ExponentText(magnitude, precision, spec.Hash, upper, body),
            _ => GeneralText(magnitude, precision == 0 ? 1 : precision, spec.Hash, upper, body),
        };
        return Pad(destination, sign[..signLength], body[..length], spec, spec.Zero);
    }

    // %f: .NET's "F" format is glibc's, the exact decimal expansion of the binary value rounded half-even (checked on
    // .NET 10: 0.125 at "F2" is 0.12, 2.5 at "F0" is 2; FormatPropertyTests holds it to PUC-Rio's output).
    private static int FixedText(double magnitude, int precision, bool hash, Span<byte> destination)
    {
        var length = DotNetFormat(magnitude, 'F', precision, destination);
        if (hash && precision == 0)
        {
            destination[length++] = (byte)'.';
        }

        return length;
    }

    // %e: d.ddde+dd, with at least two exponent digits.
    private static int ExponentText(double magnitude, int precision, bool hash, bool upper, Span<byte> destination)
    {
        Span<byte> digits = stackalloc byte[precision + 1];
        var exponent = SignificantDigits(magnitude, precision + 1, digits);
        return ExponentLayout(digits, exponent, hash || precision > 0, upper, destination);
    }

    private static int ExponentLayout(ReadOnlySpan<byte> digits, int exponent, bool point, bool upper, Span<byte> destination)
    {
        var at = 0;
        destination[at++] = digits[0];
        if (point)
        {
            destination[at++] = (byte)'.';
        }

        digits[1..].CopyTo(destination[at..]);
        at += digits.Length - 1;
        destination[at++] = upper ? (byte)'E' : (byte)'e';
        destination[at++] = exponent < 0 ? (byte)'-' : (byte)'+';
        var abs = Math.Abs(exponent);
        if (abs >= 100)
        {
            destination[at++] = (byte)('0' + (abs / 100));
        }

        destination[at++] = (byte)('0' + (abs / 10 % 10));
        destination[at++] = (byte)('0' + (abs % 10));
        return at;
    }

    // %g with P significant digits: the exponent X of the value rounded to P digits picks the style, %f with P - 1 - X
    // decimals when -4 <= X < P, else %e with P - 1. Both show the same P digits, so they are rounded once. Without
    // "#", trailing zeros of the fraction go, and the point with them.
    private static int GeneralText(double magnitude, int significant, bool hash, bool upper, Span<byte> destination)
    {
        Span<byte> digits = stackalloc byte[significant];
        var exponent = SignificantDigits(magnitude, significant, digits);
        var kept = significant;
        if (!hash)
        {
            // The digits after the point in either style are the trailing ones, so trimming them first is the same.
            var integerDigits = exponent is >= -4 and < 0 ? 0 : exponent >= 0 && exponent < significant ? exponent + 1 : 1;
            while (kept > integerDigits && digits[kept - 1] == '0')
            {
                kept--;
            }

            kept = Math.Max(kept, 1);
        }
        else if (exponent == significant && UnroundedExponent(magnitude) == significant - 1)
        {
            // glibc's quirk, recorded: when rounding carries a value of P integer digits to 10^P, "#" keeps the
            // fraction digits of the %f style it first chose, which are none. So "%#g" of 999999.5 is "1.e+06".
            kept = 1;
        }

        if (exponent < -4 || exponent >= significant)
        {
            return ExponentLayout(digits[..kept], exponent, hash || kept > 1, upper, destination);
        }

        var at = 0;
        if (exponent >= 0)
        {
            digits[..(exponent + 1)].CopyTo(destination);
            at = exponent + 1;
            var fraction = digits[(exponent + 1)..kept];
            if (hash || fraction.Length > 0)
            {
                destination[at++] = (byte)'.';
            }

            fraction.CopyTo(destination[at..]);
            return at + fraction.Length;
        }

        destination[at++] = (byte)'0';
        destination[at++] = (byte)'.';
        for (var z = -1; z > exponent; z--)
        {
            destination[at++] = (byte)'0';
        }

        digits[..kept].CopyTo(destination[at..]);
        return at + kept;
    }

    // The value rounded to count significant digits, written to digits; returns its decimal exponent. .NET's "E" is
    // exact and rounds half-even, as glibc does (25 at "E0" is 2E+001).
    private static int SignificantDigits(double magnitude, int count, Span<byte> digits)
    {
        Span<byte> text = stackalloc byte[count + 16];
        return ParseExponential(text[..DotNetFormat(magnitude, 'E', count - 1, text)], digits);
    }

    // The decimal exponent of the value itself, before any rounding: a double's exact expansion has at most 767
    // significant digits, so formatting with that many never carries.
    private static int UnroundedExponent(double magnitude)
    {
        Span<byte> text = stackalloc byte[800];
        var length = DotNetFormat(magnitude, 'E', 766, text);
        var e = text[..length].IndexOf((byte)'E');
        var exponent = 0;
        for (var k = e + 2; k < length; k++)
        {
            exponent = (exponent * 10) + (text[k] - '0');
        }

        return text[e + 1] == '-' ? -exponent : exponent;
    }

    // "d.dddE+ddd" (or "dE+ddd") into its digits and exponent.
    private static int ParseExponential(ReadOnlySpan<byte> text, Span<byte> digits)
    {
        var e = text.IndexOf((byte)'E');
        digits[0] = text[0];
        if (e > 1)
        {
            text[2..e].CopyTo(digits[1..]);
        }

        var exponent = 0;
        for (var k = e + 2; k < text.Length; k++)
        {
            exponent = (exponent * 10) + (text[k] - '0');
        }

        return text[e + 1] == '-' ? -exponent : exponent;
    }

    private static int DotNetFormat(double magnitude, char style, int precision, Span<byte> destination)
    {
        Span<char> format = stackalloc char[4];
        format[0] = style;
        precision.TryFormat(format[1..], out var digits, provider: CultureInfo.InvariantCulture);
        magnitude.TryFormat(destination, out var written, format[..(digits + 1)], CultureInfo.InvariantCulture);
        return written;
    }
}
