using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>What a conversion made: its bytes, and the Lua values in it, without what has an entry of its own.</summary>
internal readonly record struct Made(long Bytes, List<LuaValue>? Held);

/// <summary>
/// What scripts have put into the host's collections through views, counted against the memory limit for as long as it is
/// there (engine R4, D-088). The engine sees nothing of such a collection otherwise.
/// </summary>
/// <remarks>
/// There is an entry, with a weak reference, for each collection scripts added to, for each that a view's marshaler made of a
/// table, as a script can keep that by its view, and for each object that a conversion made to be an element. What isn't
/// known counts for too much rather than too little: a script picks what it replaces.
/// </remarks>
internal sealed class HostGrowth(LuaEngine engine)
{
    // An entry, its weak reference and handle, and its place in the dictionary.
    private const int EntrySize = 200;
    private const int MinPrune = 16;

    // By the object's identity hash, which no script can see or choose.
    private readonly Dictionary<int, Entry> _entries = [];
    private Entry? _last;
    private int _used;
    private int _pruneAt = MinPrune;

    /// <summary>The objects known (tests).</summary>
    internal int Count => _used;

    /// <summary>The entry of a collection, or null if scripts put nothing in it that counts.</summary>
    public Entry? Known(object collection)
    {
        if (_last is { } last && last.IsOf(collection))
        {
            return last;
        }

        _entries.TryGetValue(RuntimeHelpers.GetHashCode(collection), out var entry);
        while (entry is not null && !entry.IsOf(collection))
        {
            entry = entry.Next;
        }

        return entry is null ? null : _last = entry;
    }

    /// <summary>
    /// Charges an element about to be put into a collection, and what the collection grows by. Call it before changing
    /// anything, as it may raise an error, and <see cref="Entry.Added"/> or <see cref="Entry.Replaced"/> of the result after.
    /// </summary>
    /// <param name="collection">The collection.</param>
    /// <param name="kind">Its kind.</param>
    /// <param name="count">How many elements it has.</param>
    /// <param name="grows">The storage it is about to allocate.</param>
    /// <param name="item">The element.</param>
    /// <param name="made">What its conversion made.</param>
    /// <param name="key">What the key takes, if there is a new one.</param>
    /// <returns>Null if there is nothing to note after.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entry? Prepare<T>(object collection, HostKind kind, int count, long grows, T item, in Made made, long key = 0) =>
        !RuntimeHelpers.IsReferenceOrContainsReferences<T>() && grows + key == 0 ? null : PrepareEntry(collection, kind, count, grows, item, made, key);

    private Entry? PrepareEntry<T>(object collection, HostKind kind, int count, long grows, T item, in Made made, long key)
    {
        if (ViewElement<T>.IsObject && made.Bytes > 0)
        {
            Track(item!, null, 0, made);
        }

        if ((ViewElement<T>.IsObject || !RuntimeHelpers.IsReferenceOrContainsReferences<T>()) && grows + key == 0)
        {
            return null;
        }

        // A measurement couldn't find them there.
        if ((ViewElement<T>.IsLua ? !kind.IsNets(collection) && IsCollected(item) : ViewElement<T>.IsRecord && made.Held is not null) && engine.Memory.Max < long.MaxValue)
        {
            LuaErrors.Run(engine.Current, "a Lua object can't be kept in this collection, where it isn't counted against the memory limit");
        }

        var entry = Known(collection) ?? Add(collection);
        entry.Kind ??= kind;
        entry.Settle(count);
        engine.Memory.Charge(ViewElement<T>.SizeOf(item, made) + grows + key);
        return entry;
    }

    private static bool IsCollected<T>(T item) => item is LuaValue value ? value.AsObject() is not null : item is not null;

    /// <summary>Counts an object a conversion made, for as long as it lives.</summary>
    public void Track(object made, HostKind? kind, int count, in Made content)
    {
        var entry = Known(made);
        if (entry is null)
        {
            engine.Memory.Charge(content.Bytes);
            entry = Add(made);
        }

        // At most, and not in all: a marshaler may give one object many times, as an empty array is.
        entry.Kind ??= kind;
        var storage = kind?.Storage(made) ?? 0;
        var text = kind?.Text(made, null) ?? long.MaxValue;
        entry.Made(count, text < long.MaxValue ? text : Math.Max(0, content.Bytes - storage), storage, content.Held);
    }

    private Entry Add(object collection)
    {
        engine.Memory.Charge(EntrySize);
        if (_used >= _pruneAt)
        {
            Prune();
        }

        var entry = new Entry(collection);
        Link(entry, RuntimeHelpers.GetHashCode(collection));
        return _last = entry;
    }

    private void Link(Entry entry, int hash)
    {
        ref var first = ref CollectionsMarshal.GetValueRefOrAddDefault(_entries, hash, out _);
        entry.Next = first;
        first = entry;
        _used++;
    }

    // Drops the entries of what .NET has collected. The next time is after as many additions as are left.
    private void Prune()
    {
        var entries = _entries.ToArray();
        _entries.Clear();
        _used = 0;
        foreach (var (hash, first) in entries)
        {
            for (var entry = first; entry is not null;)
            {
                var next = entry.Next;
                if (entry.Collection.TryGetTarget(out _))
                {
                    Link(entry, hash);
                }

                entry = next;
            }
        }

        _pruneAt = Math.Max(MinPrune, _used * 2);
    }

    /// <summary>Reports the sizes, as weakly held: .NET may not have collected yet what the host has dropped.</summary>
    public void MeasureMemory(MemoryTrace trace)
    {
        trace.AddScan(_used);
        trace.Growth = this;
        foreach (var first in _entries.Values)
        {
            for (var entry = first; entry is not null; entry = entry.Next)
            {
                trace.AddWeaklyHeld(default, EntrySize + (entry.Collection.TryGetTarget(out var collection) ? entry.Measure(collection, trace) : 0));
            }
        }
    }

    /// <summary>Marks the Lua values in the collections, once all else is marked.</summary>
    public void MarkHeld(MemoryTrace trace)
    {
        foreach (var first in _entries.Values)
        {
            for (var entry = first; entry is not null; entry = entry.Next)
            {
                if (entry.Collection.TryGetTarget(out var collection))
                {
                    trace.MarkAll(CollectionsMarshal.AsSpan(entry.Held));
                    entry.Kind?.Mark(collection, engine, trace);
                }
            }
        }
    }

    /// <summary>What scripts put into one collection, or what an element made for them takes.</summary>
    internal sealed class Entry(object collection)
    {
        // The elements that scripts are taken to have put there, never more than there are, and the least that one of them
        // takes. So what they all take is at least that many times the least, and taking the least off for an element of
        // unknown size never takes off too much.
        private int _elements;
        private long _least = long.MaxValue;
        private long _storage;

        public WeakReference<object> Collection { get; } = new(collection);

        public Entry? Next { get; set; }

        public HostKind? Kind { get; set; }

        /// <summary>What the elements take beside the collection's own storage.</summary>
        public long Contents { get; private set; }

        /// <summary>Lua values that were in the table the object was made of.</summary>
        public List<LuaValue>? Held { get; private set; }

        /// <summary>All it counts for (tests).</summary>
        internal long Total => Contents + _storage;

        public bool IsOf(object other) => Collection.TryGetTarget(out var target) && ReferenceEquals(target, other);

        /// <summary>Notes what a conversion made.</summary>
        public void Made(int count, long contents, long storage, List<LuaValue>? held)
        {
            Contents = Math.Max(Contents, contents);
            _storage = Math.Max(_storage, storage);
            Held ??= held;
            _elements = count;
            _least = 0;
        }

        /// <summary>Notes an element added.</summary>
        /// <param name="size">What it takes.</param>
        /// <param name="grown">What the collection's storage grew by.</param>
        /// <param name="count">How many elements there are now.</param>
        public void Added(long size, long grown, int count)
        {
            _elements = Math.Min(_elements + 1, count);
            _storage += grown;
            Contents += size;
            _least = Math.Min(_least, size);
        }

        /// <summary>Notes an element replaced by one that takes <paramref name="size"/>.</summary>
        /// <param name="size">What the new one takes.</param>
        /// <param name="old">What the old one took, or null if that can't be told.</param>
        /// <param name="count">How many elements there are.</param>
        public void Replaced(long size, long? old, int count)
        {
            Contents = Math.Max(0, Contents + size - (old ?? Least(count)));
            _elements = Math.Min(_elements + 1, count);
            _least = Math.Min(_least, size);
        }

        /// <summary>Notes an element removed.</summary>
        /// <param name="old">What it took, or null if that can't be told.</param>
        /// <param name="grown">What the collection's storage grew by, which is less than nothing.</param>
        /// <param name="count">How many elements there were.</param>
        public void Removed(long? old, long grown, int count)
        {
            Contents = Math.Max(0, Contents - (old ?? Least(count)));
            _storage = Math.Max(0, _storage + grown);
            _elements = Math.Min(_elements, count - 1);
            Settle(count - 1);
        }

        // Nothing while the element could be one of the host's, which isn't counted.
        private long Least(int count) => _elements < count || _least == long.MaxValue ? 0 : _least;

        /// <summary>Takes off what the host has removed, now that there are <paramref name="count"/>: which can't be told.</summary>
        public void Settle(int count)
        {
            if (count == 0)
            {
                Contents = 0;
                Held = null;
                _elements = 0;
                _least = long.MaxValue;
            }
            else if (count < _elements)
            {
                Contents = (long)(Contents * ((double)count / _elements));
                _elements = count;
            }
        }

        /// <summary>What it counts for: no more than is there, where that can be seen without running a host's code.</summary>
        public long Measure(object collection, MemoryTrace trace)
        {
            if (Kind is { } kind && kind.IsNets(collection))
            {
                Settle(kind.Count(collection));
                _storage = Math.Min(_storage, kind.Storage(collection));
                Contents = Math.Min(Contents, kind.Text(collection, trace));
            }

            return Contents + _storage;
        }
    }
}

/// <summary>How to look at a kind of collection. Without state, so there is one for each kind.</summary>
internal abstract class HostKind
{
    /// <summary>Whether it is one of .NET's own, so that looking at it runs none of the host's code.</summary>
    public abstract bool IsNets(object collection);

    public abstract int Count(object collection);

    /// <summary>What its storage takes, or for one that isn't .NET's own, about what it needs.</summary>
    public abstract long Storage(object collection);

    /// <summary>What the elements of one of .NET's own take beside its storage, or the largest number if they don't tell.</summary>
    public abstract long Text(object collection, MemoryTrace? trace);

    /// <summary>Marks the Lua values in one of .NET's own.</summary>
    public abstract void Mark(object collection, LuaEngine engine, MemoryTrace trace);
}

/// <summary>Lists of <typeparamref name="T"/>. The methods for a list of known type are for the views.</summary>
internal sealed class ListKind<T> : HostKind
{
    public static readonly ListKind<T> Instance = new();

    public override bool IsNets(object collection) => collection is List<T> or T[];

    public override int Count(object collection) => ((ICollection<T>)collection).Count;

    public override long Storage(object collection) => StorageOf((ICollection<T>)collection);

    public static long StorageOf(ICollection<T> list) => Unsafe.SizeOf<T>() * list switch
    {
        List<T> own => own.Capacity,
        T[] array => array.Length,
        _ => 2L * list.Count,
    };

    /// <summary>What adding an element will allocate.</summary>
    public static long GrowthOf(ICollection<T> list) => Unsafe.SizeOf<T>() * list switch
    {
        List<T> own => own.Count < own.Capacity ? 0 : Math.Max(4L, own.Capacity),
        _ => 2L,
    };

    public override long Text(object collection, MemoryTrace? trace)
    {
        if (typeof(T) != typeof(string))
        {
            return ViewElement<T>.IsSized ? 0 : long.MaxValue;
        }

        var items = ItemsOf(collection);
        trace?.AddScan(items.Length);
        var size = 0L;
        foreach (var item in items)
        {
            size += ViewElement<T>.SizeOf(item, default);
        }

        return size;
    }

    public override void Mark(object collection, LuaEngine engine, MemoryTrace trace)
    {
        if (ViewElement<T>.IsLua)
        {
            var items = ItemsOf(collection);
            trace.AddScan(items.Length);
            foreach (var item in items)
            {
                trace.Mark(ViewElement<T>.ToLua(engine, item));
            }
        }
    }

    private static ReadOnlySpan<T> ItemsOf(object collection) => collection switch
    {
        T[] array => array,
        List<T> list => CollectionsMarshal.AsSpan(list),
        _ => default,
    };
}

/// <summary>Dictionaries of <typeparamref name="TKey"/> and <typeparamref name="TValue"/>.</summary>
internal sealed class DictionaryKind<TKey, TValue> : HostKind
    where TKey : notnull
{
    /// <summary>What an entry of a <see cref="Dictionary{TKey, TValue}"/> takes beside its key and value, with its bucket.</summary>
    public const int EntryOverhead = 12;

    public static readonly DictionaryKind<TKey, TValue> Instance = new();

    private static long EntrySize => Unsafe.SizeOf<(TKey, TValue)>() + EntryOverhead;

    public override bool IsNets(object collection) => collection is Dictionary<TKey, TValue>;

    public override int Count(object collection) => ((ICollection<KeyValuePair<TKey, TValue>>)collection).Count;

    public override long Storage(object collection) => StorageOf((ICollection<KeyValuePair<TKey, TValue>>)collection);

    public static long StorageOf(ICollection<KeyValuePair<TKey, TValue>> dictionary) =>
        EntrySize * (dictionary is Dictionary<TKey, TValue> own ? own.Capacity : 2L * dictionary.Count);

    /// <summary>What adding an entry will allocate, about: a <see cref="Dictionary{TKey, TValue}"/> grows to a prime number.</summary>
    public static long GrowthOf(ICollection<KeyValuePair<TKey, TValue>> dictionary) =>
        EntrySize * (dictionary is not Dictionary<TKey, TValue> own ? 2L : own.Count < own.Capacity ? 0 : Math.Max(3L, own.Capacity));

    public override long Text(object collection, MemoryTrace? trace)
    {
        if (!ViewElement<TKey>.IsSized || !ViewElement<TValue>.IsSized)
        {
            return long.MaxValue;
        }

        if (typeof(TKey) != typeof(string) && typeof(TValue) != typeof(string))
        {
            return 0;
        }

        var entries = (Dictionary<TKey, TValue>)collection;
        trace?.AddScan(entries.Count);
        var size = 0L;
        foreach (var (key, item) in entries)
        {
            size += ViewElement<TKey>.SizeOf(key, default) + ViewElement<TValue>.SizeOf(item, default);
        }

        return size;
    }

    public override void Mark(object collection, LuaEngine engine, MemoryTrace trace)
    {
        if ((ViewElement<TKey>.IsLua || ViewElement<TValue>.IsLua) && collection is Dictionary<TKey, TValue> entries)
        {
            trace.AddScan(entries.Count);
            foreach (var (key, item) in entries)
            {
                if (ViewElement<TKey>.IsLua)
                {
                    trace.Mark(ViewElement<TKey>.ToLua(engine, key));
                }

                if (ViewElement<TValue>.IsLua)
                {
                    trace.Mark(ViewElement<TValue>.ToLua(engine, item));
                }
            }
        }
    }
}

/// <summary>What an element of a collection is, as far as its type tells.</summary>
internal static class ViewElement<T>
{
    private static readonly bool IsLuaType = typeof(T) == typeof(LuaValue) || typeof(LuaObject).IsAssignableFrom(typeof(T));

    /// <summary>Whether it is a Lua value, which a measurement marks.</summary>
    public static bool IsLua => RuntimeHelpers.IsReferenceOrContainsReferences<T>() && typeof(T) != typeof(string) && IsLuaType;

    /// <summary>Whether it is an object that isn't a string or a Lua value: one that a conversion made has an entry of its own.</summary>
    public static bool IsObject => !typeof(T).IsValueType && typeof(T) != typeof(string) && !IsLuaType;

    /// <summary>Whether it is a struct with references in it, whose size only its conversion tells.</summary>
    public static bool IsRecord => typeof(T).IsValueType && RuntimeHelpers.IsReferenceOrContainsReferences<T>() && !IsLuaType;

    /// <summary>Whether to ask a conversion what it made.</summary>
    public static bool IsNoted => RuntimeHelpers.IsReferenceOrContainsReferences<T>();

    /// <summary>Whether an element itself tells what it takes: a string, a Lua value, or one without references.</summary>
    public static bool IsSized => !IsObject && !IsRecord;

    /// <summary>What an element takes in the collection's count, beside its place.</summary>
    public static long SizeOf(T item, in Made made) => SizeOf(item) ?? made.Bytes;

    /// <summary>The same, or null if only its conversion told.</summary>
    public static long? SizeOf(T item) =>
        typeof(T) == typeof(string) ? item is null ? 0 : MemoryBudget.TextBytes(Unsafe.As<T, string>(ref item).Length)
        : IsRecord ? null
        : 0;

    public static LuaValue ToLua(LuaEngine engine, T item) => LuaMarshal.ToLua<T, LuaValueMarshaler<T>>(engine, item);
}
