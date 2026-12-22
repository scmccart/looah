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

    // What debug.getinfo reports of a function (add-debug-and-package-libraries D7), as lua_getinfo's 'S', 'u' and 'L'.

    /// <summary><c>Lua</c> for a Lua function, <c>main</c> for a main chunk, <c>C</c> for a .NET function.</summary>
    public string What => this is LuaClosure closure ? (closure.Proto.IsMain ? "main" : "Lua") : HostWhat;

    // What a .NET function reports, and every level that isn't Lua (LuaCallLevel).
    internal const string HostWhat = "C", HostSource = "=[C]", HostShortSource = "[C]";

    /// <summary>
    /// The chunk name the function was loaded with, as given (<c>=name</c>, <c>@file</c>, or the source text for a
    /// string loaded without a name); <c>=[C]</c> for a .NET function.
    /// </summary>
    public string Source => this is LuaClosure closure ? closure.Proto.Source.Source : HostSource;

    /// <summary>The chunk name as messages print it, such as <c>mod.lua</c> for <c>@mod.lua</c>; <c>[C]</c> for a .NET function.</summary>
    public string ShortSource => this is LuaClosure closure ? LuaString.Utf8.GetString(closure.Proto.ChunkId) : HostShortSource;

    /// <summary>The line the function's definition starts on: 0 for a main chunk, -1 for a .NET function.</summary>
    public int LineDefined => this is LuaClosure closure ? closure.Proto.LineDefined : -1;

    /// <summary>The line the function's definition ends on: 0 for a main chunk, -1 for a .NET function.</summary>
    public int LastLineDefined => this is LuaClosure closure ? closure.Proto.Source.LastLineDefined : -1;

    /// <summary>
    /// The source line of each of the function's instructions, in order: the lines <c>debug.getinfo</c>'s
    /// <c>activelines</c> lists. Empty for a .NET function.
    /// </summary>
    public ReadOnlySpan<int> InstructionLines => this is LuaClosure closure ? closure.Proto.Lines : default;

    /// <summary>The number of upvalues: a Lua function's captured variables. A .NET function has none in looah.</summary>
    public int UpvalueCount => this is LuaClosure closure ? closure.Upvalues.Length : 0;

    /// <summary>Upvalue <paramref name="index"/> (from 1) of a Lua function, as <c>debug.getupvalue</c> numbers them.</summary>
    /// <param name="index">The upvalue's number, from 1.</param>
    /// <param name="value">Its value, or nil.</param>
    /// <returns>Its name, or null if there is no such upvalue.</returns>
    public string? GetUpvalue(int index, out LuaValue value)
    {
        if (this is LuaClosure closure && (uint)(index - 1) < (uint)closure.Upvalues.Length)
        {
            value = closure.Upvalues[index - 1].Value;
            return closure.Proto.Upvalues[index - 1].Name;
        }

        value = default;
        return null;
    }

    /// <summary>
    /// Sets upvalue <paramref name="index"/> (from 1) of a Lua function, seen by every closure that shares it, and
    /// returns its name, or null if there is no such upvalue.
    /// </summary>
    public string? SetUpvalue(int index, LuaValue value)
    {
        if (this is LuaClosure closure && (uint)(index - 1) < (uint)closure.Upvalues.Length)
        {
            closure.Upvalues[index - 1].Value = value;
            return closure.Proto.Upvalues[index - 1].Name;
        }

        return null;
    }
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

    /// <summary>This userdata's own metatable, or null (§2.8: each userdata has its own).</summary>
    public LuaTable? Metatable { get; set; }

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
