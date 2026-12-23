namespace Looah;

/// <summary>
/// A shape's transitions: the next key, and weakly the shape it leads to. Not a <c>Dictionary</c>, which a script could
/// fill with first keys of one hash, so that every new record searched thousands (D-082). Here a chain is at most
/// <see cref="KeyedHash.MaxChain"/> long and a key that would lengthen one gets no transition: sharing a layout is only
/// an optimisation, and the table uses nodes.
/// </summary>
/// <remarks>
/// A dead transition counts until <see cref="RemoveDead"/>. Whether a table keeps its shape decides its traversal order,
/// so <see cref="HasRoom"/> must not depend on when .NET collected something.
/// </remarks>
internal sealed class TransitionMap
{
    private Entry[] _entries = new Entry[2];
    private int[] _buckets = new int[2];   // one more than the first entry's index, or 0
    private int _sweptAt = -1;             // the collections there had been at the last RemoveDead

    /// <summary>The transitions, dead ones included until <see cref="RemoveDead"/>.</summary>
    public int Count { get; private set; }

    /// <summary>The transition for a key, whose shape may be dead; null if there is none.</summary>
    public WeakReference<Shape>? Find(LuaString key)
    {
        for (var i = First(key); i >= 0; i = _entries[i].Next)
        {
            if (_entries[i].Key.Equals(key))
            {
                return _entries[i].Shape;
            }
        }

        return null;
    }

    /// <summary>Whether <see cref="Add"/> may take this key, which <see cref="Find"/> didn't find.</summary>
    public bool HasRoom(LuaString key)
    {
        var length = 0;
        for (var i = First(key); i >= 0; i = _entries[i].Next)
        {
            length++;
        }

        return length < KeyedHash.MaxChain;
    }

    /// <summary>Adds a key that <see cref="Find"/> didn't find and <see cref="HasRoom"/> accepted.</summary>
    public void Add(LuaString key, Shape shape)
    {
        if (Count == _entries.Length)
        {
            // Doubling only splits chains.
            Array.Resize(ref _entries, Count * 2);
            _buckets = new int[_entries.Length];
            for (var i = 0; i < Count; i++)
            {
                Link(i);
            }
        }

        _entries[Count] = new Entry { Key = key, Shape = new WeakReference<Shape>(shape) };
        Link(Count);
        Count++;
    }

    /// <summary>
    /// Drops the transitions whose shapes were collected. The size stays, so no chain grows. Only a collection can kill a
    /// shape, so it does nothing if none has run since the last time: a full map isn't searched at every write.
    /// </summary>
    public void RemoveDead()
    {
        var collections = GC.CollectionCount(0);
        if (collections == _sweptAt)
        {
            return;
        }

        _sweptAt = collections;
        Array.Clear(_buckets);
        var old = Count;
        Count = 0;
        for (var i = 0; i < old; i++)
        {
            if (_entries[i].Shape.TryGetTarget(out _))
            {
                _entries[Count] = _entries[i];
                Link(Count);
                Count++;
            }
        }

        Array.Clear(_entries, Count, old - Count);
    }

    /// <summary>The shape of transition <paramref name="index"/>, below <see cref="Count"/>, or null if it is dead.</summary>
    public Shape? ShapeAt(int index) => _entries[index].Shape.TryGetTarget(out var shape) ? shape : null;

    private int First(LuaString key) => _buckets[key.GetHashCode() & (_buckets.Length - 1)] - 1;

    private void Link(int entry)
    {
        ref var bucket = ref _buckets[_entries[entry].Key.GetHashCode() & (_buckets.Length - 1)];
        _entries[entry].Next = bucket - 1;
        bucket = entry + 1;
    }

    private struct Entry
    {
        public LuaString Key;
        public WeakReference<Shape> Shape;

        // The next entry of the bucket, or -1.
        public int Next;
    }
}
