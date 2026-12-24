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

    /// <summary>UTF-8 without a byte-order mark, replacing what can't be encoded or decoded with U+FFFD.</summary>
    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly byte[] _bytes;

    // 0 until computed; a computed hash of 0 is stored as 1, so 0 always means "not yet".
    private int _hash;

    // Two values in what would be padding, so that a string is no larger for them. The low 8 bits: MemoryMark. The rest:
    // the keyed hash, 0 until computed. Engines on two threads may share a string and write this at once: one of the
    // values is then lost, which costs a computation or counts the string's size twice.
    private int _markAndKeyedHash;

    /// <summary>The last trace that visited this string, modulo 255 (<see cref="MemoryTrace"/>), or 0.</summary>
    internal byte MemoryMark
    {
        get => (byte)_markAndKeyedHash;
        set => _markAndKeyedHash = (_markAndKeyedHash & ~0xFF) | value;
    }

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

    /// <summary>A new short string whose hash is already known, or <see cref="Empty"/>.</summary>
    internal static LuaString CreateShort(ReadOnlySpan<byte> bytes, int hash) => bytes.IsEmpty ? Empty : new(bytes.ToArray(), hash);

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
    public bool TryParseNumber(out double value) => LuaEngine.TryParseNumber(_bytes, out value);

    /// <summary>Whether both strings hold the same bytes.</summary>
    public bool Equals(LuaString? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        // Hashes are compared only when both are known: computing one would read the bytes as often as comparing them.
        // They go first, since they are in the string objects and the lengths are behind another load.
        return other is not null
            && (_hash == 0 || other._hash == 0 || _hash == other._hash)
            && _bytes.Length == other._bytes.Length
            && _bytes.AsSpan().SequenceEqual(other._bytes);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is LuaString other && Equals(other);

    /// <summary>A hash of every byte with a fixed seed, so it is the same in every process (design D3).</summary>
    /// <remarks>
    /// A script can build any number of strings with one hash. looah's tables bound what that costs (D-082); a host's own
    /// <see cref="Dictionary{TKey, TValue}"/> with keys from a script does not, unless its comparer hashes them another way.
    /// </remarks>
    public override int GetHashCode()
    {
        var h = _hash;
        return h != 0 ? h : _hash = Hash(_bytes);
    }

    /// <summary>
    /// This string's <see cref="KeyedHash"/>, 24 bits of it: enough for a table of 16 million nodes. Computed at the first
    /// use and kept, as a script may look a long key up often.
    /// </summary>
    internal int GetKeyedHash()
    {
        var h = _markAndKeyedHash >>> 8;
        if (h == 0)
        {
            h = Math.Max(1, KeyedHash.Of(_bytes) >>> 8);
            _markAndKeyedHash = (h << 8) | MemoryMark;
        }

        return h;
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

    /// <summary>
    /// 2^64 divided by the golden ratio: the odd multiplier the string hash and the table hash (for other keys) mix with.
    /// Fixed, so hashes and traversal order are the same in every run (design D3).
    /// </summary>
    internal const ulong Multiplier = 0x9E37_79B9_7F4A_7C15UL;

    /// <summary>Whether this string holds exactly <paramref name="bytes"/>, given their hash.</summary>
    /// <remarks>Only for short strings, whose hash is always set: the hash is checked before the bytes are touched.</remarks>
    internal bool ContentEquals(ReadOnlySpan<byte> bytes, int hash) =>
        _hash == hash && _bytes.Length == bytes.Length && bytes.SequenceEqual(_bytes);

    /// <summary>
    /// The string hash: every byte, eight at a time, with fixed constants (design D3). It never returns 0, which marks
    /// a hash not yet computed.
    /// </summary>
    internal static int Hash(ReadOnlySpan<byte> bytes)
    {
        var h = 0x243F_6A88_85A3_08D3UL ^ ((ulong)bytes.Length * Multiplier);
        var i = 0;
        for (; i + 8 <= bytes.Length; i += 8)
        {
            h = Mix(h ^ BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(i)), Multiplier);
        }

        if (i < bytes.Length)
        {
            h = Mix(h ^ LastWord(bytes), Multiplier);
        }

        h ^= h >> 31;
        // Without this last multiply, names that end in a number make chains of up to 32 in a full table; with it, 10 (D-082).
        var result = (int)((ulong)((uint)h ^ (uint)(h >> 32)) * Multiplier >> 32);
        return result == 0 ? 1 : result;
    }

    /// <summary>
    /// The bytes after the last whole eight, of which there must be some, as a little-endian word filled up with zeros.
    /// Read from where they are, not through a stack buffer: with one, every call to <see cref="Hash"/> stalls (D-083).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong LastWord(ReadOnlySpan<byte> bytes)
    {
        var length = bytes.Length;
        if (length >= 8)
        {
            return BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(length - 8)) >> (8 * (8 - (length & 7)));
        }

        // The whole string, by reads that may overlap: the bytes they share land in the same place.
        if (length >= 4)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(bytes)
                | ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(length - 4)) << (8 * (length - 4)));
        }

        var middle = length >> 1;
        return bytes[0] | ((ulong)bytes[middle] << (8 * middle)) | ((ulong)bytes[length - 1] << (8 * (length - 1)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Mix(ulong h, ulong multiplier)
    {
        h *= multiplier;
        return h ^ (h >> 29);
    }
}
