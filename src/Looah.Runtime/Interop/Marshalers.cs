using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah.Interop;

// The marshalers generated code composes (D-087). They are structs so that each combination is compiled for itself: a
// type argument that is a class would share code, and look its static methods up at run time.

/// <summary>Calls marshalers, for generated code.</summary>
public static class LuaMarshal
{
    /// <summary>The Lua value for <paramref name="value"/>; nil for null.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaValue ToLua<T, TMarshaler>(LuaEngine engine, T? value)
        where TMarshaler : ILuaMarshaler<T> => value is null ? default : TMarshaler.ToLua(engine, value);

    /// <summary>Makes the table a marshaler converts an object to.</summary>
    /// <exception cref="InvalidOperationException">The objects are nested too deeply, as ones that lead to themselves are.</exception>
    public static LuaTable CreateTable(LuaEngine engine, int arrayCount = 0, int recordCount = 0)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw new InvalidOperationException("The objects are nested too deeply to convert to tables. Do they contain themselves?");
        }

        return engine.CreateTable(arrayCount, recordCount);
    }

    /// <summary>Copies the entries a <see cref="LuaExtraAttribute"/> member holds to the table made of its object.</summary>
    public static void AddOthers(LuaTable table, LuaTable? others)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (others is not null)
        {
            foreach (var (key, value) in others)
            {
                table.RawSet(key, value);
            }
        }
    }

    /// <summary>
    /// A comparer for a dictionary to which scripts can add keys, as through a view of it. .NET hashes a number to itself, so
    /// a script could choose numbers that collide and make every lookup slow; this one hashes numbers and enums with a secret.
    /// For strings, which .NET protects itself, and other types it is the default comparer.
    /// </summary>
    public static IEqualityComparer<TKey> KeyComparer<TKey>() => KeyedComparer<TKey>.Any ?? (IEqualityComparer<TKey>)EqualityComparer<TKey>.Default;
}

/// <summary>
/// Converts a built-in type, or one registered with the engine, as <see cref="LuaConvert{T}"/> does. For a string, use
/// <see cref="LuaStringMarshaler"/>.
/// </summary>
public readonly struct LuaValueMarshaler<T> : ILuaMarshaler<T>
{
    /// <inheritdoc/>
    public static string Expected => LuaConvert<T>.ExpectedText;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaValue ToLua(LuaEngine engine, T value) => LuaConvert<T>.ToLua(engine, value);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        if (typeof(T) == typeof(string))
        {
            var ok = LuaStringMarshaler.TryFromLua(ref reading, value, out var text);
            result = Unsafe.As<string?, T>(ref text);
            return ok;
        }

        return LuaConvert<T>.TryFromLua(ref reading, value, out result) && (!ViewElement<T>.IsLua || reading.Hold(value));
    }
}

/// <summary>Converts a string, which it counts by its length: a table can have one long string many times.</summary>
public readonly struct LuaStringMarshaler : ILuaMarshaler<string>
{
    // Characters that count as an entry.
    private const int PerEntry = 16;

    /// <inheritdoc/>
    public static string Expected => LuaConvert<string>.ExpectedText;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, string value) => LuaConvert<string>.ToLua(engine, value);

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out string result)
    {
        result = null;
        var start = reading.Uncounted;
        if (!value.TryGetString(out var text) || !reading.TryTake(text.Length / PerEntry) || !reading.TryAdd(MemoryBudget.TextBytes(text.Length)))
        {
            return false;
        }

        result = text.ToString();
        reading.Keep(result, start);
        return true;
    }
}

/// <summary>Converts a class through its binding.</summary>
public readonly struct LuaBindingMarshaler<T, TBinding> : ILuaMarshaler<T>
    where T : class
    where TBinding : LuaObjectBinding<T>, ILuaBinding<TBinding>
{
    /// <inheritdoc/>
    public static string Expected => "a " + typeof(T).Name;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, T value) => engine.Binding<TBinding>().ToLua(value);

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        var binding = reading.Engine.Binding<TBinding>();
        if (!binding.TryFromLua(value, out result))
        {
            return reading.Fail(binding.Expected, value);
        }

        reading.Engine.KeepBound(result);
        return true;
    }
}

/// <summary>Converts a nullable value type: null is nil.</summary>
public readonly struct LuaNullableMarshaler<T, TMarshaler> : ILuaMarshaler<T?>
    where T : struct
    where TMarshaler : ILuaMarshaler<T>
{
    /// <inheritdoc/>
    public static string Expected => TMarshaler.Expected + " or nil";

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, T? value) => value is { } some ? TMarshaler.ToLua(engine, some) : default;

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, out T? result)
    {
        result = null;
        if (value.IsNil)
        {
            return true;
        }

        if (!TMarshaler.TryFromLua(ref reading, value, out var some))
        {
            return false;
        }

        result = some;
        return true;
    }
}

/// <summary>Converts a reference that may be null: null is nil.</summary>
public readonly struct LuaOptionalMarshaler<T, TMarshaler> : ILuaMarshaler<T?>
    where T : class
    where TMarshaler : ILuaMarshaler<T>
{
    /// <inheritdoc/>
    public static string Expected => TMarshaler.Expected + " or nil";

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, T? value) => value is null ? default : TMarshaler.ToLua(engine, value);

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, out T? result)
    {
        result = null;
        return value.IsNil || TMarshaler.TryFromLua(ref reading, value, out result);
    }
}

/// <summary>Copies an array, or a list the host only reads, to and from a table's entries 1 to n.</summary>
public readonly struct LuaArrayMarshaler<T, TMarshaler> : ILuaMarshaler<T[]>, ILuaMarshaler<IReadOnlyList<T>>
    where TMarshaler : ILuaMarshaler<T>
{
    /// <inheritdoc/>
    public static string Expected => LuaSequence.Expected;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, T[] value) => LuaSequence.ToLua<T, TMarshaler>(engine, value);

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, IReadOnlyList<T> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var table = LuaMarshal.CreateTable(engine, value.Count);
        for (var i = 0; i < value.Count; i++)
        {
            table[i + 1] = LuaMarshal.ToLua<T, TMarshaler>(engine, value[i]);
        }

        return new LuaValue(table);
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T[] result)
    {
        var start = reading.Uncounted;
        if (!TryRead(ref reading, value, out result))
        {
            return false;
        }

        reading.Keep(result, start);
        return true;
    }

    private static bool TryRead(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T[] result)
    {
        if (value.IsUserdata)
        {
            result = LuaSequence.TryTakeView<T, TMarshaler>(ref reading, value, out var view) ? [.. view] : null;
            return result is not null;
        }

        result = null;
        if (!LuaSequence.TryEnter<T>(ref reading, value, out var table, out var count))
        {
            return false;
        }

        var items = count == 0 ? [] : new T[count];
        if (!LuaSequence.TryFill<T, TMarshaler>(ref reading, table, items))
        {
            return false;
        }

        result = items;
        return true;
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out IReadOnlyList<T> result)
    {
        var ok = TryFromLua(ref reading, value, out T[]? items);
        result = items;
        return ok;
    }
}

/// <summary>Copies a list to and from a table's entries 1 to n.</summary>
public readonly struct LuaListMarshaler<T, TMarshaler> : ILuaMarshaler<List<T>>
    where TMarshaler : ILuaMarshaler<T>
{
    /// <inheritdoc/>
    public static string Expected => LuaSequence.Expected;

    /// <inheritdoc/>
    public static LuaValue ToLua(LuaEngine engine, List<T> value) =>
        LuaSequence.ToLua<T, TMarshaler>(engine, CollectionsMarshal.AsSpan(value));

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out List<T> result)
    {
        var start = reading.Uncounted;
        if (!TryRead(ref reading, value, out result))
        {
            return false;
        }

        reading.Keep(result, start);
        return true;
    }

    private static bool TryRead(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out List<T> result)
    {
        result = null;
        if (value.IsUserdata)
        {
            result = LuaSequence.TryTakeView<T, TMarshaler>(ref reading, value, out var view) ? [.. view] : null;
            return result is not null;
        }

        if (!LuaSequence.TryEnter<T>(ref reading, value, out var table, out var count))
        {
            return false;
        }

        var items = new List<T>(count);
        CollectionsMarshal.SetCount(items, count);
        if (!LuaSequence.TryFill<T, TMarshaler>(ref reading, table, CollectionsMarshal.AsSpan(items)))
        {
            return false;
        }

        result = items;
        return true;
    }
}

/// <summary>What the marshalers of sequences share.</summary>
internal static class LuaSequence
{
    public const string Expected = "a list";

    // The span is of a list nobody else has, or of the host's, which a marshaler it wrote mustn't change meanwhile.
    public static LuaValue ToLua<T, TMarshaler>(LuaEngine engine, ReadOnlySpan<T> items)
        where TMarshaler : ILuaMarshaler<T>
    {
        var table = LuaMarshal.CreateTable(engine, items.Length);
        for (var i = 0; i < items.Length; i++)
        {
            table[i + 1] = LuaMarshal.ToLua<T, TMarshaler>(engine, items[i]);
        }

        return new LuaValue(table);
    }

    /// <summary>Starts to read a list, and counts and charges the storage for its items, which the caller allocates.</summary>
    public static bool TryEnter<T>(ref LuaReading reading, LuaValue value, [NotNullWhen(true)] out LuaTable? table, out int count) =>
        TryEnter(ref reading, value, out table, out count) && TryTake<T>(ref reading, count);

    /// <summary>Starts to read a list, for a caller that counts its items.</summary>
    public static bool TryEnter(ref LuaReading reading, LuaValue value, [NotNullWhen(true)] out LuaTable? table, out int count)
    {
        count = 0;
        if (!reading.TryEnter(value, out table))
        {
            return false;
        }

        count = table.Length;
        if (count < table.ArraySize)
        {
            // A list with nils in it goes on after them. The search visits the slots that would hold more.
            if (!reading.TryVisit(table.ArraySize - count))
            {
                return false;
            }

            count = table.LastIndexAfter(count);
        }

        if (count == 0)
        {
            // A table of other keys is a mistake, and not an empty list.
            LuaValue key = default;
            if (!reading.TryVisit(table) || table.Next(ref key, out _))
            {
                return reading.Refuse("table without an entry [1] is not a list");
            }
        }

        // A border can be far past the entries (t[2^30] = 1), and storage of that length is not to be allocated.
        return count <= table.Capacity || reading.Refuse("table too sparse to be a list");
    }

    /// <summary>
    /// The collection a script has a view of, to copy, so that it can pass <c>player.items</c> where a copy is taken. What the
    /// copy will take is charged, and so is what the two share: the view's collection may lose it first.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryTakeView<T, TMarshaler>(ref LuaReading reading, LuaValue value, [NotNullWhen(true)] out IEnumerable<T>? items)
        where TMarshaler : ILuaMarshaler<T>
    {
        if (!Views.TryRead<T, TMarshaler>(reading.Engine, value, out items, out var count) || !TryTake<T>(ref reading, count)
            || (!ViewElement<T>.IsSized && !TryShare(ref reading, items, count)))
        {
            return false;
        }

        if (typeof(T) == typeof(string) || (ViewElement<T>.IsLua && reading.Holds))
        {
            foreach (var item in items)
            {
                if (!TryShareItem(ref reading, item))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Counts what scripts are known to have put into a collection whose elements don't tell their size.</summary>
    public static bool TryShare(ref LuaReading reading, object items, int count)
    {
        if (reading.Engine.Growth.Known(items) is not { } entry)
        {
            return true;
        }

        entry.Settle(count);
        foreach (var held in entry.Held)
        {
            if (held.TryGetTarget(out var value) && !reading.Hold(new LuaValue(value)))
            {
                return false;
            }
        }

        return reading.TryAdd(entry.Contents);
    }

    /// <summary>Counts an element that a collection and its copy share.</summary>
    public static bool TryShareItem<T>(ref LuaReading reading, T item) =>
        reading.TryAdd(ViewElement<T>.SizeOf(item) ?? 0) && (!ViewElement<T>.IsLua || !reading.Holds || reading.Hold(ViewElement<T>.ToLua(reading.Engine, item)));

    public static bool TryTake<T>(ref LuaReading reading, int count) =>reading.TryTake(count) && reading.TryCharge<T>(count);

    /// <param name="reading">The conversion.</param>
    /// <param name="table">The list.</param>
    /// <param name="items">Gets its items.</param>
    /// <param name="apart">Whether to count each item for as long as the host keeps it, as <paramref name="items"/> isn't kept.</param>
    // Not inlined, so that the JIT's budget for inlining goes to the loop: twice as fast.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryFill<T, TMarshaler>(ref LuaReading reading, LuaTable table, Span<T> items, bool apart = false)
        where TMarshaler : ILuaMarshaler<T>
    {
        // Most lists are in the array part alone. If a host's marshaler changes the table, this is what it was.
        var values = table.ArrayPart;
        for (var i = 0; i < items.Length; i++)
        {
            var value = i < values.Length ? values[i] : table.RawGet(i + 1);
            var start = typeof(T).IsValueType ? 0 : reading.Uncounted;
            if (!TMarshaler.TryFromLua(ref reading, value, out items[i]!))
            {
                return reading.Fail<T, TMarshaler>(value, i + 1, out _);
            }

            if (!typeof(T).IsValueType && apart)
            {
                reading.KeepResult(items[i], start);
            }
        }

        reading.Leave();
        return true;
    }
}

/// <summary>
/// Copies a dictionary to and from a table. Its keys are ones that convert to a string, a number or a boolean. If a host
/// has a marshaler for a key type of its own, the type's hash code has to be one a script can't make collide.
/// </summary>
public readonly struct LuaDictionaryMarshaler<TKey, TValue, TKeyMarshaler, TValueMarshaler>
    : ILuaMarshaler<Dictionary<TKey, TValue>>, ILuaMarshaler<IReadOnlyDictionary<TKey, TValue>>
    where TKey : notnull
    where TKeyMarshaler : ILuaMarshaler<TKey>
    where TValueMarshaler : ILuaMarshaler<TValue>
{
    // Whether two keys can be one Lua number: the integers beyond 2^53, and what a decimal rounds to.
    private static readonly bool CanRound = typeof(TKey).IsValueType && Unsafe.SizeOf<TKey>() >= sizeof(long)
        && typeof(TKey) != typeof(double) && typeof(TKey) != typeof(LuaValue);

    /// <inheritdoc/>
    public static string Expected => "a table";

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Two keys become the same Lua value, as large integers can.</exception>
    public static LuaValue ToLua(LuaEngine engine, Dictionary<TKey, TValue> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var table = LuaMarshal.CreateTable(engine, 0, value.Count);
        foreach (var (key, item) in value)
        {
            Add(engine, table, key, item);
        }

        return new LuaValue(table);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Two keys become the same Lua value, as large integers can.</exception>
    public static LuaValue ToLua(LuaEngine engine, IReadOnlyDictionary<TKey, TValue> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var table = LuaMarshal.CreateTable(engine, 0, value.Count);
        foreach (var (key, item) in value)
        {
            Add(engine, table, key, item);
        }

        return new LuaValue(table);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Add(LuaEngine engine, LuaTable table, TKey key, TValue item)
    {
        var luaKey = TKeyMarshaler.ToLua(engine, key);
        if (CanRound && !table.RawGet(luaKey).IsNil)
        {
            throw new InvalidOperationException($"The dictionary has two keys that are the same to Lua: {luaKey}. Convert them to strings.");
        }

        table[luaKey] = LuaMarshal.ToLua<TValue, TValueMarshaler>(engine, item);
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out Dictionary<TKey, TValue> result)
    {
        var start = reading.Uncounted;
        if (!(value.IsUserdata ? TryCopyView(ref reading, value, out result) : TryRead(ref reading, value, grows: false, out result)))
        {
            return false;
        }

        reading.Keep(result, start);
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryCopyView(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out Dictionary<TKey, TValue> result)
    {
        result = null;
        if (!Views.TryRead<TKey, TValue, TKeyMarshaler, TValueMarshaler>(reading.Engine, value, out var entries, out var count)
            || !TryTake(ref reading, count) || ((!ViewElement<TKey>.IsSized || !ViewElement<TValue>.IsSized) && !LuaSequence.TryShare(ref reading, entries, count)))
        {
            return false;
        }

        var copy = new Dictionary<TKey, TValue>(count, KeyedComparer<TKey>.For(count));
        foreach (var (key, item) in entries)
        {
            if (!LuaSequence.TryShareItem(ref reading, key) || !LuaSequence.TryShareItem(ref reading, item))
            {
                return false;
            }

            copy[key] = item;   // the host's comparer may tell more keys apart
        }

        result = copy;
        return true;
    }

    private static bool TryTake(ref LuaReading reading, int count) =>
        reading.TryTake(count) && reading.TryCharge<(TKey, TValue)>(count) && reading.TryCharge<byte>((long)count * DictionaryKind<TKey, TValue>.EntryOverhead);

    /// <param name="reading">The conversion.</param>
    /// <param name="value">The table.</param>
    /// <param name="grows">Whether scripts may add keys to the result later.</param>
    /// <param name="result">The new dictionary.</param>
    internal static bool TryRead(ref LuaReading reading, LuaValue value, bool grows, [MaybeNullWhen(false)] out Dictionary<TKey, TValue> result)
    {
        result = null;
        if (!reading.TryEnter(value, out var table) || !reading.TryVisit(table))
        {
            return false;
        }

        var count = 0;
        foreach (var _ in table)
        {
            count++;
        }

        if (!TryTake(ref reading, count))
        {
            return false;
        }

        var items = new Dictionary<TKey, TValue>(count, grows ? KeyedComparer<TKey>.Any : KeyedComparer<TKey>.For(count));
        foreach (var (key, item) in table)
        {
            if (!TKeyMarshaler.TryFromLua(ref reading, key, out var k))
            {
                return reading.Refuse($"each key must be {TKeyMarshaler.Expected}, not {LuaConversion.Describe(key)}");
            }

            if (!TValueMarshaler.TryFromLua(ref reading, item, out var v))
            {
                return reading.Fail<TValue, TValueMarshaler>(item, key, out _);
            }

            if (!items.TryAdd(k, v))
            {
                return reading.Refuse($"two keys are the same as {TKeyMarshaler.Expected}: {LuaObjectBinding.KeyText(key)}");
            }
        }

        reading.Leave();
        result = items;
        return true;
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out IReadOnlyDictionary<TKey, TValue> result)
    {
        var ok = TryFromLua(ref reading, value, out Dictionary<TKey, TValue>? items);
        result = items;
        return ok;
    }
}

/// <summary>The keys of a type that converts to a table, which an engine makes strings of once.</summary>
public interface ILuaTableKeys
{
    /// <summary>The keys, always the same ones in the same order.</summary>
    static abstract ReadOnlySpan<string> Keys { get; }
}

/// <summary>Converts <typeparamref name="T"/> in typed calls with a marshaler.</summary>
internal sealed class MarshalerConverter<T, TMarshaler> : LuaConverter<T>
    where TMarshaler : ILuaMarshaler<T>
{
    public override string Expected(LuaEngine engine) => TMarshaler.Expected;

    public override LuaValue ToLua(LuaEngine engine, T value) => TMarshaler.ToLua(engine, value);

    public override bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        var reading = new LuaReading(engine);
        if (!TMarshaler.TryFromLua(ref reading, value, out result))
        {
            return false;
        }

        reading.KeepResult(result);
        return true;
    }

    internal override bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result) =>
        TMarshaler.TryFromLua(ref reading, value, out result);

    // By converting it again: only a failure pays for its message.
    internal override ReadingFailure? Explain(LuaEngine engine, LuaValue value)
    {
        var reading = new LuaReading(engine);
        return TMarshaler.TryFromLua(ref reading, value, out _) ? null : reading.Failure;
    }
}
