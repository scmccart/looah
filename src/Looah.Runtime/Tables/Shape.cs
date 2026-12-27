namespace Looah;

/// <summary>
/// An engine's record layouts (design D2, D-038): a tree of <see cref="Shape"/>s from an empty root, each adding one
/// string key. It is bounded whatever keys scripts use: 16 keys per shape, 64 transitions per shape below the root and
/// <see cref="MaxShapes"/> shapes in all. Past a limit a table stores its keys in nodes instead, which behaves the same.
/// </summary>
/// <remarks>
/// A shape holds its parent strongly and its children weakly, so a layout that no table uses is collected with its key
/// strings, and one script can't use up the budget for good: the count is recomputed from the live tree when it
/// reaches the cap. Not thread-safe: it belongs to one engine (engine R8).
/// </remarks>
internal sealed class ShapeTree
{
    /// <summary>The most string keys a shaped table holds.</summary>
    public const int MaxKeys = 16;

    /// <summary>The most layouts that can follow one shape.</summary>
    public const int MaxTransitions = 64;

    /// <summary>The default for <see cref="MaxShapes"/>.</summary>
    public const int DefaultMaxShapes = 4096;

    private int _count = 1;   // the root
    private int _recountedAt = -1;
    private int _lastId;

    /// <summary>Creates a tree with an empty root.</summary>
    public ShapeTree(int maxShapes = DefaultMaxShapes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxShapes, 1);
        MaxShapes = maxShapes;
        Root = new Shape(this, null, [], ++_lastId);
    }

    /// <summary>The engine's budget, which tables made with this tree charge; null in tests of the tree alone.</summary>
    public MemoryBudget? Memory { get; init; }

    /// <summary>The shape with no keys, where every table with shapes starts.</summary>
    public Shape Root { get; }

    /// <summary>The most shapes alive at once, the root included.</summary>
    public int MaxShapes { get; }

    /// <summary>Shapes created and not yet found dead by a recount; at most <see cref="MaxShapes"/>.</summary>
    public int Count => _count;

    /// <summary>The shape <paramref name="from"/> plus <paramref name="key"/>, or null if a limit says to use nodes.</summary>
    public Shape? Extend(Shape from, LuaString key)
    {
        if (from.TryGetTransition(key, out var existing))
        {
            return existing;
        }

        // Out of ids only after two billion layouts: a script can't get one used twice (Shape.Id).
        if (from.Count >= MaxKeys || _lastId == int.MaxValue || !from.HasRoomForTransition(key))
        {
            return null;
        }

        if (_count >= MaxShapes)
        {
            // Only a collection can free shapes, so recount at most once per collection: at the cap, a script adding
            // new keys doesn't walk the tree on every write.
            var collections = GC.CollectionCount(0);
            if (collections == _recountedAt)
            {
                return null;
            }

            _recountedAt = collections;
            _count = 1 + Root.CountLiveBelow();
            if (_count >= MaxShapes)
            {
                return null;
            }
        }

        // Not charged: whether a dropped shape is made again depends on .NET's collector, and a refusal must not. The
        // tree is capped, and a trace counts the shapes that tables use.
        var next = new Shape(this, from, [.. from.Keys, key], ++_lastId);
        from.AddTransition(key, next);
        _count++;
        return next;
    }
}

/// <summary>
/// An immutable list of string keys in slot order, shared by every table that added the same keys in the same order
/// (D-038). Key lookups compare references first, then content, since equal strings may be different objects.
/// </summary>
internal sealed class Shape
{
    private TransitionMap? _transitions;
    private LuaString? _lastKey;
    private WeakReference<Shape>? _lastNext;

    /// <summary>The last trace that visited this shape (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;

    internal Shape(ShapeTree tree, Shape? parent, LuaString[] keys, int id)
    {
        Tree = tree;
        Parent = parent;
        Keys = keys;
        Id = id;
    }

    /// <summary>
    /// A number from 1 that no other shape of the tree has or had, even once this one is collected. Compiled code
    /// remembers it in place of the shape (<see cref="FieldSite"/>).
    /// </summary>
    public int Id { get; }

    /// <summary>The tree this shape belongs to.</summary>
    public ShapeTree Tree { get; }

    /// <summary>
    /// The shape this one extends by one key, or null for the root. Held so that a live shape keeps the chain from the
    /// root alive, and its layout stays shared.
    /// </summary>
    public Shape? Parent { get; }

    /// <summary>The keys, by slot.</summary>
    public LuaString[] Keys { get; }

    /// <summary>The number of keys.</summary>
    public int Count => Keys.Length;

    /// <summary>The slot of <paramref name="key"/>, or -1.</summary>
    public int IndexOf(LuaString key)
    {
        var keys = Keys;
        for (var i = 0; i < keys.Length; i++)
        {
            if (ReferenceEquals(keys[i], key))
            {
                return i;
            }
        }

        for (var i = 0; i < keys.Length; i++)
        {
            if (keys[i].Equals(key))
            {
                return i;
            }
        }

        return -1;
    }

    internal bool TryGetTransition(LuaString key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Shape? next)
    {
        // Most shapes are followed by one key most of the time (records built the same way): try the last one taken
        // before the map. The memo holds the same weak reference, so it keeps nothing alive.
        if (ReferenceEquals(key, _lastKey) && _lastNext!.TryGetTarget(out next))
        {
            return true;
        }

        next = null;
        if (_transitions?.Find(key) is { } weak && weak.TryGetTarget(out next))
        {
            _lastKey = key;
            _lastNext = weak;
            return true;
        }

        return false;
    }

    // The root is bounded only by the tree's shape cap: its transitions are the first keys of every record type, and a
    // per-shape limit there would let 64 record types turn shapes off for everything after them. A key too many others
    // collide with gets no transition either (TransitionMap), unless it has one, whose shape was collected.
    internal bool HasRoomForTransition(LuaString key)
    {
        if (_transitions is null)
        {
            return true;
        }

        var limit = Parent is null ? Tree.MaxShapes : ShapeTree.MaxTransitions;
        if (_transitions.Count >= limit)
        {
            _transitions.RemoveDead();
        }

        return _transitions.Count < limit && (_transitions.HasRoom(key) || _transitions.Find(key) is not null);
    }

    internal void AddTransition(LuaString key, Shape next)
    {
        _transitions ??= new TransitionMap();
        if (_transitions.Find(key) is { } weak)
        {
            weak.SetTarget(next);
        }
        else
        {
            _transitions.Add(key, next);
        }
    }

    // Counts the live shapes below this one, dropping dead transitions on the way. Depth is at most MaxKeys.
    internal int CountLiveBelow()
    {
        if (_transitions is null)
        {
            return 0;
        }

        _transitions.RemoveDead();
        var count = 0;
        for (var i = 0; i < _transitions.Count; i++)
        {
            if (_transitions.ShapeAt(i) is { } child)
            {
                count += 1 + child.CountLiveBelow();
            }
        }

        return count;
    }
}
