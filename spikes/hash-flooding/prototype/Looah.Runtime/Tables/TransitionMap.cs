namespace Looah;

/// <summary>
/// A shape's transitions: the next key, and weakly the shape it leads to. Not a <c>Dictionary</c>, which a script could
/// fill with first keys of one hash, so that every new record searched thousands (D-082). Here a chain is at most
/// <see cref="KeyedHash.MaxChain"/> long and a key that would lengthen one gets no transition: sharing a layout is only
/// an optimisation, and the table uses nodes.
/// </summary>
internal sealed class TransitionMap
{
    private Entry[] _entries = new Entry[2];
    private int[] _buckets = new int[2];   // one more than the first entry's index, or 0

    /// <summary>The transitions, dead ones included until <see cref="RemoveDead"/>.</summary>
    public int Count { get; private set; }

    /// <summary>The transition for a key, whose shape may be dead; null if there is none.</summary>
    public WeakReference<Shape>? Find(LuaString key)
    {
        for (var i = _buckets[key.GetHashCode() & (_buckets.Length - 1)] - 1; i >= 0; i = _entries[i].Next)
        {
            if (_entries[i].Key.Equals(key))
            {
                return _entries[i].Shape;
            }
        }

        return null;
    }

    /// <summary>Whether <see cref="Add"/> will take this key.</summary>
    public bool HasRoom(LuaString key)
    {
        var length = 0;
        for (var i = _buckets[key.GetHashCode() & (_buckets.Length - 1)] - 1; i >= 0; i = _entries[i].Next)
        {
            if (!_entries[i].Shape.TryGetTarget(out _))
            {
                return true;   // Add takes its place
            }

            length++;
        }

        return length < KeyedHash.MaxChain;
    }

    /// <summary>Adds a key that <see cref="Find"/> didn't find and <see cref="HasRoom"/> accepted.</summary>
    public void Add(LuaString key, Shape shape)
    {
        for (var i = _buckets[key.GetHashCode() & (_buckets.Length - 1)] - 1; i >= 0; i = _entries[i].Next)
        {
            ref var e = ref _entries[i];
            if (!e.Shape.TryGetTarget(out _))
            {
                e.Key = key;
                e.Shape = new WeakReference<Shape>(shape);   // not the old one, which a memo may hold for the old key
                return;
            }
        }

        if (Count == _entries.Length)
        {
            Rebuild(Count * 2);   // doubling only splits chains
        }

        Append(key, new WeakReference<Shape>(shape));
    }

    /// <summary>Drops the transitions whose shapes were collected. The size stays, so no chain grows.</summary>
    public void RemoveDead() => Rebuild(_entries.Length);

    /// <summary>The live shapes led to.</summary>
    public IEnumerable<Shape> Live()
    {
        for (var i = 0; i < Count; i++)
        {
            if (_entries[i].Shape.TryGetTarget(out var shape))
            {
                yield return shape;
            }
        }
    }

    private void Rebuild(int size)
    {
        var old = _entries.AsSpan(0, Count);
        _entries = new Entry[size];
        _buckets = new int[size];
        Count = 0;
        foreach (ref var e in old)
        {
            if (e.Shape.TryGetTarget(out _))
            {
                Append(e.Key, e.Shape);
            }
        }
    }

    private void Append(LuaString key, WeakReference<Shape> shape)
    {
        ref var bucket = ref _buckets[key.GetHashCode() & (_buckets.Length - 1)];
        _entries[Count] = new Entry { Key = key, Shape = shape, Next = bucket - 1 };
        bucket = ++Count;
    }

    private struct Entry
    {
        public LuaString Key;
        public WeakReference<Shape> Shape;
        public int Next;
    }
}
