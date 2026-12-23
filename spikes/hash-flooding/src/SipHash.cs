using System.Buffers.Binary;
using System.Numerics;

namespace HashFlooding;

/// <summary>SipHash with a 128-bit key, from its published description. (c) uses one compression and three final rounds.</summary>
public readonly struct SipHash(ulong k0, ulong k1, int compression = 1, int finalization = 3)
{
    public ulong Hash(ReadOnlySpan<byte> bytes)
    {
        var v0 = k0 ^ 0x736f6d6570736575UL;
        var v1 = k1 ^ 0x646f72616e646f6dUL;
        var v2 = k0 ^ 0x6c7967656e657261UL;
        var v3 = k1 ^ 0x7465646279746573UL;
        var i = 0;
        for (; i + 8 <= bytes.Length; i += 8)
        {
            Absorb(BinaryPrimitives.ReadUInt64LittleEndian(bytes[i..]), ref v0, ref v1, ref v2, ref v3);
        }

        var last = (ulong)bytes.Length << 56;
        for (var j = 0; i + j < bytes.Length; j++)
        {
            last |= (ulong)bytes[i + j] << (8 * j);
        }

        Absorb(last, ref v0, ref v1, ref v2, ref v3);
        v2 ^= 0xFF;
        for (var r = 0; r < finalization; r++)
        {
            Round(ref v0, ref v1, ref v2, ref v3);
        }

        return v0 ^ v1 ^ v2 ^ v3;
    }

    public int Hash32(ReadOnlySpan<byte> bytes)
    {
        var h = Hash(bytes);
        return (int)h ^ (int)(h >> 32);
    }

    private void Absorb(ulong word, ref ulong v0, ref ulong v1, ref ulong v2, ref ulong v3)
    {
        v3 ^= word;
        for (var r = 0; r < compression; r++)
        {
            Round(ref v0, ref v1, ref v2, ref v3);
        }

        v0 ^= word;
    }

    private static void Round(ref ulong v0, ref ulong v1, ref ulong v2, ref ulong v3)
    {
        v0 += v1;
        v1 = BitOperations.RotateLeft(v1, 13) ^ v0;
        v0 = BitOperations.RotateLeft(v0, 32);
        v2 += v3;
        v3 = BitOperations.RotateLeft(v3, 16) ^ v2;
        v0 += v3;
        v3 = BitOperations.RotateLeft(v3, 21) ^ v0;
        v2 += v1;
        v1 = BitOperations.RotateLeft(v1, 17) ^ v2;
        v2 = BitOperations.RotateLeft(v2, 32);
    }
}
