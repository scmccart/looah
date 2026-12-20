using System.Globalization;
using System.Runtime.CompilerServices;

namespace MiniVm;

public enum LuaType : byte
{
    Nil,
    Boolean,
    Number,
    String,
    Table,
    Function,
}

/// <summary>
/// Layout C from the value spike (D-009): 16 bytes, scalars NaN-boxed in <c>_bits</c>
/// (stored XOR <see cref="Key"/> so <c>default</c> is nil), references in <c>_ref</c>.
/// Strings are .NET strings here; byte strings and interning (D-010) are left to M1.
/// </summary>
public readonly struct Value : IEquatable<Value>
{
    private const ulong TagBase = 0xFFF8_0000_0000_0000UL;
    private const ulong NilTag = TagBase | 1;
    private const ulong FalseTag = TagBase | 2;
    private const ulong TrueTag = TagBase | 3;
    private const ulong RefTag = TagBase | 4;
    private const ulong Key = NilTag;
    private const ulong CanonicalNaN = 0x7FF8_0000_0000_0000UL;

    private readonly object? _ref;
    private readonly ulong _bits;

    private Value(object? r, ulong decoded)
    {
        _ref = r;
        _bits = decoded ^ Key;
    }

    public static Value Nil => default;

    public static readonly Value True = new(null, TrueTag);
    public static readonly Value False = new(null, FalseTag);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value FromNumber(double d) => new(null, double.IsNaN(d) ? CanonicalNaN : BitConverter.DoubleToUInt64Bits(d));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value FromBool(bool b) => new(null, b ? TrueTag : FalseTag);

    public static Value FromObject(object? o) => o is null ? default : new(o, RefTag);

    public static implicit operator Value(double d) => FromNumber(d);

    public static implicit operator Value(string s) => FromObject(s);

    public static implicit operator Value(bool b) => FromBool(b);

    public static implicit operator Value(LuaTable t) => FromObject(t);

    public static implicit operator Value(LuaFunction f) => FromObject(f);

    public bool IsNumber
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_bits ^ Key) <= TagBase;
    }

    /// <summary>The number; only meaningful when <see cref="IsNumber"/>.</summary>
    public double Number
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => BitConverter.UInt64BitsToDouble(_bits ^ Key);
    }

    public bool IsNil
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _bits == 0;
    }

    public bool IsTruthy
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _bits != 0 && (_bits ^ Key) != FalseTag;
    }

    public object? Ref => _ref;

    public LuaType Type
    {
        get
        {
            if (_ref is not null)
            {
                return _ref switch
                {
                    string => LuaType.String,
                    LuaTable => LuaType.Table,
                    _ => LuaType.Function,
                };
            }

            var d = _bits ^ Key;
            if (d <= TagBase) return LuaType.Number;
            return d == NilTag ? LuaType.Nil : LuaType.Boolean;
        }
    }

    public string TypeName => Type switch
    {
        LuaType.Nil => "nil",
        LuaType.Boolean => "boolean",
        LuaType.Number => "number",
        LuaType.String => "string",
        LuaType.Table => "table",
        _ => "function",
    };

    public bool Equals(Value other)
    {
        if (IsNumber) return other.IsNumber && Number == other.Number;
        if (_ref is string s) return other._ref is string o && string.Equals(s, o, StringComparison.Ordinal);
        return _bits == other._bits && ReferenceEquals(_ref, other._ref);
    }

    public override bool Equals(object? obj) => obj is Value v && Equals(v);

    public override int GetHashCode()
    {
        if (IsNumber)
        {
            var d = Number;
            return d == 0 ? 0 : d.GetHashCode();
        }

        return _ref is null ? _bits.GetHashCode() : _ref is string s ? s.GetHashCode() : RuntimeHelpers.GetHashCode(_ref);
    }

    public override string ToString() => Type switch
    {
        LuaType.Nil => "nil",
        LuaType.Boolean => IsTruthy ? "true" : "false",
        LuaType.Number => FormatNumber(Number),
        LuaType.String => (string)_ref!,
        LuaType.Table => $"table: 0x{RuntimeHelpers.GetHashCode(_ref!):x8}",
        _ => $"function: 0x{RuntimeHelpers.GetHashCode(_ref!):x8}",
    };

    /// <summary>Lua 5.1's <c>%.14g</c>.</summary>
    public static string FormatNumber(double d)
    {
        if (double.IsNaN(d)) return "nan";
        if (double.IsPositiveInfinity(d)) return "inf";
        if (double.IsNegativeInfinity(d)) return "-inf";
        if (d == 0) return double.IsNegative(d) ? "-0" : "0";
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
        var s = d.ToString("G14", CultureInfo.InvariantCulture);
        return s.Contains("E") ? s.Replace("E+", "e+").Replace("E-", "e-") : s;
    }
}
