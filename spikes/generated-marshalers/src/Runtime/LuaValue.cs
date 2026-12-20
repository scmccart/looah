using System.Runtime.CompilerServices;

namespace Looah.Spikes.Interop;

public enum LuaType : byte
{
    Nil,
    Boolean,
    Number,
    String,
    Table,
    Function,
    Userdata,
}

/// <summary>
/// Stand-in Lua value (design D2): 16 bytes, <c>{object? Ref; double Num}</c>,
/// the type taken from <c>Ref</c> (null = nil; sentinels for number and booleans).
/// Not the real layout — every implementation in this spike runs on it, so the
/// comparisons are relative.
/// </summary>
public readonly struct LuaValue : IEquatable<LuaValue>
{
    private static readonly object NumberTag = new Tag("number");
    private static readonly object TrueTag = new Tag("true");
    private static readonly object FalseTag = new Tag("false");

    private readonly object? _ref;
    private readonly double _num;

    private LuaValue(object? r, double n)
    {
        _ref = r;
        _num = n;
    }

    public static LuaValue Nil => default;

    public static readonly LuaValue True = new(TrueTag, 0);
    public static readonly LuaValue False = new(FalseTag, 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaValue FromNumber(double d) => new(NumberTag, d);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaValue FromBool(bool b) => b ? True : False;

    public static LuaValue FromString(string? s) => s is null ? default : new(s, 0);

    public static LuaValue FromTable(LuaTable? t) => t is null ? default : new(t, 0);

    public static LuaValue FromFunction(LuaFunction? f) => f is null ? default : new(f, 0);

    public static LuaValue FromUserData(LuaUserData? u) => u is null ? default : new(u, 0);

    public static implicit operator LuaValue(double d) => FromNumber(d);

    public static implicit operator LuaValue(string? s) => FromString(s);

    public static implicit operator LuaValue(bool b) => FromBool(b);

    public static implicit operator LuaValue(LuaTable? t) => FromTable(t);

    public static implicit operator LuaValue(LuaFunction? f) => FromFunction(f);

    public LuaType Type
    {
        get
        {
            var r = _ref;
            if (r is null) return LuaType.Nil;
            if (ReferenceEquals(r, NumberTag)) return LuaType.Number;
            if (ReferenceEquals(r, TrueTag) || ReferenceEquals(r, FalseTag)) return LuaType.Boolean;
            return r switch
            {
                string => LuaType.String,
                LuaTable => LuaType.Table,
                LuaFunction => LuaType.Function,
                _ => LuaType.Userdata,
            };
        }
    }

    public bool IsNil => _ref is null;

    public bool IsNumber
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ReferenceEquals(_ref, NumberTag);
    }

    public bool IsTruthy => _ref is not null && !ReferenceEquals(_ref, FalseTag);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetNumber(out double d)
    {
        d = _num;
        return ReferenceEquals(_ref, NumberTag);
    }

    public bool TryGetBool(out bool b)
    {
        b = ReferenceEquals(_ref, TrueTag);
        return b || ReferenceEquals(_ref, FalseTag);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetString(out string s)
    {
        if (_ref is string str)
        {
            s = str;
            return true;
        }

        s = null!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetTable(out LuaTable t)
    {
        if (_ref is LuaTable table)
        {
            t = table;
            return true;
        }

        t = null!;
        return false;
    }

    public bool TryGetFunction(out LuaFunction f)
    {
        if (_ref is LuaFunction fn)
        {
            f = fn;
            return true;
        }

        f = null!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetUserData(out LuaUserData u)
    {
        if (_ref is LuaUserData ud)
        {
            u = ud;
            return true;
        }

        u = null!;
        return false;
    }

    public double AsNumber => _num;

    public object? RawRef => _ref is Tag ? null : _ref;

    public bool Equals(LuaValue other)
    {
        if (ReferenceEquals(_ref, NumberTag)) return ReferenceEquals(other._ref, NumberTag) && _num == other._num;
        return ReferenceEquals(_ref, other._ref) ||
               (_ref is string a && other._ref is string b && string.Equals(a, b, StringComparison.Ordinal));
    }

    public override bool Equals(object? obj) => obj is LuaValue v && Equals(v);

    public override int GetHashCode()
    {
        if (ReferenceEquals(_ref, NumberTag)) return _num == 0 ? 0 : _num.GetHashCode();
        if (_ref is null) return 0;
        return _ref is string s ? s.GetHashCode() : RuntimeHelpers.GetHashCode(_ref);
    }

    public override string ToString() => Type switch
    {
        LuaType.Nil => "nil",
        LuaType.Number => _num.ToString(System.Globalization.CultureInfo.InvariantCulture),
        LuaType.Boolean => ReferenceEquals(_ref, TrueTag) ? "true" : "false",
        LuaType.String => (string)_ref!,
        _ => $"{Type}: {RuntimeHelpers.GetHashCode(_ref!):x8}",
    };

    private sealed class Tag(string name)
    {
        public override string ToString() => name;
    }
}

/// <summary>
/// The span-based call convention every tier would share (design D2): arguments
/// are a slice of the caller's stack, results are written into a slice, and the
/// return value is how many results were written.
/// </summary>
public delegate int LuaCallback(ReadOnlySpan<LuaValue> args, Span<LuaValue> results);

/// <summary>A Lua function value wrapping a .NET callback.</summary>
public sealed class LuaFunction(string name, LuaCallback callback)
{
    public string Name { get; } = name;

    public LuaCallback Callback { get; } = callback;

    public override string ToString() => $"function: {Name}";
}

/// <summary>A full userdata: a .NET object plus its metatable.</summary>
public sealed class LuaUserData(object target, LuaTable? metatable)
{
    public object Target { get; } = target;

    public LuaTable? Metatable { get; set; } = metatable;
}
