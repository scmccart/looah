namespace Looah.Spikes.Values;

/// <summary>The Lua types a value can carry. <see cref="Integer"/> exists only to probe 5.4 readiness.</summary>
public enum LuaType : byte
{
    Nil,
    Boolean,
    Number,
    String,
    Table,
    Function,
    Userdata,
    Integer,
}

/// <summary>Stand-in reference types so benchmarks can tell tables, functions and userdata apart.</summary>
public sealed class SpikeTable;

public sealed class SpikeFunction;

public sealed class SpikeUserdata;

/// <summary>
/// One value layout. Benchmarks are generic over this interface, so the JIT and
/// NativeAOT specialise them per layout (value types) with no virtual dispatch.
/// <c>default(TSelf)</c> must be nil: register files and arrays start out nil
/// without an explicit fill.
/// </summary>
public interface IValueOps<TSelf> : IEquatable<TSelf>
    where TSelf : struct, IValueOps<TSelf>
{
    static abstract string Name { get; }

    static abstract TSelf Nil { get; }

    static abstract TSelf FromBool(bool b);

    static abstract TSelf FromNumber(double d);

    /// <summary>A string, table, function or userdata.</summary>
    static abstract TSelf FromRef(object o);

    static abstract bool IsNumber(in TSelf v);

    /// <summary>The number, without checking the type.</summary>
    static abstract double AsNumber(in TSelf v);

    static abstract bool IsTruthy(in TSelf v);

    static abstract LuaType TypeOf(in TSelf v);

    static abstract object? AsRef(in TSelf v);

    /// <summary>5.4 readiness: a full 64-bit integer subtype without changing the layout's size.</summary>
    static abstract TSelf FromInt64(long l);

    static abstract bool IsInt64(in TSelf v);

    static abstract long AsInt64(in TSelf v);
}

/// <summary>Shared rules every layout follows, so behaviour is identical across candidates.</summary>
internal static class ValueRules
{
    public static LuaType RefType(object o) => o switch
    {
        string => LuaType.String,
        SpikeTable => LuaType.Table,
        SpikeFunction => LuaType.Function,
        _ => LuaType.Userdata,
    };

    /// <summary>Lua equality for references: strings by value (.NET strings aren't interned), the rest by identity.</summary>
    public static bool RefEquals(object? a, object? b) =>
        ReferenceEquals(a, b) || (a is string sa && b is string sb && string.Equals(sa, sb, StringComparison.Ordinal));

    public static int RefHash(object o) =>
        o is string s ? s.GetHashCode() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);

    /// <summary>-0 and 0 are the same key; NaN is never a valid key but must still hash.</summary>
    public static int NumberHash(double d) => d == 0 ? 0 : d.GetHashCode();
}

/// <summary>Distinct sentinel objects used as type markers by layouts A and D.</summary>
internal sealed class Sentinel(string name)
{
    public override string ToString() => name;
}
