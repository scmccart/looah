using System.Buffers.Binary;

namespace Looah;

/// <summary>
/// The engine's pseudo-random generator, which <c>math.random</c> draws from (add-table-and-math-libraries D5). Its
/// sequence depends only on the seed: the same on every platform, in every tier and in every run, and the same as
/// LuaJIT 2.1's <c>math.random</c> after <c>math.randomseed</c> with the same number. It never reads a clock or any
/// entropy, and it isn't cryptographically strong.
/// </summary>
/// <remarks>
/// <para>
/// The algorithm is a combined Tausworthe generator of four components with period about 2^223 (P. L'Ecuyer,
/// "Tables of maximally equidistributed combined LFSR generators", Mathematics of Computation 68, 1999), which is what
/// LuaJIT 2.1 uses. Each draw steps every component and takes 52 bits of their exclusive or as the fraction of a double
/// in [1, 2), less 1.
/// </para>
/// <para>Not thread-safe, like the engine that owns it.</para>
/// </remarks>
public sealed class LuaRandom
{
    /// <summary>The size in bytes of the state <see cref="SaveState"/> writes and <see cref="RestoreState"/> reads.</summary>
    public const int StateSize = 4 * sizeof(ulong);

    // Per component: k, the bits of state it uses (the most significant ones); q and s, the shifts of its recurrence.
    // L'Ecuyer's parameters for a maximally equidistributed combination of four components, k = 63, 58, 55, 47.
    private const int K0 = 63, Q0 = 31, S0 = 18;
    private const int K1 = 58, Q1 = 19, S1 = 28;
    private const int K2 = 55, Q2 = 24, S2 = 7;
    private const int K3 = 47, Q3 = 21, S3 = 8;

    private ulong _z0, _z1, _z2, _z3;

    /// <summary>Makes a generator seeded with <paramref name="seed"/>, as <see cref="Seed"/> seeds it.</summary>
    public LuaRandom(double seed = 0) => Seed(seed);

    /// <summary>
    /// Restarts the sequence from <paramref name="seed"/>, as <c>math.randomseed(seed)</c> does. Every double is a
    /// seed, including fractions, negative numbers, infinities and NaN; equal seeds give equal sequences.
    /// </summary>
    public void Seed(double seed)
    {
        // LuaJIT's mapping: each component's state is the bit pattern of the next value of d = d * pi + e, raised to at
        // least 2^(64 - k) so that its k used bits aren't all zero, which would stick at zero. Then ten steps to mix.
        // Every NaN seeds as the one x86-64 makes for 0/0, from which LuaJIT there seeds: a script's NaN reaches here as
        // LuaValue's one NaN, a host may pass any, and ARM64's 0/0 has another bit pattern. The sequence must be the
        // same on every platform.
        if (double.IsNaN(seed))
        {
            seed = BitConverter.UInt64BitsToDouble(0xFFF8_0000_0000_0000);
        }

        _z0 = NextSeedBits(ref seed, K0);
        _z1 = NextSeedBits(ref seed, K1);
        _z2 = NextSeedBits(ref seed, K2);
        _z3 = NextSeedBits(ref seed, K3);
        for (var i = 0; i < 10; i++)
        {
            Step();
        }
    }

    private static ulong NextSeedBits(ref double d, int k)
    {
        d = (d * Math.PI) + Math.E;
        var bits = BitConverter.DoubleToUInt64Bits(d);
        var least = 1UL << (64 - k);
        return bits < least ? bits + least : bits;
    }

    /// <summary>The next number of the sequence, in [0, 1), with 52 random bits.</summary>
    public double NextDouble()
    {
        // The 52 bits as the fraction of a double with exponent 0, in [1, 2); subtracting 1 is exact.
        var bits = (Step() & 0x000F_FFFF_FFFF_FFFFUL) | 0x3FF0_0000_0000_0000UL;
        return BitConverter.UInt64BitsToDouble(bits) - 1.0;
    }

    // Advances each component one step of its recurrence and returns the exclusive or of the four new states.
    private ulong Step()
    {
        _z0 = Advance(_z0, K0, Q0, S0);
        _z1 = Advance(_z1, K1, Q1, S1);
        _z2 = Advance(_z2, K2, Q2, S2);
        _z3 = Advance(_z3, K3, Q3, S3);
        return _z0 ^ _z1 ^ _z2 ^ _z3;
    }

    // One Tausworthe step on the k most significant bits of z: the new bits are the old ones shifted left by s (the top
    // k - s of them), followed by the feedback ((z << q) ^ z) >> (k - s).
    private static ulong Advance(ulong z, int k, int q, int s)
    {
        var mask = ulong.MaxValue << (64 - k);
        var feedback = ((z << q) ^ z) >> (k - s);
        return ((z & mask) << s) ^ feedback;
    }

    /// <summary>
    /// Writes the generator's state, <see cref="StateSize"/> bytes in a fixed little-endian layout that is the same on
    /// every platform, so a saved game can continue the sequence with <see cref="RestoreState"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="destination"/> isn't <see cref="StateSize"/> bytes long.</exception>
    public void SaveState(Span<byte> destination)
    {
        CheckLength(destination.Length, nameof(destination));
        BinaryPrimitives.WriteUInt64LittleEndian(destination, _z0);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..], _z1);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..], _z2);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[24..], _z3);
    }

    /// <summary>Continues the sequence from a state <see cref="SaveState"/> wrote, here or in another engine.</summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="source"/> isn't <see cref="StateSize"/> bytes long, or isn't a state the generator can be in (a
    /// component whose used bits are all zero). The generator is unchanged.
    /// </exception>
    public void RestoreState(ReadOnlySpan<byte> source)
    {
        CheckLength(source.Length, nameof(source));
        var z0 = BinaryPrimitives.ReadUInt64LittleEndian(source);
        var z1 = BinaryPrimitives.ReadUInt64LittleEndian(source[8..]);
        var z2 = BinaryPrimitives.ReadUInt64LittleEndian(source[16..]);
        var z3 = BinaryPrimitives.ReadUInt64LittleEndian(source[24..]);
        if (z0 >> (64 - K0) == 0 || z1 >> (64 - K1) == 0 || z2 >> (64 - K2) == 0 || z3 >> (64 - K3) == 0)
        {
            throw new ArgumentException("The bytes are not a saved generator state.", nameof(source));
        }

        (_z0, _z1, _z2, _z3) = (z0, z1, z2, z3);
    }

    private static void CheckLength(int length, string name)
    {
        if (length != StateSize)
        {
            throw new ArgumentException($"A generator state is {StateSize} bytes, not {length}.", name);
        }
    }
}
