using System.Text;
using Looah.Frontend;

namespace Looah;

/// <summary>
/// Numbers as text for the runtime: <c>tostring</c> and <c>..</c>. The format itself, C's <c>%.14g</c>, is written once
/// in the front end's <see cref="LuaNumber.Format"/> (design D4, D-049); this only puts its bytes where they're needed.
/// </summary>
internal static class NumberFormatter
{
    /// <summary>Enough bytes for any result.</summary>
    public const int MaxLength = LuaNumber.MaxFormattedLength;

    /// <summary>Formats <paramref name="value"/> into <paramref name="destination"/>, returning the byte count.</summary>
    /// <param name="value">The number.</param>
    /// <param name="destination">Room for the result, which <see cref="MaxLength"/> bytes always are.</param>
    public static int Format(double value, Span<byte> destination) => LuaNumber.Format(value, destination);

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
}
