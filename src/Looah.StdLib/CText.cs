using System.Text;

namespace Looah;

/// <summary>How the C library reads Lua's values, for the rules the libraries share.</summary>
internal static class CText
{
    /// <summary>The part of <paramref name="text"/> a C function reads as a string: up to its first zero byte.</summary>
    public static ReadOnlySpan<byte> UpToZero(ReadOnlySpan<byte> text)
    {
        var zero = text.IndexOf((byte)0);
        return zero < 0 ? text : text[..zero];
    }

    /// <summary>The sixteen hexadecimal digits, by value.</summary>
    public static ReadOnlySpan<byte> HexDigits(bool upper) => upper ? "0123456789ABCDEF"u8 : "0123456789abcdef"u8;

    /// <summary>
    /// <c>(long)d</c> on x86-64, as <c>lua_tointeger</c> and a <c>time_t</c> cast give it: NaN, infinities and anything
    /// out of 64-bit range become the smallest 64-bit value. <see cref="LuaCallContext.CheckInteger"/> does the same
    /// for an argument.
    /// </summary>
    public static long ToLong(double d) =>
        d is >= -9223372036854775808.0 and < 9223372036854775808.0 ? (long)d : long.MinValue;

    /// <summary>
    /// <c>(int32_t)d</c> on x86-64, as LuaJIT reads a table key or size: truncation, and the smallest 32-bit value for
    /// NaN, infinities and anything out of range. <see cref="LuaCallContext.CheckInt"/> differs: it casts to 64 bits
    /// and keeps the low 32.
    /// </summary>
    public static int ToInt32(double d) => d is > -2147483649.0 and < 2147483648.0 ? (int)d : int.MinValue;

    /// <summary>
    /// <c>luaL_checkoption</c>: the index in <paramref name="names"/> of argument <paramref name="index"/>, or of
    /// <paramref name="default"/> if there is one and the argument is nil or absent; else "invalid option 'x'". The
    /// argument's bytes are compared as they are, so only the error makes a string.
    /// </summary>
    public static int CheckOption(ref LuaCallContext c, int index, string? @default, params ReadOnlySpan<string> names)
    {
        if (@default is not null && c[index].IsNil)
        {
            return names.IndexOf(@default);
        }

        var text = c.CheckString(index).AsSpan();
        for (var i = 0; i < names.Length; i++)
        {
            if (Ascii.Equals(text, names[i]))
            {
                return i;
            }
        }

        var option = Charged.ToText(c.Engine, c.CheckString(index));
        Charged.ChargeText(c.Engine, option.Length);
        c.ThrowArgumentError(index, $"invalid option '{option}'");
        return -1;
    }
}

/// <summary>The results the io and os functions return for a port's failure.</summary>
internal static class IoResults
{
    /// <summary>
    /// liolib's and loslib's <c>pushresult</c> for a failure (host-ports R7): <c>nil, "path: message", code</c>, with
    /// the path up to its first zero byte, as C's <c>%s</c> reads it. The text is built in <paramref name="text"/>.
    /// </summary>
    public static int PushFailure(ref LuaCallContext c, StringState text, ReadOnlySpan<byte> path, LuaIoResult result)
    {
        var message = result.Message!;
        LuaString line;
        using (var b = text.Begin())
        {
            b.Append(CText.UpToZero(path));
            b.Append(": "u8);
            b.Append(message);
            line = b.ToLuaString();
        }

        c.Push(LuaValue.Nil);
        c.Push(line);
        c.Push(result.Code);
        return 3;
    }
}
