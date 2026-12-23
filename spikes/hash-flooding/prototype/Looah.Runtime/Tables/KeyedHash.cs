using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// Table hashes a script can't predict: Marvin, keyed by .NET's random per-process secret. Used once a script's keys
/// have collided too often under the fixed hash (D-082).
/// </summary>
/// <remarks>
/// It differs between processes, so it must never decide an order a script can see.
/// </remarks>
internal static class KeyedHash
{
    /// <summary>
    /// The most keys of one main position that the fixed hash may chain. Honest tables rarely reach it, but some do
    /// (<c>x * 2^32 + y</c> as a key), so passing it must cost a script nothing but another order.
    /// </summary>
    public const int MaxChain = 32;

    public static int Of(LuaValue key)
    {
        if (key.IsString)
        {
            return key.StringUnchecked.GetKeyedHash();
        }

        if (key.IsNumber)
        {
            var d = key.NumberUnchecked + 0.0;   // -0 and 0 are one key
            return Of(MemoryMarshal.AsBytes(new ReadOnlySpan<double>(in d)));
        }

        var identity = key.GetHashCode();
        return Of(MemoryMarshal.AsBytes(new ReadOnlySpan<int>(in identity)));
    }

    public static int Of(ReadOnlySpan<byte> bytes)
    {
        // The odd last byte joins by addition: for one length and one prefix, different last bytes give different hashes.
        var h = string.GetHashCode(MemoryMarshal.Cast<byte, char>(bytes));
        return (bytes.Length & 1) == 0 ? h : (h * 31) + bytes[^1] + 1;
    }
}
