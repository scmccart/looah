using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Looah.Spikes.Values;

/// <summary>
/// One Lua string representation. Lua strings are 8-bit clean byte sequences:
/// <c>#s</c> counts bytes and <c>string.byte</c> returns bytes. .NET text crosses
/// the boundary as UTF-8.
/// </summary>
public interface ILuaStringRep<TSelf> : IEquatable<TSelf>
    where TSelf : IEquatable<TSelf>, ILuaStringRep<TSelf>
{
    static abstract string Name { get; }

    static abstract TSelf FromBytes(ReadOnlySpan<byte> bytes);

    static abstract TSelf FromDotNet(string s);

    static abstract string ToDotNet(TSelf s);

    /// <summary>Lua's <c>#s</c>.</summary>
    static abstract int Length(TSelf s);

    static abstract byte ByteAt(TSelf s, int index);

    static abstract TSelf Concat(TSelf a, TSelf b);

    static abstract byte[] ToBytes(TSelf s);
}

/// <summary>
/// A .NET <see cref="string"/> where each char holds one byte (Latin-1 mapping).
/// Accurate: all 256 byte values survive and <c>Length</c> is the byte count.
/// The cost moves to interop: .NET text must be transcoded to UTF-8 bytes and widened.
/// </summary>
public readonly struct Latin1String(string chars) : ILuaStringRep<Latin1String>
{
    private readonly string _chars = chars;

    public static string Name => "string (Latin-1 bytes)";

    public static Latin1String FromBytes(ReadOnlySpan<byte> bytes) => new(Encoding.Latin1.GetString(bytes));

    public static Latin1String FromDotNet(string s)
    {
        var max = Encoding.UTF8.GetMaxByteCount(s.Length);
        byte[]? rented = null;
        var buf = max <= 512 ? stackalloc byte[max] : (rented = ArrayPool<byte>.Shared.Rent(max));
        var n = Encoding.UTF8.GetBytes(s, buf);
        var result = new Latin1String(Encoding.Latin1.GetString(buf[..n]));
        if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        return result;
    }

    public static string ToDotNet(Latin1String s)
    {
        var bytes = s._chars.Length <= 512 ? stackalloc byte[s._chars.Length] : new byte[s._chars.Length];
        Encoding.Latin1.GetBytes(s._chars, bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    public static int Length(Latin1String s) => s._chars.Length;

    public static byte ByteAt(Latin1String s, int index) => (byte)s._chars[index];

    public static Latin1String Concat(Latin1String a, Latin1String b) => new(string.Concat(a._chars, b._chars));

    public static byte[] ToBytes(Latin1String s) => Encoding.Latin1.GetBytes(s._chars);

    public bool Equals(Latin1String other) => string.Equals(_chars, other._chars, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is Latin1String o && Equals(o);

    public override int GetHashCode() => _chars.GetHashCode();
}

/// <summary>
/// A plain UTF-16 .NET string used as-is. Fastest interop, but inaccurate:
/// <c>#"é"</c> is 1 instead of 2 and invalid UTF-8 bytes are replaced. Kept only
/// as a reference point; it fails the accuracy gate.
/// </summary>
public readonly struct Utf16String(string s) : ILuaStringRep<Utf16String>
{
    private readonly string _s = s;

    public static string Name => "string (UTF-16, inaccurate)";

    public static Utf16String FromBytes(ReadOnlySpan<byte> bytes) => new(Encoding.UTF8.GetString(bytes));

    public static Utf16String FromDotNet(string s) => new(s);

    public static string ToDotNet(Utf16String s) => s._s;

    public static int Length(Utf16String s) => s._s.Length;

    public static byte ByteAt(Utf16String s, int index) => (byte)s._s[index];

    public static Utf16String Concat(Utf16String a, Utf16String b) => new(string.Concat(a._s, b._s));

    public static byte[] ToBytes(Utf16String s) => Encoding.UTF8.GetBytes(s._s);

    public bool Equals(Utf16String other) => string.Equals(_s, other._s, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is Utf16String o && Equals(o);

    public override int GetHashCode() => _s.GetHashCode();
}

/// <summary>A byte array with a lazily cached hash. Not interned: equality compares contents.</summary>
public sealed class ByteString : ILuaStringRep<ByteString>
{
    internal readonly byte[] Bytes;
    private int _hash;

    internal ByteString(byte[] bytes) => Bytes = bytes;

    public static string Name => "byte string";

    public static ByteString FromBytes(ReadOnlySpan<byte> bytes) => new(bytes.ToArray());

    public static ByteString FromDotNet(string s) => new(Encoding.UTF8.GetBytes(s));

    public static string ToDotNet(ByteString s) => Encoding.UTF8.GetString(s.Bytes);

    public static int Length(ByteString s) => s.Bytes.Length;

    public static byte ByteAt(ByteString s, int index) => s.Bytes[index];

    public static ByteString Concat(ByteString a, ByteString b)
    {
        var r = GC.AllocateUninitializedArray<byte>(a.Bytes.Length + b.Bytes.Length);
        a.Bytes.CopyTo(r, 0);
        b.Bytes.CopyTo(r, a.Bytes.Length);
        return new(r);
    }

    public static byte[] ToBytes(ByteString s) => s.Bytes;

    internal static int HashOf(ReadOnlySpan<byte> bytes)
    {
        var h = new HashCode();
        h.AddBytes(bytes);
        var v = h.ToHashCode();
        return v == 0 ? 1 : v;
    }

    public override int GetHashCode()
    {
        var h = _hash;
        if (h == 0) _hash = h = HashOf(Bytes);
        return h;
    }

    public bool Equals(ByteString? other) =>
        ReferenceEquals(this, other) ||
        (other is not null && other.GetHashCode() == GetHashCode() && Bytes.AsSpan().SequenceEqual(other.Bytes));

    public override bool Equals(object? obj) => Equals(obj as ByteString);
}

/// <summary>
/// An interned byte string: one instance per distinct content, so equality is a
/// reference comparison and the hash is computed once at creation. Building a
/// string (concat, from .NET text) looks the content up by span first and only
/// allocates when it's new. The intern table here is strong (it leaks); a real
/// one would be weak and per-state.
/// </summary>
public sealed class InternedString : ILuaStringRep<InternedString>
{
    private static readonly Dictionary<InternedString, InternedString> Table = new(new Comparer());
    private static readonly Dictionary<InternedString, InternedString>.AlternateLookup<ReadOnlySpan<byte>> Lookup =
        Table.GetAlternateLookup<ReadOnlySpan<byte>>();

    private readonly byte[] _bytes;
    private readonly int _hash;

    private InternedString(byte[] bytes, int hash)
    {
        _bytes = bytes;
        _hash = hash;
    }

    public static string Name => "interned byte string";

    public static int InternedCount => Table.Count;

    public static InternedString FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (Lookup.TryGetValue(bytes, out var existing)) return existing;
        var s = new InternedString(bytes.ToArray(), ByteString.HashOf(bytes));
        Table.Add(s, s);
        return s;
    }

    public static InternedString FromDotNet(string s)
    {
        var max = Encoding.UTF8.GetMaxByteCount(s.Length);
        byte[]? rented = null;
        var buf = max <= 512 ? stackalloc byte[max] : (rented = ArrayPool<byte>.Shared.Rent(max));
        var n = Encoding.UTF8.GetBytes(s, buf);
        var r = FromBytes(buf[..n]);
        if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        return r;
    }

    public static string ToDotNet(InternedString s) => Encoding.UTF8.GetString(s._bytes);

    public static int Length(InternedString s) => s._bytes.Length;

    public static byte ByteAt(InternedString s, int index) => s._bytes[index];

    public static InternedString Concat(InternedString a, InternedString b)
    {
        var len = a._bytes.Length + b._bytes.Length;
        byte[]? rented = null;
        var buf = len <= 512 ? stackalloc byte[len] : (rented = ArrayPool<byte>.Shared.Rent(len));
        a._bytes.CopyTo(buf);
        b._bytes.CopyTo(buf[a._bytes.Length..]);
        var r = FromBytes(buf[..len]);
        if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        return r;
    }

    public static byte[] ToBytes(InternedString s) => s._bytes;

    public bool Equals(InternedString? other) => ReferenceEquals(this, other);

    public override bool Equals(object? obj) => ReferenceEquals(this, obj);

    public override int GetHashCode() => _hash;

    private sealed class Comparer : IEqualityComparer<InternedString>, IAlternateEqualityComparer<ReadOnlySpan<byte>, InternedString>
    {
        public bool Equals(InternedString? x, InternedString? y) =>
            ReferenceEquals(x, y) || (x is not null && y is not null && x._hash == y._hash && x._bytes.AsSpan().SequenceEqual(y._bytes));

        public int GetHashCode(InternedString obj) => obj._hash;

        public bool Equals(ReadOnlySpan<byte> alternate, InternedString other) => alternate.SequenceEqual(other._bytes);

        public int GetHashCode(ReadOnlySpan<byte> alternate) => ByteString.HashOf(alternate);

        public InternedString Create(ReadOnlySpan<byte> alternate) => new(alternate.ToArray(), ByteString.HashOf(alternate));
    }
}

/// <summary>
/// Bytes are the source of truth (like <see cref="ByteString"/>); the .NET string
/// is created on first use for interop and cached.
/// </summary>
public sealed class HybridString : ILuaStringRep<HybridString>
{
    private readonly ByteString _bytes;
    private string? _dotnet;

    private HybridString(ByteString bytes, string? dotnet)
    {
        _bytes = bytes;
        _dotnet = dotnet;
    }

    public static string Name => "hybrid (bytes + cached string)";

    public static HybridString FromBytes(ReadOnlySpan<byte> bytes) => new(ByteString.FromBytes(bytes), null);

    public static HybridString FromDotNet(string s) => new(ByteString.FromDotNet(s), s);

    public static string ToDotNet(HybridString s) => s._dotnet ??= ByteString.ToDotNet(s._bytes);

    public static int Length(HybridString s) => s._bytes.Bytes.Length;

    public static byte ByteAt(HybridString s, int index) => s._bytes.Bytes[index];

    public static HybridString Concat(HybridString a, HybridString b) => new(ByteString.Concat(a._bytes, b._bytes), null);

    public static byte[] ToBytes(HybridString s) => s._bytes.Bytes;

    public bool Equals(HybridString? other) => other is not null && _bytes.Equals(other._bytes);

    public override bool Equals(object? obj) => Equals(obj as HybridString);

    public override int GetHashCode() => _bytes.GetHashCode();
}
