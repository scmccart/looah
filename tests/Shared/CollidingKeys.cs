using System.Buffers.Binary;

namespace Looah.Tests;

/// <summary>
/// Keys built to collide under looah's fixed hashes, to test the defence against them (D-082). The runtime's string hash
/// is run backwards from the state before its last multiply, so equal states give equal hashes.
/// </summary>
/// <remarks>The NativeAOT harness compiles this file too, so it must not use xunit.</remarks>
internal static class CollidingKeys
{
    private const ulong Multiplier = 0x9E37_79B9_7F4A_7C15UL;
    private const ulong Seed = 0x243F_6A88_85A3_08D3UL;

    // The front end's FNV-1a, in the generators' build.
    private const uint FnvStart = 2166136261u, FnvPrime = 16777619u;

    /// <summary>8-byte strings that share one hash, a different one for each <paramref name="state"/>. There are 2^32 for each.</summary>
    public static byte[][] Strings(int count, int state = 1)
    {
        var inverse = Inverse(Multiplier);
        var keys = new byte[count][];
        for (var i = 0; i < count; i++)
        {
            var high = (uint)i;
            var h = ((ulong)high << 32) | (high ^ (uint)state);
            h = Unshift(h, 31);
            h = Unshift(h, 29) * inverse;
            keys[i] = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(keys[i], h ^ Seed ^ unchecked(8 * Multiplier));
        }

        return keys;
    }

    /// <summary>The hash of every string <see cref="Strings"/> gives for a state.</summary>
    public static int HashOfState(int state) => (int)(((uint)state * Multiplier) >> 32);

    /// <summary>
    /// 2^<paramref name="bits"/> strings of 16 bytes per bit that share one hash, as a script would make them, whatever
    /// seed the hash started from: each block comes in two forms that leave its state alike.
    /// </summary>
    public static byte[][] LongStrings(int bits)
    {
        byte[] a = [.. "aaaaaaaaaaaaaaaa"u8];
        byte[] b = [.. "aaaaaaa"u8, 225, .. "aaaa"u8, .. "eaa"u8, 225];
        return [.. Enumerable.Range(0, 1 << bits).Select(i => Enumerable.Range(0, bits).SelectMany(bit => (i >> bit & 1) == 0 ? a : b).ToArray())];
    }

    /// <summary>Fractions that share one table hash: both halves of the bits change alike, and the fold cancels them. At most 2^20.</summary>
    public static double[] Fractions(int count) => [.. Enumerable.Range(1, count).Select(i => 1 + (i * 4294967297.0 / 4503599627370496.0))];

    /// <summary>The same for whole numbers. At most 2^20.</summary>
    public static double[] WholeNumbers(int count) => [.. Enumerable.Range(0, count).Select(i => 4503599627370496.0 + (i * 4294967297.0))];

    /// <summary>
    /// Lua names that share one FNV-1a hash. A birthday search: each stage finds two blocks of letters that lead from one
    /// state to one state, and a name picks one of each pair.
    /// </summary>
    public static string[] Names(int count)
    {
        const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var state = FnvStart;
        var pairs = new List<(string A, string B)>();
        Span<char> block = stackalloc char[5];
        for (var reach = 1; reach < count; reach *= 2)
        {
            var seen = new Dictionary<uint, string>();
            for (long n = 0; ; n++)
            {
                // Every block once, in a scattered order: neighbouring ones rarely collide. 52^5 has no factor in common
                // with the odd multiplier, which is a prime.
                var h = state;
                var rest = n * 2_654_435_761 % 380_204_032;
                for (var i = 0; i < block.Length; i++, rest /= Letters.Length)
                {
                    block[i] = Letters[(int)(rest % Letters.Length)];
                    h = (h ^ block[i]) * FnvPrime;
                }

                var text = new string(block);
                if (!seen.TryAdd(h, text))
                {
                    pairs.Add((seen[h], text));
                    state = h;
                    break;
                }
            }
        }

        return [.. Enumerable.Range(0, count).Select(i => string.Concat(pairs.Select((p, stage) => (i >> stage & 1) == 0 ? p.A : p.B)))];
    }

    // Undoes h ^= h >> shift.
    private static ulong Unshift(ulong h, int shift)
    {
        var x = h;
        for (var i = shift; i < 64; i += shift)
        {
            x = h ^ (x >> shift);
        }

        return x;
    }

    // Newton's iteration: each step doubles the correct low bits.
    private static ulong Inverse(ulong odd)
    {
        var x = odd;
        for (var i = 0; i < 6; i++)
        {
            x *= 2 - (odd * x);
        }

        return x;
    }
}
