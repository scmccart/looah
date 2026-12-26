using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace Looah;

/// <summary>
/// One conversion of a Lua value to .NET, with everything nested in it: what it may still cost, and where it failed
/// (D-087). A marshaler that converts a table passes the same reading on to the marshalers of what is in it.
/// </summary>
/// <remarks>
/// Scripts are untrusted, and no hook can interrupt a conversion. So a reading goes no deeper than
/// <see cref="LuaEngineOptions.MaxNesting"/> tables, which ends a cyclic one, and takes no more than
/// <see cref="LuaEngineOptions.MaxConvertedEntries"/> entries, which ends one that has its parts many times over.
/// </remarks>
public ref struct LuaReading
{
    private const string TooLarge = "table too large to convert";

    // Visiting an empty slot costs about this much less than converting an entry.
    private const int SlotsPerEntry = 8;

    // What the object made of a table is taken to be, beside its arrays and strings.
    private const int ObjectSize = 64;

    private int _depth;
    private long _entries;
    private long _bytes;
    private ReadingFailure? _failure;

    /// <summary>Starts a conversion.</summary>
    /// <param name="engine">The engine the value belongs to.</param>
    public LuaReading(LuaEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        Engine = engine;
        _entries = engine.Options.MaxConvertedEntries;
    }

    /// <summary>The engine the value belongs to.</summary>
    public LuaEngine Engine { get; }

    internal readonly ReadingFailure? Failure => _failure;

    /// <summary>
    /// The value as a table to convert the entries of. After true, call <see cref="Leave"/> when done. Read the table with
    /// <see cref="Read{T, TMarshaler}(LuaTable, LuaString, out T)"/>.
    /// </summary>
    /// <returns>False if it isn't a table, or is nested too deeply: then the marshaler returns false too.</returns>
    public bool TryEnter(LuaValue value, [NotNullWhen(true)] out LuaTable? table)
    {
        if (!value.TryGetTable(out table))
        {
            return false;
        }

        if (_depth >= Engine.Options.MaxNesting || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return Refuse("tables nested too deeply to convert");
        }

        _depth++;
        return TryTake(1) && TryCharge<byte>(ObjectSize);
    }

    /// <summary>Ends what <see cref="TryEnter"/> began. A failed conversion needn't.</summary>
    public void Leave() => _depth--;

    /// <summary>Counts <paramref name="count"/> entries about to be converted, or fails if that is too many.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryTake(long count) => (_entries -= count) >= 0 || Refuse(TooLarge);

    /// <summary>Converts the entry <paramref name="key"/> of a table, without metamethods. A missing one is nil.</summary>
    /// <returns>False if it didn't convert: then the marshaler returns false too.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Read<T, TMarshaler>(LuaTable table, LuaString key, [MaybeNullWhen(false)] out T result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var value = table.RawGet(key);
        return (TryTake(1) && TMarshaler.TryFromLua(ref this, value, out result)) || Fail(TMarshaler.Expected, value, key, out result);
    }

    /// <summary>As <see cref="Read{T, TMarshaler}(LuaTable, LuaString, out T)"/>, for the entry at an index.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Read<T, TMarshaler>(LuaTable table, int index, [MaybeNullWhen(false)] out T result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var value = table.RawGet(index);
        return TMarshaler.TryFromLua(ref this, value, out result) || Fail(TMarshaler.Expected, value, index, out result);
    }

    /// <summary>Fails if a table has a key that isn't one of <paramref name="keys"/>, and names it.</summary>
    /// <returns>False if it has: then the marshaler returns false too.</returns>
    public bool RefuseOthers(LuaTable table, ReadOnlySpan<LuaString> keys)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (!TryVisit(table))
        {
            return false;
        }

        foreach (var (key, _) in table)
        {
            if (!TryTake(1))
            {
                return false;
            }

            if (!IsOneOf(key, keys))
            {
                return Refuse("unknown key " + LuaObjectBinding.KeyText(key));
            }
        }

        return true;
    }

    /// <summary>Copies the entries whose keys aren't among <paramref name="keys"/> to a table of their own, or null if there are none.</summary>
    /// <returns>False if there are too many entries: then the marshaler returns false too.</returns>
    public bool TakeOthers(LuaTable table, ReadOnlySpan<LuaString> keys, out LuaTable? others)
    {
        ArgumentNullException.ThrowIfNull(table);
        others = null;
        if (!TryVisit(table))
        {
            return false;
        }

        foreach (var (key, value) in table)
        {
            if (!TryTake(1))
            {
                return false;
            }

            if (!IsOneOf(key, keys))
            {
                (others ??= Engine.CreateTable()).RawSet(key, value);
            }
        }

        return true;
    }

    private static bool IsOneOf(LuaValue key, ReadOnlySpan<LuaString> keys)
    {
        if (key.IsString)
        {
            foreach (var known in keys)
            {
                if (known.Equals(key.StringUnchecked))
                {
                    return true;
                }
            }
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool Fail<T>(string expected, LuaValue value, LuaValue key, [MaybeNullWhen(false)] out T result)
    {
        result = default;
        Fail(expected, value);
        return FailAt(key);
    }

    /// <summary>
    /// Says what a value should have been, unless something nested in it said so already. Needed only if
    /// <see cref="ILuaMarshaler{T}.Expected"/> doesn't say it.
    /// </summary>
    /// <param name="expected">What was expected, such as "a color from 0 to 255".</param>
    /// <param name="value">The value there is.</param>
    /// <returns>False, for the marshaler to return.</returns>
    public bool Fail(string expected, LuaValue value)
    {
        _failure ??= new ReadingFailure { Expected = expected, Value = value };
        return false;
    }

    /// <summary>Fails for a reason that isn't a value's type, such as "unknown key 'colour'".</summary>
    /// <returns>False, for the marshaler to return.</returns>
    public bool Refuse(string reason)
    {
        _failure ??= new ReadingFailure { Reason = reason };
        return false;
    }

    /// <summary>Puts a failure of something nested at <paramref name="key"/>.</summary>
    /// <returns>False, for the marshaler to return.</returns>
    internal readonly bool FailAt(LuaValue key)
    {
        _failure!.Path.Add(key);
        return false;
    }

    /// <summary>
    /// Counts a traversal of a table by the slots it visits: a table can have a million empty ones, and be converted many
    /// times over.
    /// </summary>
    internal bool TryVisit(LuaTable table) => TryTake(table.Capacity / SlotsPerEntry);

    /// <summary>
    /// Charges an array of <paramref name="count"/> about to be allocated to the script, though the host is who will hold it.
    /// The memory limit alone would only stop one that is too large by itself, as what a conversion has made so far is
    /// nothing the engine can see. So all of it together may be no more than the limit.
    /// </summary>
    internal bool TryCharge<T>(long count)
    {
        var bytes = MemoryBudget.ArrayHeader + (count * Unsafe.SizeOf<T>());
        Engine.Memory.Charge(bytes);
        _bytes += bytes;
        return _bytes <= Engine.Memory.Max || Refuse(TooLarge);
    }
}

/// <summary>Why a conversion failed, and where: the keys that lead to it, from the inside out.</summary>
internal sealed class ReadingFailure
{
    // As many as a message shows. Past it, a path is cut in the middle.
    private const int Shown = 6;

    public string? Expected { get; init; }

    public string? Reason { get; init; }

    public LuaValue Value { get; init; }

    /// <summary>Bounded by the depth of a reading.</summary>
    public List<LuaValue> Path { get; } = [];

    /// <summary>Whether there is more to say than that the value itself has the wrong type.</summary>
    public bool IsInside => Reason is not null || Path.Count > 0;

    /// <summary>The place, such as <c>items[3].count</c>, after what it is in.</summary>
    public string PathFrom(string start)
    {
        var text = new StringBuilder(start);
        for (var i = Path.Count - 1; i >= 0; i--)
        {
            if (i == Path.Count - 1 - Shown && i > Shown)
            {
                text.Append("..");   // and the dot before a name
                i = Shown - 1;
            }

            var key = Path[i];
            if (key.IsString && key.StringUnchecked.Length <= 80)
            {
                text.Append(text.Length > 0 ? "." : "").Append(key.StringUnchecked);
            }
            else
            {
                text.Append('[').Append(key.IsString ? "a string" : key.ToString()).Append(']');
            }
        }

        return text.ToString();
    }

    /// <summary>The failure of a value called <paramref name="start"/>, or, for "", of one a message has named already.</summary>
    public string Describe(string start, string verb = "is")
    {
        var place = PathFrom(start);
        var where = place.Length > 0 ? $"'{place}' " : "";
        return Reason is not null
            ? place.Length > 0 ? $"{Reason} (in '{place}')" : Reason
            : $"{where}{verb} {LuaConversion.Describe(Value)}: {Expected} was expected";
    }
}
