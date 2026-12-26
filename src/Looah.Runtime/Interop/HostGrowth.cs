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
/// table, as a script can keep that by its view, and for each object that a conversion made to be put into a collection. What
/// isn't known counts for too much rather than too little: a script picks what it replaces.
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
    /// anything, as it may raise an error, and then note the change in the result.
    /// </summary>
    /// <param name="collection">The collection.</param>
    /// <param name="kind">Its kind.</param>
    /// <param name="count">How many elements it has.</param>
    /// <param name="grows">The storage it is about to allocate.</param>
    /// <param name="item">The element.</param>
    /// <param name="made">What its conversion made.</param>
    /// <param name="key">What the key takes, if there is a new one that isn't a plain value.</param>
    /// <returns>Null if there is nothing to note.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entry? Prepare<T>(object collection, HostKind kind, int count, long grows, T item, in Made made, long key = 0) =>
        !RuntimeHelpers.IsReferenceOrContainsReferences<T>() && grows + key == 0 ? null : PrepareEntry(collection, kind, count, grows, item, made, key);

    private Entry? PrepareEntry<T>(object collection, HostKind kind, int count, long grows, T item, in Made made, long key)
    {
        if (ViewElement<T>.IsObject && made.Bytes > 0)
        {
            Track(item!, null, 1, made);
        }

        if ((ViewElement<T>.IsObject || !RuntimeHelpers.IsReferenceOrContainsReferences<T>()) && grows + key == 0)
        {
            return null;
        }

        RefuseUnmarked(collection, kind, item, made);
        var size = ViewElement<T>.SizeOf(item, made) + grows + key;
        var entry = Known(collection);
        if (entry is null)
        {
            entry = Add(collection, size);
        }
        else
        {
            entry.Use(collection, kind, count);
            engine.Memory.Charge(size);
        }

        entry.Kind ??= kind;
        return entry;
    }

    /// <summary>Raises an error if <paramref name="item"/> has Lua values that a measurement couldn't find in the collection.</summary>
    public void RefuseUnmarked<T>(object collection, HostKind kind, T item, in Made made)
    {
        if ((ViewElement<T>.IsLua ? !kind.IsNets(collection) && IsCollected(item) : ViewElement<T>.IsRecord && made.Held is not null) && engine.Memory.Max < long.MaxValue)
        {
            LuaErrors.Run(engine.Current, "a Lua object can't be kept in this collection, where it isn't counted against the memory limit");
        }
    }

    private static bool IsCollected<T>(T item) => item is LuaValue value ? value.AsObject() is not null : item is not null;

    /// <summary>Counts an object a conversion made, for as long as it lives.</summary>
    public void Track(object made, HostKind? kind, int count, in Made content)
    {
        var entry = Known(made) ?? Add(made, content.Bytes);
        entry.Kind ??= kind;
        var storage = kind?.Storage(made) ?? 0;
        var text = kind?.Text(made, null) ?? long.MaxValue;
        entry.Made(count, text < long.MaxValue ? text : Math.Max(0, content.Bytes - storage), storage, content.Held);
    }

    // In one charge with what the entry will count: a measurement would forget that if it were charged before.
    private Entry Add(object collection, long size)
    {
        engine.Memory.Charge(EntrySize + size);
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

    /// <summary>
    /// Reports the sizes, as weakly held: .NET may not have collected yet what the host has dropped. What it has collected is
    /// forgotten first.
    /// </summary>
    public void MeasureMemory(MemoryTrace trace)
    {
        trace.AddScan(_used);
        trace.Growth = this;
        var size = 0L;
        var dead = false;
        foreach (var first in _entries.Values)
        {
            for (var entry = first; entry is not null; entry = entry.Next)
            {
                if (entry.Collection.TryGetTarget(out var collection))
                {
                    size += EntrySize + entry.Measure(collection, trace);
                }
                else
                {
                    dead = true;
                }
            }
        }

        if (dead)
        {
            Prune();
        }

        trace.AddWeaklyHeld(default, size);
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
                    trace.AddScan(entry.Held.Length);
                    foreach (var held in entry.Held)
                    {
                        if (held.TryGetTarget(out var value))
                        {
                            trace.Mark(new LuaValue(value));
                        }
                    }

                    entry.Kind?.Mark(collection, engine, trace);
                }
            }
        }
    }

    /// <summary>What scripts put into one collection, or what an object made for them takes.</summary>
    /// <remarks>
    /// Of the elements only their number is known, and the least and the most that one of the scripts' took. While the host
    /// changes nothing, they take no more than <see cref="Contents"/>, less the least for each of <c>_elements</c> that isn't
    /// really a script's. So to take the least off for an element of unknown size never takes off too much. And they never
    /// take more than the most for each, which ends the excess that adds up. Two things can be missed: what a known size of a
    /// host's element takes off, once each, and what a host's collection does while it is being changed.
    /// </remarks>
    internal sealed class Entry(object collection)
    {
        private int _elements;   // never more than there are
        private long _least = long.MaxValue;
        private long _most;
        private long _storage;

        public WeakReference<object> Collection { get; } = new(collection);

        public Entry? Next { get; set; }

        public HostKind? Kind { get; set; }

        /// <summary>What the elements take beside the collection's own storage.</summary>
        public long Contents { get; private set; }

        /// <summary>
        /// Lua values that were in the table the object was made of. Weakly: the object has those it needs, and one of them may
        /// lead to the object.
        /// </summary>
        public WeakReference<LuaObject>[] Held { get; private set; } = [];

        /// <summary>All it counts for (tests).</summary>
        internal long Total => Contents + _storage;

        public bool IsOf(object other) => Collection.TryGetTarget(out var target) && ReferenceEquals(target, other);

        /// <summary>Notes what a conversion made. At most, and not in all: a marshaler may give one object many times, as an empty array is.</summary>
        public void Made(int count, long contents, long storage, List<LuaValue>? held)
        {
            Contents = _most = Math.Max(Contents, contents);
            _storage = Math.Max(_storage, storage);
            _elements = count;
            _least = 0;
            if (held is not null)
            {
                Held = [.. held.Select(v => new WeakReference<LuaObject>(v.AsObject()!))];
            }
        }

        /// <summary>Notes an element about to be added.</summary>
        /// <param name="size">What it takes, without its key.</param>
        /// <param name="key">What its key takes.</param>
        /// <param name="grows">What the collection's storage grows by.</param>
        /// <param name="count">How many elements there will be.</param>
        public void Added(long size, long key, long grows, int count)
        {
            _storage += grows;
            Put(size, size + key, count);
            Cap();
        }

        /// <summary>Notes an element about to be replaced by one that takes <paramref name="size"/>.</summary>
        /// <param name="size">What the new one takes.</param>
        /// <param name="old">What the old one takes, or null if that can't be told.</param>
        /// <param name="count">How many elements there are.</param>
        /// <returns>What was taken off for the old one, for <see cref="Restore"/> if it stays.</returns>
        public long Replaced(long size, long? old, int count)
        {
            var taken = Math.Min(Contents, _elements < count ? 0 : old ?? Least);
            Contents -= taken;
            Put(size, size, count);
            Cap();
            return taken;
        }

        /// <summary>Counts an element again that was not replaced after all, or may not have been.</summary>
        public void Restore(long taken)
        {
            Contents += taken;
            _most = Math.Max(_most, taken);
            Cap();
        }

        /// <summary>Notes an element removed.</summary>
        /// <param name="size">What it took without its key, or null if that can't be told.</param>
        /// <param name="key">What its key took.</param>
        /// <param name="count">How many elements are left.</param>
        public void Removed(long? size, long key, int count)
        {
            // Nothing while it could be one of the host's, which isn't counted.
            if (_elements > count)
            {
                Contents = Math.Max(0, Contents - (size ?? Least) - key);
            }

            Settle(count);
        }

        private long Least => _least == long.MaxValue ? 0 : _least;

        private void Put(long size, long all, int count)
        {
            Contents += all;
            _elements = Math.Min(_elements + 1, count);
            _least = Math.Min(_least, size);
            _most = Math.Max(_most, all);
        }

        private void Cap() => Contents = Math.Min(Contents, _elements * _most);

        /// <summary>Takes off what the host has removed, now that there are <paramref name="count"/>.</summary>
        public void Settle(int count)
        {
            _elements = Math.Min(_elements, count);
            if (count == 0)
            {
                _least = long.MaxValue;
                _most = 0;
                Held = [];
            }

            Cap();
        }

        /// <summary>Settles before a script changes the collection, when a host's own can be looked at.</summary>
        public void Use(object collection, HostKind kind, int count)
        {
            Settle(count);
            if (!kind.IsNets(collection))
            {
                _storage = Math.Min(_storage, kind.Storage(collection));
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

            return Total;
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

    // Not a class derived from List<T>, which may implement the interface its own way.
    public override bool IsNets(object collection) => collection.GetType() == typeof(List<T>) || collection is T[];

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

    public override bool IsNets(object collection) => collection.GetType() == typeof(Dictionary<TKey, TValue>);

    public override int Count(object collection) => ((ICollection<KeyValuePair<TKey, TValue>>)collection).Count;

    public override long Storage(object collection) => StorageOf((ICollection<KeyValuePair<TKey, TValue>>)collection);

    public static long StorageOf(ICollection<KeyValuePair<TKey, TValue>> dictionary) =>
        EntrySize * (dictionary is Dictionary<TKey, TValue> own ? own.Capacity : 2L * dictionary.Count);

    /// <summary>
    /// What adding an entry will allocate, at most: a <see cref="Dictionary{TKey, TValue}"/> grows to the next prime number of
    /// a list, from twice its size. A measurement sees what it was.
    /// </summary>
    public static long GrowthOf(ICollection<KeyValuePair<TKey, TValue>> dictionary) =>
        EntrySize * (dictionary is not Dictionary<TKey, TValue> own ? 2L : own.Count < own.Capacity ? 0 : 4L + (own.Capacity * 3L / 2));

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
