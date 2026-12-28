using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah.Interop;

/// <summary>
/// The table a <see cref="LuaTableViewAttribute"/> type is over, for generated code. It reads and writes entries without
/// metamethods, and keeps nothing of them. Two are equal if they are over the same table.
/// </summary>
public readonly record struct LuaTableAccess
{
    private readonly LuaEngine? _engine;
    private readonly LuaTable? _table;   // null only if _engine is

    /// <summary>Opens a table.</summary>
    /// <param name="engine">The engine the table belongs to.</param>
    /// <param name="table">The table.</param>
    public LuaTableAccess(LuaEngine engine, LuaTable table)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(table);
        _engine = engine;
        _table = table;
    }

    /// <summary>Converts a table of any contents. For the marshaler of <typeparamref name="TView"/>.</summary>
    /// <returns>False if the value isn't a table: then the marshaler returns false too.</returns>
    public static bool TryFromLua<TView>(ref LuaReading reading, LuaValue value, out LuaTableAccess result)
    {
        result = default;

        // A view that is an object is counted, as a script's table can have one entry very many times.
        if (!value.TryGetTable(out var table) || !reading.Hold(value) || !(typeof(TView).IsValueType || reading.TryAdd(LuaReading.ObjectSize)))
        {
            return false;
        }

        result = new(reading.Engine, table);
        return true;
    }

    /// <summary>The table itself.</summary>
    /// <param name="engine">The engine it is given to.</param>
    /// <exception cref="InvalidOperationException">The view is a <c>default</c> one, or of another engine's table.</exception>
    public LuaValue ToLua(LuaEngine engine) => _table is null ? throw NoTable()
        : ReferenceEquals(engine, _engine) ? new(_table)
        : throw new InvalidOperationException("The view is of a table of another engine.");

    /// <summary>Converts an entry.</summary>
    /// <typeparam name="TKeys">The view's keys.</typeparam>
    /// <typeparam name="T">The property's type.</typeparam>
    /// <typeparam name="TMarshaler">What converts it.</typeparam>
    /// <param name="key">The key's index.</param>
    /// <param name="view">The view's name, for messages.</param>
    /// <exception cref="LuaException">The entry is missing or has another type.</exception>
    /// <exception cref="InvalidOperationException">The view is a <c>default</c> one.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Get<TKeys, T, TMarshaler>(int key, string view)
        where TKeys : ILuaTableKeys
        where TMarshaler : ILuaMarshaler<T>
    {
        if (_engine is not { } engine)
        {
            throw NoTable();
        }

        var value = _table!.RawGet(engine.TableKeys<TKeys>()[key]);
        var reading = new LuaReading(engine);
        if (!TMarshaler.TryFromLua(ref reading, value, out var result))
        {
            throw Error<TKeys, T, TMarshaler>(ref reading, value, key, view);
        }

        reading.KeepResult(result);
        return result;
    }

    /// <summary>Stores a value under a key; null removes the entry.</summary>
    /// <inheritdoc cref="Get{TKeys, T, TMarshaler}(int, string)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Set<TKeys, T, TMarshaler>(int key, T? value)
        where TKeys : ILuaTableKeys
        where TMarshaler : ILuaMarshaler<T>
    {
        if (_engine is not { } engine)
        {
            throw NoTable();
        }

        _table!.RawSet(engine.TableKeys<TKeys>()[key], LuaMarshal.ToLua<T, TMarshaler>(engine, value));
    }

    /// <summary>
    /// The error of an entry that doesn't convert, in a view or a contract. The table's contents are the script's doing, so it
    /// is a Lua error (D-089).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static LuaException Error<TKeys, T, TMarshaler>(ref LuaReading reading, LuaValue value, int key, string view)
        where TKeys : ILuaTableKeys
        where TMarshaler : ILuaMarshaler<T>
    {
        reading.Fail<T, TMarshaler>(value, reading.Engine.TableKeys<TKeys>()[key], out _);
        return new(reading.Failure!.Describe(view));
    }

    private static InvalidOperationException NoTable() => new("The view has no table: it is a default value. Make it with an engine and a table.");
}
