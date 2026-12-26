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
    /// The name the function's chunk was loaded with, as given (<c>=name</c>, <c>@file</c>, or the source text for a
    /// string loaded without a name); <c>=[C]</c> for a .NET function. Whatever the script says, this is the name its
    /// loader chose, so it tells which script a function is from.
    /// </summary>
    public string ChunkName => this is LuaClosure closure ? closure.Proto.Chunk.Name : HostSource;

    /// <summary>
    /// The chunk name messages and <c>debug.getinfo</c> use, unshortened: <see cref="ChunkName"/>, unless the script has
    /// given another one in a line directive, <c># 1 "name"</c>.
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
    public int UpvalueCount => this is LuaClosure closure ? closure.Upvalues.Length - 1 : 0;

    /// <summary>Upvalue <paramref name="index"/> (from 1) of a Lua function, as <c>debug.getupvalue</c> numbers them.</summary>
    /// <param name="index">The upvalue's number, from 1.</param>
    /// <param name="value">Its value, or nil.</param>
    /// <returns>Its name, or null if there is no such upvalue.</returns>
    public string? GetUpvalue(int index, out LuaValue value)
    {
        if (this is LuaClosure closure && (uint)(index - 1) < (uint)closure.UpvalueCount)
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
        if (this is LuaClosure closure && (uint)(index - 1) < (uint)closure.UpvalueCount)
        {
            closure.Upvalues[index - 1].Value = value;
            return closure.Proto.Upvalues[index - 1].Name;
        }

        return null;
    }

    // LuaJIT 2.1's debug additions (add-luajit-extensions D4): getinfo's "u" fields, getlocal on a function, upvalueid
    // and upvaluejoin.

    /// <summary>The fixed parameters of a Lua function (<c>debug.getinfo</c>'s <c>nparams</c>); 0 for a .NET function.</summary>
    public int ParameterCount => this is LuaClosure closure ? closure.Proto.NumParams : 0;

    /// <summary>
    /// Whether the function takes <c>...</c> (<c>debug.getinfo</c>'s <c>isvararg</c>): a main chunk always does, and
    /// a .NET function is counted as one, as LuaJIT counts a C function.
    /// </summary>
    public bool IsVararg => this is not LuaClosure closure || closure.Proto.Varargs != Frontend.Ir.VarargKind.None;

    /// <summary>
    /// The name of parameter <paramref name="index"/> (from 1) of a Lua function, as <c>debug.getlocal(f, n)</c> gives
    /// it; null past the last parameter or for a .NET function.
    /// </summary>
    /// <remarks>
    /// The parameters are the function's first locals. They aren't looked up as active at its first instruction: 5.1's
    /// compiler ends them before the final return, so in an empty body they are active nowhere.
    /// </remarks>
    public string? GetParameterName(int index) =>
        this is LuaClosure closure && (uint)(index - 1) < (uint)closure.Proto.NumParams ? closure.Proto.Source.Locals[index - 1].Name : null;

    /// <summary>
    /// An object standing for the variable upvalue <paramref name="index"/> (from 1) refers to: the same object for
    /// every closure that shares the variable, for as long as it lives, and a different one for any other variable
    /// (<c>debug.upvalueid</c>). Null if there is no such upvalue. Compare it by reference; it has no other use.
    /// </summary>
    public object? GetUpvalueIdentity(int index) =>
        this is LuaClosure closure && (uint)(index - 1) < (uint)closure.UpvalueCount ? closure.Upvalues[index - 1] : null;

    /// <summary>
    /// Makes upvalue <paramref name="index"/> of this Lua function refer to the variable upvalue
    /// <paramref name="otherIndex"/> of <paramref name="other"/> refers to (<c>debug.upvaluejoin</c>).
    /// </summary>
    /// <exception cref="ArgumentException">Either function isn't a Lua function, or an index is out of range.</exception>
    public void JoinUpvalue(int index, LuaFunction other, int otherIndex)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (this is not LuaClosure closure || other is not LuaClosure source)
        {
            throw new ArgumentException("Only Lua functions have upvalues to join.");
        }

        if ((uint)(index - 1) >= (uint)closure.UpvalueCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "No such upvalue.");
        }

        if ((uint)(otherIndex - 1) >= (uint)source.UpvalueCount)
        {
            throw new ArgumentOutOfRangeException(nameof(otherIndex), otherIndex, "No such upvalue.");
        }

        closure.Upvalues[index - 1] = source.Upvalues[otherIndex - 1];
    }
}

/// <summary>
/// A .NET object passed into Lua. Any object a script can hold that isn't a Lua value is wrapped in one, by a
/// <see cref="LuaObjectBinding{T}"/> or <see cref="LuaEngine.CreateUserdata"/>.
/// </summary>
public sealed class LuaUserdata : LuaObject
{
    private LuaTable? _metatable;

    /// <summary>
    /// Wraps a .NET object, which the caller has charged for (engine R4). A <c>__gc</c> that <paramref name="metatable"/> has
    /// won't run.
    /// </summary>
    internal LuaUserdata(object value, LuaTable? metatable = null)
    {
        Value = value;
        _metatable = metatable;
    }

    /// <summary>The last trace that visited this userdata (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;

    /// <summary>What notices that this userdata is garbage, if its <c>__gc</c> is to run (D-097).</summary>
    internal LuaFinalizer? Finalizer;

    /// <summary>The wrapped object.</summary>
    public object Value { get; }

    /// <summary>This userdata's own metatable, or null (§2.8: each userdata has its own).</summary>
    /// <remarks>
    /// If it has a <c>__gc</c> when it is set here, the engine calls that once the userdata is garbage
    /// (<see cref="LuaEngine.RunFinalizers()"/>).
    /// </remarks>
    /// <exception cref="LuaException">"not enough memory" for a <c>__gc</c>, only while a script runs.</exception>
    public LuaTable? Metatable
    {
        get => _metatable;
        set
        {
            if (Finalizer is null && value?.Budget is { } memory && !value.GetMetamethod(MetaMethod.Gc).IsNil)
            {
                memory.AddFinalizer(this);
            }

            _metatable = value;
        }
    }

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
