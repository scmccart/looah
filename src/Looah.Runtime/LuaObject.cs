using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// The base of every Lua value that is a reference: <see cref="LuaString"/>, <see cref="LuaTable"/>,
/// <see cref="LuaFunction"/>, <see cref="LuaThread"/> and <see cref="LuaUserdata"/>. The set is closed: no other assembly
/// can derive from it, so a switch over a value's type is exhaustive (types-and-errors R9).
/// </summary>
public abstract class LuaObject
{
    private protected LuaObject()
    {
    }

    /// <summary>The Lua type of this object.</summary>
    public abstract LuaType Type { get; }
}

/// <summary>A Lua table. Its contents and operations arrive with the table change; this is the type values refer to.</summary>
public sealed class LuaTable : LuaObject
{
    /// <summary>Creates an empty table.</summary>
    public LuaTable()
    {
    }

    /// <inheritdoc/>
    public override LuaType Type => LuaType.Table;

    /// <inheritdoc/>
    public override string ToString() => "table: " + LuaObjectText.Address(this);
}

/// <summary>A Lua function, written in Lua or in .NET. Only the runtime defines kinds of function.</summary>
public abstract class LuaFunction : LuaObject
{
    private protected LuaFunction()
    {
    }

    /// <inheritdoc/>
    public sealed override LuaType Type => LuaType.Function;

    /// <inheritdoc/>
    public override string ToString() => "function: " + LuaObjectText.Address(this);
}

/// <summary>A Lua thread (coroutine). Its stacks and frames arrive with the interpreter.</summary>
public sealed class LuaThread : LuaObject
{
    internal LuaThread()
    {
    }

    /// <inheritdoc/>
    public override LuaType Type => LuaType.Thread;

    /// <inheritdoc/>
    public override string ToString() => "thread: " + LuaObjectText.Address(this);
}

/// <summary>A .NET object passed into Lua. Any object a script can hold that isn't a Lua value is wrapped in one.</summary>
public sealed class LuaUserdata : LuaObject
{
    /// <summary>Wraps a .NET object.</summary>
    public LuaUserdata(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
    }

    /// <summary>The wrapped object.</summary>
    public object Value { get; }

    /// <inheritdoc/>
    public override LuaType Type => LuaType.Userdata;

    /// <inheritdoc/>
    public override string ToString() => "userdata: " + LuaObjectText.Address(this);
}

internal static class LuaObjectText
{
    // An identity hash, not an address: .NET moves objects. It is stable for the object's life but not unique, so
    // the base library's tostring must use an engine-assigned id instead (scripts use it as a key).
    public static string Address(object o) => "0x" + RuntimeHelpers.GetHashCode(o).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
}
