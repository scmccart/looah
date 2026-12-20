using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah.Spikes.Values;

/// <summary>
/// Layout A, 16 bytes: <c>{object? Ref; double Num}</c>. The type comes from
/// <c>Ref</c>: null is nil, shared sentinels mark number, true, false and
/// (for 5.4) integer; anything else is a reference value.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ValueA : IValueOps<ValueA>
{
    private static readonly object NumberTag = new Sentinel("number");
    private static readonly object TrueTag = new Sentinel("true");
    private static readonly object FalseTag = new Sentinel("false");
    private static readonly object IntTag = new Sentinel("integer");

    private readonly object? _ref;
    private readonly double _num;

    private ValueA(object? r, double n)
    {
        _ref = r;
        _num = n;
    }

    public static string Name => "A {ref,double} 16B";

    public static ValueA Nil => default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueA FromBool(bool b) => new(b ? TrueTag : FalseTag, 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueA FromNumber(double d) => new(NumberTag, d);

    public static ValueA FromRef(object o) => new(o, 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNumber(in ValueA v) => ReferenceEquals(v._ref, NumberTag);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double AsNumber(in ValueA v) => v._num;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTruthy(in ValueA v) => v._ref is not null && !ReferenceEquals(v._ref, FalseTag);

    public static LuaType TypeOf(in ValueA v)
    {
        var r = v._ref;
        if (r is null) return LuaType.Nil;
        if (ReferenceEquals(r, NumberTag)) return LuaType.Number;
        if (ReferenceEquals(r, TrueTag) || ReferenceEquals(r, FalseTag)) return LuaType.Boolean;
        if (ReferenceEquals(r, IntTag)) return LuaType.Integer;
        return ValueRules.RefType(r);
    }

    public static object? AsRef(in ValueA v) => v._ref is Sentinel ? null : v._ref;

    public static ValueA FromInt64(long l) => new(IntTag, BitConverter.Int64BitsToDouble(l));

    public static bool IsInt64(in ValueA v) => ReferenceEquals(v._ref, IntTag);

    public static long AsInt64(in ValueA v) => BitConverter.DoubleToInt64Bits(v._num);

    public bool Equals(ValueA other)
    {
        if (ReferenceEquals(_ref, NumberTag)) return ReferenceEquals(other._ref, NumberTag) && _num == other._num;
        if (ReferenceEquals(_ref, IntTag)) return ReferenceEquals(other._ref, IntTag) && AsInt64(this) == AsInt64(other);
        return ValueRules.RefEquals(_ref, other._ref);
    }

    public override bool Equals(object? obj) => obj is ValueA v && Equals(v);

    public override int GetHashCode()
    {
        if (ReferenceEquals(_ref, NumberTag)) return ValueRules.NumberHash(_num);
        if (_ref is null) return 0;
        if (ReferenceEquals(_ref, IntTag)) return AsInt64(this).GetHashCode();
        return ValueRules.RefHash(_ref);
    }
}

/// <summary>Layout B, 24 bytes with padding: an explicit tag byte, a double and a reference.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ValueB : IValueOps<ValueB>
{
    private readonly object? _ref;
    private readonly double _num;
    private readonly LuaType _tag;

    private ValueB(LuaType tag, double n, object? r)
    {
        _tag = tag;
        _num = n;
        _ref = r;
    }

    public static string Name => "B {tag,double,ref} 24B";

    public static ValueB Nil => default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueB FromBool(bool b) => new(LuaType.Boolean, b ? 1 : 0, null);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueB FromNumber(double d) => new(LuaType.Number, d, null);

    public static ValueB FromRef(object o) => new(ValueRules.RefType(o), 0, o);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNumber(in ValueB v) => v._tag == LuaType.Number;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double AsNumber(in ValueB v) => v._num;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTruthy(in ValueB v) => v._tag > LuaType.Boolean || (v._tag == LuaType.Boolean && v._num != 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaType TypeOf(in ValueB v) => v._tag;

    public static object? AsRef(in ValueB v) => v._ref;

    public static ValueB FromInt64(long l) => new(LuaType.Integer, BitConverter.Int64BitsToDouble(l), null);

    public static bool IsInt64(in ValueB v) => v._tag == LuaType.Integer;

    public static long AsInt64(in ValueB v) => BitConverter.DoubleToInt64Bits(v._num);

    public bool Equals(ValueB other)
    {
        if (_tag != other._tag) return false;
        return _tag switch
        {
            LuaType.Nil => true,
            LuaType.Number or LuaType.Boolean => _num == other._num,
            LuaType.Integer => AsInt64(this) == AsInt64(other),
            _ => ValueRules.RefEquals(_ref, other._ref),
        };
    }

    public override bool Equals(object? obj) => obj is ValueB v && Equals(v);

    public override int GetHashCode() => _tag switch
    {
        LuaType.Nil => 0,
        LuaType.Number => ValueRules.NumberHash(_num),
        LuaType.Boolean => _num != 0 ? 1 : 2,
        LuaType.Integer => AsInt64(this).GetHashCode(),
        _ => ValueRules.RefHash(_ref!),
    };
}

/// <summary>
/// Layout C, 16 bytes: <c>{object? Ref; ulong Bits}</c>. Scalars are NaN-boxed in
/// <c>Bits</c>, stored XOR <see cref="Key"/> so that all-zero bits (the default)
/// decode to the nil tag. NaNs are canonicalised on the way in, so negative NaN
/// payloads are free to serve as tags. <c>Ref</c> is non-null only for references.
/// A full 64-bit integer doesn't fit in a NaN payload (51 bits), so a 5.4 integer
/// keeps its raw bits in <c>Bits</c> and is marked by a sentinel in <c>Ref</c>.
/// In a 5.4 mode, <see cref="IsNumber"/> would then also have to check <c>Ref</c>;
/// this 5.1 spike doesn't pay that cost, so integers are only reachable through
/// <see cref="IsInt64"/> and <see cref="TypeOf"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ValueC : IValueOps<ValueC>
{
    // Decoded tag patterns: negative quiet NaNs with a non-zero payload. Canonical NaN is 0x7FF8_0000_0000_0000.
    private const ulong TagBase = 0xFFF8_0000_0000_0000UL;
    private const ulong NilTag = TagBase | 1;
    private const ulong FalseTag = TagBase | 2;
    private const ulong TrueTag = TagBase | 3;
    private const ulong RefTag = TagBase | 4;
    private const ulong Key = NilTag; // stored = decoded ^ Key, so nil is stored as 0
    private const ulong CanonicalNaN = 0x7FF8_0000_0000_0000UL;
    private static readonly object IntTag = new Sentinel("integer");

    private readonly object? _ref;
    private readonly ulong _bits;

    private ValueC(object? r, ulong decoded)
    {
        _ref = r;
        _bits = decoded ^ Key;
    }

    private ulong Decoded => _bits ^ Key;

    public static string Name => "C {ref,nan-boxed} 16B";

    public static ValueC Nil => default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueC FromBool(bool b) => new(null, b ? TrueTag : FalseTag);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueC FromNumber(double d) =>
        new(null, double.IsNaN(d) ? CanonicalNaN : BitConverter.DoubleToUInt64Bits(d));

    public static ValueC FromRef(object o) => new(o, RefTag);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNumber(in ValueC v) => v.Decoded <= TagBase;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double AsNumber(in ValueC v) => BitConverter.UInt64BitsToDouble(v.Decoded);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTruthy(in ValueC v) => v._bits != 0 && v.Decoded != FalseTag;

    public static LuaType TypeOf(in ValueC v)
    {
        if (v._ref is not null)
            return ReferenceEquals(v._ref, IntTag) ? LuaType.Integer : ValueRules.RefType(v._ref);
        var d = v.Decoded;
        if (d <= TagBase) return LuaType.Number;
        return d switch
        {
            NilTag => LuaType.Nil,
            FalseTag or TrueTag => LuaType.Boolean,
            _ => LuaType.Nil,
        };
    }

    public static object? AsRef(in ValueC v) => v._ref is Sentinel ? null : v._ref;

    // Integers: Ref = IntTag marks them; Bits holds the raw integer (not XOR-decoded as a double).
    public static ValueC FromInt64(long l) => new(IntTag, (ulong)l);

    public static bool IsInt64(in ValueC v) => ReferenceEquals(v._ref, IntTag);

    public static long AsInt64(in ValueC v) => (long)v.Decoded;

    public bool Equals(ValueC other)
    {
        if (ReferenceEquals(_ref, IntTag)) return ReferenceEquals(other._ref, IntTag) && _bits == other._bits;
        if (_ref is null && IsNumber(this)) return IsNumber(other) && AsNumber(this) == AsNumber(other);
        if (_ref is null) return other._ref is null && _bits == other._bits;
        return ValueRules.RefEquals(_ref, other._ref);
    }

    public override bool Equals(object? obj) => obj is ValueC v && Equals(v);

    public override int GetHashCode()
    {
        if (ReferenceEquals(_ref, IntTag)) return AsInt64(this).GetHashCode();
        if (_ref is null && IsNumber(this)) return ValueRules.NumberHash(AsNumber(this));
        if (_ref is null) return (int)_bits;
        return ValueRules.RefHash(_ref);
    }
}

/// <summary>
/// Layout D, 8 bytes: object references only. nil is null, booleans are shared
/// boxed objects, numbers are boxed doubles with a cache for integral values
/// from -128 to 1023.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ValueD : IValueOps<ValueD>
{
    private const int CacheMin = -128;
    private const int CacheMax = 1023;
    private static readonly object TrueObj = true;
    private static readonly object FalseObj = false;
    private static readonly object[] NumberCache = CreateCache();

    private readonly object? _o;

    private ValueD(object? o) => _o = o;

    private static object[] CreateCache()
    {
        var c = new object[CacheMax - CacheMin + 1];
        for (var i = 0; i < c.Length; i++) c[i] = (double)(i + CacheMin);
        return c;
    }

    public static string Name => "D object-only 8B";

    public static ValueD Nil => default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueD FromBool(bool b) => new(b ? TrueObj : FalseObj);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueD FromNumber(double d)
    {
        var i = (int)d;
        if (i == d && i >= CacheMin && i <= CacheMax && !(d == 0 && double.IsNegative(d)))
            return new(NumberCache[i - CacheMin]);
        return new(d);
    }

    public static ValueD FromRef(object o) => new(o);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNumber(in ValueD v) => v._o is double;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double AsNumber(in ValueD v) => Unsafe.Unbox<double>(v._o!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTruthy(in ValueD v) => v._o is not null && !ReferenceEquals(v._o, FalseObj);

    public static LuaType TypeOf(in ValueD v) => v._o switch
    {
        null => LuaType.Nil,
        double => LuaType.Number,
        bool => LuaType.Boolean,
        long => LuaType.Integer,
        var o => ValueRules.RefType(o),
    };

    public static object? AsRef(in ValueD v) => v._o is double or bool or long ? null : v._o;

    public static ValueD FromInt64(long l) => new(l);

    public static bool IsInt64(in ValueD v) => v._o is long;

    public static long AsInt64(in ValueD v) => (long)v._o!;

    public bool Equals(ValueD other) => _o switch
    {
        double d => other._o is double e && d == e,
        long l => other._o is long m && l == m,
        bool b => other._o is bool c && b == c,
        _ => ValueRules.RefEquals(_o, other._o),
    };

    public override bool Equals(object? obj) => obj is ValueD v && Equals(v);

    public override int GetHashCode() => _o switch
    {
        null => 0,
        double d => ValueRules.NumberHash(d),
        long l => l.GetHashCode(),
        bool b => b ? 1 : 2,
        var o => ValueRules.RefHash(o),
    };
}
