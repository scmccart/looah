using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// What scripts have added to the host's collections through one kind of view, counted against the memory limit for as
/// long as it is there (engine R4, D-088). The engine sees nothing of such a collection otherwise.
/// </summary>
/// <remarks>
/// It keeps a weak reference to each collection a script added to, how many elements it added and what those take. A
/// collection that has fewer elements than that has lost some of them, and counts for less in proportion.
/// </remarks>
/// <param name="memory">The engine's budget.</param>
/// <param name="count">How many elements a collection has.</param>
/// <param name="mark">Marks the Lua values in a collection, or null if its elements hold none.</param>
internal sealed class HostGrowth(MemoryBudget memory, Func<object, int> count, Action<object, MemoryTrace>? mark)
{
    // An entry, its weak reference and handle, and its place in the dictionary.
    private const int EntrySize = 160;
    private const int MinPrune = 16;

    // By the collection's identity hash, which no script can see or choose.
    private readonly Dictionary<int, Entry> _entries = [];
    private Entry? _last;
    private int _used;
    private int _pruneAt = MinPrune;

    /// <summary>The collections known (tests).</summary>
    internal int Count => _used;

    /// <summary>
    /// Charges <paramref name="bytes"/> about to be added to <paramref name="collection"/>. Call it before changing
    /// anything, as it may throw, and <see cref="Entry.Added"/> or <see cref="Entry.Replaced"/> of the result after.
    /// </summary>
    public Entry Charge(object collection, long bytes)
    {
        var entry = _last is { } last && last.IsOf(collection) ? last : Find(collection);
        memory.Charge(bytes);
        return entry;
    }

    /// <summary>The entry of a collection from which something is removed, or null if scripts added nothing to it.</summary>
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

        return entry;
    }

    private Entry Find(object collection)
    {
        if (Known(collection) is not { } entry)
        {
            memory.Charge(EntrySize);
            if (_used >= _pruneAt)
            {
                Prune();
            }

            entry = new Entry(collection);
            Link(entry, RuntimeHelpers.GetHashCode(collection));
        }

        _last = entry;
        return entry;
    }

    private void Link(Entry entry, int hash)
    {
        _entries.TryGetValue(hash, out var next);
        entry.Next = next;
        entry.Hash = hash;
        _entries[hash] = entry;
        _used++;
    }

    // Drops the entries of collections .NET has collected. The next time is after as many additions as are left.
    private void Prune()
    {
        var entries = new Entry[_entries.Count];
        _entries.Values.CopyTo(entries, 0);
        _entries.Clear();
        _used = 0;
        foreach (var first in entries)
        {
            for (var entry = first; entry is not null;)
            {
                var next = entry.Next;
                if (entry.Collection.TryGetTarget(out _))
                {
                    Link(entry, entry.Hash);
                }

                entry = next;
            }
        }

        _pruneAt = Math.Max(MinPrune, _used * 2);
    }

    public void MeasureMemory(MemoryTrace trace)
    {
        trace.AddScan(_used);
        foreach (var first in _entries.Values)
        {
            for (var entry = first; entry is not null; entry = entry.Next)
            {
                if (entry.Collection.TryGetTarget(out var collection))
                {
                    trace.AddBytes(EntrySize + entry.Settle(count(collection)));
                    mark?.Invoke(collection, trace);
                }
            }
        }
    }

    /// <summary>What scripts added to one collection.</summary>
    internal sealed class Entry(object collection)
    {
        private long _elements;
        private long _bytes;

        public WeakReference<object> Collection { get; } = new(collection);

        public Entry? Next { get; set; }

        public int Hash { get; set; }

        public bool IsOf(object other) => Collection.TryGetTarget(out var target) && ReferenceEquals(target, other);

        /// <summary>Notes an element of <paramref name="bytes"/> added.</summary>
        public void Added(long bytes)
        {
            _elements++;
            _bytes += bytes;
        }

        /// <summary>Notes an element replaced by one of <paramref name="bytes"/>.</summary>
        /// <param name="bytes">What the new one takes, beside its place in the collection.</param>
        /// <param name="old">What the old one took, or null if that can't be told.</param>
        /// <param name="count">The collection's size.</param>
        public void Replaced(long bytes, long? old, int count)
        {
            if (old is null && _elements < count)
            {
                // It may have been one of the host's, and is a script's now.
                _elements++;
                old = 0;
            }

            _bytes = Math.Max(0, _bytes + bytes - (old ?? Average));
        }

        /// <summary>Notes an element removed, which took <paramref name="bytes"/>, or null if that can't be told.</summary>
        public void Removed(long? bytes)
        {
            _bytes = Math.Max(0, _bytes - (bytes ?? Average));
            _elements = Math.Max(0, _elements - 1);
        }

        private long Average => _elements == 0 ? 0 : _bytes / _elements;

        /// <summary>What the elements added take, now that the collection has <paramref name="count"/>.</summary>
        public long Settle(int count)
        {
            if (count < _elements)
            {
                _bytes = (long)(_bytes * ((double)count / _elements));
                _elements = count;
            }

            return _bytes;
        }
    }
}
