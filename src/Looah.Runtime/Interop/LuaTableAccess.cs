using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah;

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

    /// <summary>Converts a table of any contents. For a view's marshaler.</summary>
    /// <returns>False if the value isn't a table: then the marshaler returns false too.</returns>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, out LuaTableAccess result)
    {
        result = default;
        if (!value.TryGetTable(out var table) || !reading.Hold(value))
        {
            return false;
        }

        result = new(reading.Engine, table);
        return true;
    }

    /// <summary>The table itself.</summary>
    /// <exception cref="InvalidOperationException">The view is a <c>default</c> one.</exception>
    public LuaValue ToLua() => new(_table ?? throw NoTable());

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
        return TMarshaler.TryFromLua(ref reading, value, out var result)
            ? result
            : throw Error<T, TMarshaler>(ref reading, value, engine.TableKeys<TKeys>()[key], view);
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

    // The table's contents are the script's doing, so this is a Lua error (D-089).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LuaException Error<T, TMarshaler>(ref LuaReading reading, LuaValue value, LuaString key, string view)
        where TMarshaler : ILuaMarshaler<T>
    {
        reading.Fail<T, TMarshaler>(value, key, out _);
        return new(reading.Failure!.Describe(view));
    }

    private static InvalidOperationException NoTable() => new("The view has no table: it is a default value. Make it with an engine and a table.");
}
