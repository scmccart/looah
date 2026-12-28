using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace Looah;

/// <summary>
/// One conversion of a Lua value to .NET, with everything nested in it: what it may still cost, and where it failed.
/// A marshaler that converts a table passes the same reading on to the marshalers of what is in it.
/// </summary>
/// <remarks>
/// Scripts are untrusted, and no hook can interrupt a conversion. So a reading goes no deeper than
/// <see cref="LuaEngineOptions.MaxNesting"/> tables, which ends a cyclic one, and takes no more than
/// <see cref="LuaEngineOptions.MaxConvertedEntries"/> entries, which ends one that has its parts many times over.
/// </remarks>
// D-087.
public ref struct LuaReading
{
    private const string TooLarge = "table too large to convert";

    // Visiting an empty slot costs about this much less than converting an entry.
    private const int SlotsPerEntry = 8;

    // What the object made of a table is taken to be, beside its arrays and strings.
    internal const int ObjectSize = 64;

    // What an entry of a table takes at most: a node of a key, a value and a link, in an array that is at least half full.
    private const int EntrySize = 80;

    // A weak reference to a Lua value, with its handle and its place in an array.
    private const int HeldSize = 64;

    private int _depth;
    private long _entries;
    private long _bytes;
    private long _apart;   // of _bytes, what has an entry of its own
    private List<LuaValue>? _held;
    private bool _holds;
    private bool _noted;   // whether this is between BeginMade and EndMade
    private readonly bool _isAttempt;
    private ReadingFailure? _failure;

    /// <summary>Starts a conversion for one of several overloads. Nobody asks why it failed, so that isn't noted.</summary>
    internal static LuaReading Attempt(LuaEngine engine) => new(engine, isAttempt: true);

    private LuaReading(LuaEngine engine, bool isAttempt)
        : this(engine) => _isAttempt = isAttempt;

    /// <summary>Starts a conversion.</summary>
    /// <param name="engine">The engine the value belongs to.</param>
    public LuaReading(LuaEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        Engine = engine;
        _entries = engine.Options.MaxConvertedEntries;
        _holds = true;
    }

    /// <summary>The engine the value belongs to.</summary>
    public LuaEngine Engine { get; }

    internal readonly ReadingFailure? Failure => _failure;

    /// <summary>
    /// Starts to note what is made from here on, for an entry in <see cref="HostGrowth"/>. End it with <see cref="EndMade"/>
    /// of the result, whether or not the conversion succeeds.
    /// </summary>
    /// <param name="holds">Whether to note the Lua values too. Needless for a collection of them, which is marked itself.</param>
    internal MadeScope BeginMade(bool holds)
    {
        var scope = new MadeScope(Uncounted, _held, _holds, _noted);
        _held = null;
        _holds = holds;
        _noted = true;
        return scope;
    }

    /// <summary>What was made since <see cref="BeginMade"/>.</summary>
    /// <param name="scope">What that returned.</param>
    /// <param name="apart">Whether it gets an entry of its own, and so is no part of what it is in.</param>
    internal Made EndMade(in MadeScope scope, bool apart)
    {
        var made = new Made(Uncounted - scope.Bytes, _held);
        if (apart)
        {
            _apart += made.Bytes;
        }

        (_held, _holds, _noted) = (scope.Held, scope.Holds, scope.Noted);
        return made;
    }

    /// <summary>What has been made so far and has no entry of its own, in bytes.</summary>
    internal readonly long Uncounted => _bytes - _apart;

    /// <summary>
    /// Counts what was made since <see cref="Uncounted"/> was <paramref name="from"/>, unless it is little, for as long as the
    /// host keeps <paramref name="made"/>. Not in a conversion that is noted, as <see cref="HostGrowth"/> counts that.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Keep(object made, long from)
    {
        if (Uncounted - from >= HostKept.MinBytes && !_noted)
        {
            KeepAll(made, Uncounted - from);
        }
    }

    /// <summary>As <see cref="Keep"/>, for the result of a conversion of any type: of the whole one, or of a member.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void KeepResult<T>(T result, long from = 0)
    {
        if (!typeof(T).IsValueType && result is not null)
        {
            Keep(result, from);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void KeepAll(object made, long bytes)
    {
        Engine.Keep(made, bytes);
        _apart += bytes;
    }

    /// <summary>Whether <see cref="Hold"/> does anything: not in a collection that a measurement looks into itself.</summary>
    internal readonly bool Holds => _holds;

    /// <summary>Notes a Lua value in what is made, which a measurement couldn't find there.</summary>
    /// <returns>False if that is too many.</returns>
    internal bool Hold(LuaValue value)
    {
        if (!_holds || value.AsObject() is not { } held)
        {
            return true;
        }

        if (!_noted)
        {
            Engine.Keep(held, 0);
            return true;
        }

        (_held ??= []).Add(value);
        return TryAdd(HeldSize);
    }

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
        return TryTake(1) && TryAdd(ObjectSize);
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
        var start = Uncounted;
        if (!TryTake(1) || !TMarshaler.TryFromLua(ref this, value, out result))
        {
            return Fail<T, TMarshaler>(value, key, out result);
        }

        KeepResult(result, start);   // it may be in a struct, which can't be watched itself
        return true;
    }

    /// <summary>
    /// Converts a value with one marshaler of several that could: after false, another can be tried. A marshaler called
    /// without this leaves its failure behind, for the message of the whole conversion.
    /// </summary>
    /// <remarks>What the attempt cost still counts, or a script could have it repeated without end.</remarks>
    public bool Try<T, TMarshaler>(LuaValue value, [MaybeNullWhen(false)] out T result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var (depth, failure, made, held) = (_depth, _failure, Uncounted, _held?.Count ?? 0);
        if (TMarshaler.TryFromLua(ref this, value, out result))
        {
            return true;
        }

        // It counts for this conversion, but isn't in what comes of it.
        _apart = _bytes - made;
        _held?.RemoveRange(held, _held.Count - held);
        (_depth, _failure) = (depth, failure);
        return false;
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

        var start = _bytes;
        foreach (var (key, value) in table)
        {
            if (!TryTake(1))
            {
                return false;
            }

            if (!IsOneOf(key, keys))
            {
                // The table charges itself to the script, but this conversion could make many.
                if (!TryAdd(EntrySize + (others is null ? MemoryBudget.TableSize : 0)))
                {
                    return false;
                }

                (others ??= Engine.CreateTable()).RawSet(key, value);
            }
        }

        _apart += _bytes - start;   // a measurement finds the size in the table itself
        return others is null || Hold(new LuaValue(others));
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

    /// <summary>Fails for the value at <paramref name="key"/>, or for what is in it if that failed already.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal bool Fail<T, TMarshaler>(LuaValue value, LuaValue key, [MaybeNullWhen(false)] out T result)
        where TMarshaler : ILuaMarshaler<T>
    {
        result = default;
        Fail(TMarshaler.Expected, value);
        _failure?.Path.Add(key);
        return false;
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
        if (!_isAttempt)
        {
            _failure ??= new ReadingFailure { Expected = expected, Value = value };
        }

        return false;
    }

    /// <summary>Fails for a reason that isn't a value's type, such as "unknown key 'colour'".</summary>
    /// <returns>False, for the marshaler to return.</returns>
    public bool Refuse(string reason)
    {
        if (!_isAttempt)
        {
            _failure ??= new ReadingFailure { Reason = reason };
        }

        return false;
    }

    /// <summary>
    /// Counts a traversal of a table by the slots it visits: a table can have a million empty ones, and be converted many
    /// times over.
    /// </summary>
    internal bool TryVisit(LuaTable table) => TryVisit(table.Capacity);

    internal bool TryVisit(int slots) => TryTake(slots / SlotsPerEntry);

    /// <summary>
    /// Charges an array of <paramref name="count"/> about to be allocated to the script, though the host is who will hold it.
    /// The memory limit alone would only stop one that is too large by itself, as what a conversion has made so far is
    /// nothing the engine can see. So all of it together may be no more than the limit.
    /// </summary>
    internal bool TryCharge<T>(long count)
    {
        var bytes = MemoryBudget.ArrayHeader + (count * Unsafe.SizeOf<T>());
        Engine.Memory.Charge(bytes);
        return TryAdd(bytes);
    }

    /// <summary>
    /// Counts what a conversion is about to make against the limit for all of it. Enough for a small object, which isn't
    /// worth a charge to the script.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryAdd(long bytes) => (_bytes += bytes) <= Engine.Memory.Max || Refuse(TooLarge);
}

/// <summary>What <see cref="LuaReading.BeginMade"/> interrupts.</summary>
internal readonly record struct MadeScope(long Bytes, List<LuaValue>? Held, bool Holds, bool Noted);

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
            if (LuaObjectBinding.IsQuotable(key))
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
    public string Describe(string start)
    {
        var place = PathFrom(start);
        var where = place.Length > 0 ? $"'{place}' " : "";
        return Reason is not null
            ? place.Length > 0 ? $"{Reason} (in '{place}')" : Reason
            : $"{where}is {LuaConversion.Describe(Value)}: {Expected} was expected";
    }
}
