using System.Diagnostics.CodeAnalysis;

namespace Looah.Interop;

// The marshalers of live views (D-088). The view itself is a binding, which one of these picks and a host never names.

/// <summary>
/// Gives scripts a list as a live view, through which they read and change it. A table from a script becomes a new list, if
/// an array or a <see cref="List{T}"/> is a <typeparamref name="TList"/>.
/// </summary>
/// <typeparam name="TList">The list's type, such as <c>IList&lt;string&gt;</c>.</typeparam>
/// <typeparam name="T">The elements' type.</typeparam>
/// <typeparam name="TMarshaler">Converts an element.</typeparam>
public readonly struct LuaListViewMarshaler<TList, T, TMarshaler> : ILuaMarshaler<TList>
    where TList : class, IList<T>
    where TMarshaler : ILuaMarshaler<T>
{
    /// <inheritdoc/>
    public static string Expected => ViewOf<TList, T, TMarshaler>.Expected;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, TList value)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return engine.Binding<ListView<T, TMarshaler>>().ToLua(value);
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TList result)
    {
        if (value.IsUserdata)
        {
            result = reading.Engine.Binding<ListView<T, TMarshaler>>().TryFromLua(value, out var list) ? list as TList : null;
            return result is not null;
        }

        return ViewOf<TList, T, TMarshaler>.TryMake(ref reading, value, out result);
    }
}

/// <summary>
/// Gives scripts a list as a live view they can only read. From a script it takes a view of either kind, or a table, of
/// which it makes a new list if an array or a <see cref="List{T}"/> is a <typeparamref name="TList"/>.
/// </summary>
/// <typeparam name="TList">The list's type, such as <c>IReadOnlyList&lt;string&gt;</c>.</typeparam>
/// <typeparam name="T">The elements' type.</typeparam>
/// <typeparam name="TMarshaler">Converts an element.</typeparam>
public readonly struct LuaReadOnlyListViewMarshaler<TList, T, TMarshaler> : ILuaMarshaler<TList>
    where TList : class, IReadOnlyList<T>
    where TMarshaler : ILuaMarshaler<T>
{
    /// <inheritdoc/>
    public static string Expected => ViewOf<TList, T, TMarshaler>.Expected;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, TList value)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return engine.Binding<ReadOnlyListView<T, TMarshaler>>().ToLua(value);
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TList result)
    {
        if (value.IsUserdata)
        {
            result = Views.TryRead<T, TMarshaler>(reading.Engine, value, out var list, out _) ? list as TList : null;
            return result is not null;
        }

        return ViewOf<TList, T, TMarshaler>.TryMake(ref reading, value, out result);
    }
}

/// <summary>
/// Gives scripts a dictionary as a live view, through which they read and change it. A table from a script becomes a new
/// dictionary, if a <see cref="Dictionary{TKey, TValue}"/> is a <typeparamref name="TDictionary"/>.
/// </summary>
/// <typeparam name="TDictionary">The dictionary's type, such as <c>IDictionary&lt;string, int&gt;</c>.</typeparam>
/// <typeparam name="TKey">The keys' type, as for <see cref="LuaDictionaryMarshaler{TKey, TValue, TKeyMarshaler, TValueMarshaler}"/>.</typeparam>
/// <typeparam name="TValue">The values' type.</typeparam>
/// <typeparam name="TKeyMarshaler">Converts a key.</typeparam>
/// <typeparam name="TValueMarshaler">Converts a value.</typeparam>
/// <remarks>
/// If scripts can add keys that are numbers, give the dictionary <see cref="LuaMarshal.KeyComparer{TKey}"/>, or they can
/// make every lookup slow.
/// </remarks>
public readonly struct LuaDictionaryViewMarshaler<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler> : ILuaMarshaler<TDictionary>
    where TDictionary : class, IDictionary<TKey, TValue>
    where TKey : notnull
    where TKeyMarshaler : ILuaMarshaler<TKey>
    where TValueMarshaler : ILuaMarshaler<TValue>
{
    /// <inheritdoc/>
    public static string Expected => ViewOf<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler>.Expected;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, TDictionary value)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return engine.Binding<DictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>>().ToLua(value);
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TDictionary result)
    {
        if (value.IsUserdata)
        {
            result = reading.Engine.Binding<DictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>>().TryFromLua(value, out var found)
                ? found as TDictionary
                : null;
            return result is not null;
        }

        return ViewOf<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler>.TryMake(ref reading, value, out result);
    }
}

/// <summary>
/// Gives scripts a dictionary as a live view they can only read. From a script it takes a view of either kind, or a table, of
/// which it makes a new one if a <see cref="Dictionary{TKey, TValue}"/> is a <typeparamref name="TDictionary"/>.
/// </summary>
/// <typeparam name="TDictionary">The dictionary's type, such as <c>IReadOnlyDictionary&lt;string, int&gt;</c>.</typeparam>
/// <typeparam name="TKey">The keys' type, as for <see cref="LuaDictionaryMarshaler{TKey, TValue, TKeyMarshaler, TValueMarshaler}"/>.</typeparam>
/// <typeparam name="TValue">The values' type.</typeparam>
/// <typeparam name="TKeyMarshaler">Converts a key.</typeparam>
/// <typeparam name="TValueMarshaler">Converts a value.</typeparam>
public readonly struct LuaReadOnlyDictionaryViewMarshaler<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler> : ILuaMarshaler<TDictionary>
    where TDictionary : class, IReadOnlyDictionary<TKey, TValue>
    where TKey : notnull
    where TKeyMarshaler : ILuaMarshaler<TKey>
    where TValueMarshaler : ILuaMarshaler<TValue>
{
    /// <inheritdoc/>
    public static string Expected => ViewOf<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler>.Expected;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, TDictionary value)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return engine.Binding<ReadOnlyDictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>>().ToLua(value);
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TDictionary result)
    {
        if (value.IsUserdata)
        {
            result = Views.TryRead<TKey, TValue, TKeyMarshaler, TValueMarshaler>(reading.Engine, value, out var found, out _) ? found as TDictionary : null;
            return result is not null;
        }

        return ViewOf<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler>.TryMake(ref reading, value, out result);
    }
}

/// <summary>What the views of a list type share: making a new list from a table.</summary>
internal static class ViewOf<TList, T, TMarshaler>
    where TList : class
    where TMarshaler : ILuaMarshaler<T>
{
    private static readonly bool IsList = typeof(TList).IsAssignableFrom(typeof(List<T>));

    public static string Expected => IsList || typeof(TList) == typeof(T[]) ? LuaSequence.Expected : "a view of a " + typeof(TList).Name;

    // A script can keep what is made by its view, however often the host's member gets another: so it is counted by itself.
    public static bool TryMake(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TList result)
    {
        var scope = reading.BeginMade(holds: !ViewElement<T>.IsLua);
        ICollection<T>? items = IsList ? (LuaListMarshaler<T, TMarshaler>.TryFromLua(ref reading, value, out var list) ? list : null)
            : typeof(TList) == typeof(T[]) && LuaArrayMarshaler<T, TMarshaler>.TryFromLua(ref reading, value, out T[]? array) ? array
            : null;
        var made = reading.EndMade(scope, apart: items is not null);
        if (items is not null)
        {
            reading.Engine.Growth.Track(items, ListKind<T>.Instance, items.Count, made);
        }

        result = items as TList;
        return result is not null;
    }
}

/// <summary>What the views of a dictionary type share: making a new dictionary from a table.</summary>
internal static class ViewOf<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler>
    where TDictionary : class
    where TKey : notnull
    where TKeyMarshaler : ILuaMarshaler<TKey>
    where TValueMarshaler : ILuaMarshaler<TValue>
{
    private static readonly bool IsDictionary = typeof(TDictionary).IsAssignableFrom(typeof(Dictionary<TKey, TValue>));

    public static string Expected => IsDictionary ? "a table" : "a view of a " + typeof(TDictionary).Name;

    // With the keyed comparer however few its keys are, as a script can add others through its view (D-082).
    public static bool TryMake(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TDictionary result)
    {
        var scope = reading.BeginMade(holds: !ViewElement<TValue>.IsLua);
        var entries = IsDictionary && LuaDictionaryMarshaler<TKey, TValue, TKeyMarshaler, TValueMarshaler>.TryRead(ref reading, value, grows: true, out var read) ? read : null;
        var made = reading.EndMade(scope, apart: entries is not null);
        if (entries is not null)
        {
            reading.Engine.Growth.Track(entries, DictionaryKind<TKey, TValue>.Instance, entries.Count, made);
        }

        result = entries as TDictionary;
        return result is not null;
    }
}
