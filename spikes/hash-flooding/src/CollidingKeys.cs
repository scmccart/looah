using System.Buffers.Binary;

namespace HashFlooding;

/// <summary>
/// Keys that collide under looah's hashes as they are on 6bcd705. For testing looah's own defence: keep it in this spike
/// and in tests.
/// </summary>
public static class CollidingKeys
{
    private const ulong Multiplier = 0x9E37_79B9_7F4A_7C15UL;
    private const ulong Seed = 0x243F_6A88_85A3_08D3UL;
    private const ulong Top = 1UL << 63;

    // What flipping a word's top bit does to the state after Mix: the odd multiply keeps it the top bit, and the
    // shift copies it to bit 34. So the difference is certain, and is the same for every seed.
    private const ulong AfterMix = Top | (Top >> 29);

    /// <summary>The product's string hash with its start value as a parameter: approach (b) is this with a host's seed.</summary>
    public static int Hash(ReadOnlySpan<byte> bytes, ulong seed = Seed)
    {
        var h = seed ^ ((ulong)bytes.Length * Multiplier);
        var i = 0;
        for (; i + 8 <= bytes.Length; i += 8)
        {
            h = Mix(h ^ BinaryPrimitives.ReadUInt64LittleEndian(bytes[i..]));
        }

        if (i < bytes.Length)
        {
            Span<byte> word = stackalloc byte[8];
            word.Clear();
            bytes[i..].CopyTo(word);
            h = Mix(h ^ BinaryPrimitives.ReadUInt64LittleEndian(word));
        }

        h ^= h >> 31;
        var result = (int)h ^ (int)(h >> 32);
        return result == 0 ? 1 : result;
    }

    /// <summary>One more multiply on the finished hash, to see how much of honest names' clustering is the hash's own weakness.</summary>
    public static int Finish(int hash) => (int)(((uint)hash * Multiplier) >> 32);

    /// <summary>
    /// 8-byte strings whose whole 32-bit hash is <paramref name="target"/> under a known seed: the hash run backwards,
    /// about 10 ns a key. There are 2^32 of them for every target.
    /// </summary>
    public static byte[][] KnownSeed(int count, int target, ulong seed = Seed)
    {
        var inverse = Inverse(Multiplier);
        var keys = new byte[count][];
        for (var i = 0; i < count; i++)
        {
            var hi = (uint)i;
            var h = ((ulong)hi << 32) | (hi ^ (uint)target);
            h = Unshift(h, 31);
            h = Unshift(h, 29) * inverse;
            keys[i] = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(keys[i], h ^ seed ^ unchecked(8 * Multiplier));
        }

        return keys;
    }

    /// <summary>
    /// 2^<paramref name="bits"/> strings of 16 * bits bytes that share one hash whatever the seed is. Each 16-byte block
    /// comes in two forms that leave the state alike, so no secret start value helps this hash.
    /// </summary>
    public static byte[][] AnySeed(int bits)
    {
        var keys = new byte[1 << bits][];
        for (var i = 0; i < keys.Length; i++)
        {
            var key = new byte[16 * bits];
            key.AsSpan().Fill((byte)'a');
            for (var b = 0; b < bits; b++)
            {
                if ((i >> b & 1) != 0)
                {
                    Flip(key.AsSpan(b * 16), Top);
                    Flip(key.AsSpan((b * 16) + 8), AfterMix);
                }
            }

            keys[i] = key;
        }

        return keys;
    }

    /// <summary>Numbers that share one table hash: both halves of the bits change alike, and the fold cancels them. At most 2^20.</summary>
    public static double[] Doubles(int count) => [.. Enumerable.Range(0, count).Select(i => 1 + (i * 4294967297.0 / 4503599627370496.0))];

    /// <summary>The same for whole numbers. At most 2^20.</summary>
    public static double[] Integers(int count) => [.. Enumerable.Range(0, count).Select(i => 4503599627370496.0 + (i * 4294967297.0))];

    /// <summary>
    /// Lua names that share the low <paramref name="bits"/> bits of FNV-1a, the front end's hash, which depend only on
    /// the state's low bits. One path through a birthday search: each stage finds two blocks that lead to one state.
    /// </summary>
    public static string[] Names(int count, int bits = 32)
    {
        var mask = bits == 32 ? uint.MaxValue : (1u << bits) - 1;
        var state = 2166136261u;
        Span<char> block = stackalloc char[5];
        var stages = (int)Math.Ceiling(Math.Log2(count));
        var pairs = new (string A, string B)[stages];
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
        for (var s = 0; s < stages; s++)
        {
            var seen = new Dictionary<uint, string>();
            for (var n = 0; ; n++)
            {
                var h = state;
                for (int i = 0, rest = n; i < 5; i++, rest /= alphabet.Length)
                {
                    block[i] = alphabet[rest % alphabet.Length];
                    h = (h ^ block[i]) * 16777619u;
                }

                var text = new string(block);
                if (!seen.TryAdd(h & mask, text))
                {
                    pairs[s] = (seen[h & mask], text);
                    state = h & mask;
                    break;
                }
            }
        }

        return [.. Enumerable.Range(0, count).Select(i => string.Concat(pairs.Select((p, s) => (i >> s & 1) == 0 ? p.A : p.B)))];
    }

    private static ulong Mix(ulong h)
    {
        h *= Multiplier;
        return h ^ (h >> 29);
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

    private static void Flip(Span<byte> at, ulong difference) =>
        BinaryPrimitives.WriteUInt64LittleEndian(at, BinaryPrimitives.ReadUInt64LittleEndian(at) ^ difference);
}
