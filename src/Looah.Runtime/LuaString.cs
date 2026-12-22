using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;

namespace Looah;

/// <summary>
/// A Lua string: an immutable sequence of bytes, which may hold zero bytes and needn't be UTF-8 (D-010). Its length is
/// in bytes. Two strings with the same bytes are equal and hash alike however they were made, but needn't be the same
/// object, so nothing may compare strings by reference except as a first check (design D2).
/// </summary>
public sealed class LuaString : LuaObject, IEquatable<LuaString>, IComparable<LuaString>
{
    /// <summary>The longest string whose hash is computed when it is made, and which an engine's cache may share.</summary>
    public const int ShortLength = 40;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly byte[] _bytes;

    // 0 until computed; a computed hash of 0 is stored as 1, so 0 always means "not yet".
    private int _hash;

    internal LuaString(byte[] bytes)
    {
        _bytes = bytes;
        if (bytes.Length <= ShortLength)
        {
            _hash = Hash(bytes);
        }
    }

    internal LuaString(byte[] bytes, int hash)
    {
        _bytes = bytes;
        _hash = hash;
    }

    /// <summary>The empty string.</summary>
    public static LuaString Empty { get; } = new([]);

    /// <summary>The length in bytes, as Lua's <c>#</c> gives it.</summary>
    public int Length => _bytes.Length;

    /// <summary>The byte at <paramref name="index"/>, counting from 0.</summary>
    public byte this[int index] => _bytes[index];

    /// <summary>Creates a string with a copy of <paramref name="bytes"/>. An engine can share short strings instead.</summary>
    public static LuaString Create(ReadOnlySpan<byte> bytes) => bytes.IsEmpty ? Empty : new(bytes.ToArray());

    /// <summary>Creates a string holding <paramref name="text"/> as UTF-8. A lone surrogate becomes U+FFFD.</summary>
    public static LuaString FromString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? Empty : new(Utf8.GetBytes(text));
    }

    /// <summary>The bytes, without copying.</summary>
    public ReadOnlySpan<byte> AsSpan() => _bytes;

    /// <summary>A copy of the bytes.</summary>
    public byte[] ToArray() => (byte[])_bytes.Clone();

    /// <summary>The string read as UTF-8, with U+FFFD for each byte sequence that isn't valid UTF-8.</summary>
    public override string ToString() => Utf8.GetString(_bytes);

    /// <summary>
    /// Converts the string to a number as Lua 5.1 does for <c>tonumber</c> and arithmetic: a decimal or hexadecimal
    /// numeral, <c>inf</c> or <c>nan</c>, with an optional sign and white space around it. The string ends at its first
    /// zero byte, as in PUC-Rio.
    /// </summary>
    /// <returns>False, with <paramref name="value"/> 0, if the string isn't a number.</returns>
    public bool TryParseNumber(out double value) => Frontend.LuaNumber.TryParseText(_bytes, out value);

    /// <summary>Whether both strings hold the same bytes.</summary>
    public bool Equals(LuaString? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return other is not null
            && _bytes.Length == other._bytes.Length
            && GetHashCode() == other.GetHashCode()
            && _bytes.AsSpan().SequenceEqual(other._bytes);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is LuaString other && Equals(other);

    /// <summary>A hash of every byte with a fixed seed, so it is the same in every process (design D3).</summary>
    public override int GetHashCode()
    {
        var h = _hash;
        return h != 0 ? h : _hash = Hash(_bytes);
    }

    /// <summary>Orders strings by unsigned byte value, a prefix first, as Lua's <c>&lt;</c> does in the C locale.</summary>
    public int CompareTo(LuaString? other) =>
        other is null ? 1 : _bytes.AsSpan().SequenceCompareTo(other._bytes);

    /// <summary>Whether the strings hold the same bytes.</summary>
    public static bool operator ==(LuaString? a, LuaString? b) => a is null ? b is null : a.Equals(b);

    /// <summary>Whether the strings hold different bytes.</summary>
    public static bool operator !=(LuaString? a, LuaString? b) => !(a == b);

    /// <inheritdoc/>
    public override LuaType Type => LuaType.String;

    /// <summary>Whether this string holds exactly <paramref name="bytes"/>, given their hash.</summary>
    internal bool ContentEquals(ReadOnlySpan<byte> bytes, int hash) =>
        _bytes.Length == bytes.Length && GetHashCode() == hash && bytes.SequenceEqual(_bytes);

    /// <summary>
    /// The string hash: every byte, eight at a time, with fixed constants (design D3). It never returns 0, which marks
    /// a hash not yet computed.
    /// </summary>
    internal static int Hash(ReadOnlySpan<byte> bytes)
    {
        const ulong Multiplier = 0x9E37_79B9_7F4A_7C15UL;
        var h = 0x243F_6A88_85A3_08D3UL ^ ((ulong)bytes.Length * Multiplier);
        var i = 0;
        for (; i + 8 <= bytes.Length; i += 8)
        {
            h = Mix(h ^ BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(i)), Multiplier);
        }

        if (i < bytes.Length)
        {
            ulong tail = 0;
            for (var j = bytes.Length - 1; j >= i; j--)
            {
                tail = (tail << 8) | bytes[j];
            }

            h = Mix(h ^ tail, Multiplier);
        }

        h ^= h >> 31;
        var result = (int)h ^ (int)(h >> 32);
        return result == 0 ? 1 : result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Mix(ulong h, ulong multiplier)
    {
        h *= multiplier;
        return h ^ (h >> 29);
    }
}
