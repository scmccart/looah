using System.Runtime.InteropServices;
using Looah.Frontend;

namespace Looah;

/// <summary>
/// Hashes a script can't predict, keyed by .NET's random per-process secret. Used once a script's keys have collided too
/// often under the fixed hash (D-082).
/// </summary>
/// <remarks>
/// It differs between processes, so it must never decide an order a script can see. <c>string.GetHashCode</c> is keyed
/// under the JIT and NativeAOT; <c>HashFloodingTests</c> and the AOT harness check that two processes differ.
/// </remarks>
internal static class KeyedHash
{
    /// <summary>
    /// The most keys the fixed hash may chain. Honest tables rarely reach it, but some do (<c>x * 2^32 + y</c> as a key),
    /// so passing it must cost a script nothing but another order.
    /// </summary>
    public const int MaxChain = 32;

    /// <summary>The hash of a key that isn't nil. Equal keys hash alike.</summary>
    public static int Of(LuaValue key)
    {
        if (key.IsString)
        {
            return key.StringUnchecked.GetKeyedHash();
        }

        if (key.IsNumber)
        {
            return ByteText.Hash(key.NumberUnchecked);   // -0 and 0 are one key
        }

        var identity = key.GetHashCode();
        return Of(MemoryMarshal.AsBytes(new ReadOnlySpan<int>(in identity)));
    }

    /// <summary>The hash of a string's bytes: the front end's, so that it is written once.</summary>
    public static int Of(ReadOnlySpan<byte> bytes) => ByteText.Hash(bytes);
}
