namespace MiniVm;

/// <summary>
/// A shared key layout (flyweights spike, F1): the string keys of a table in slot order. Shapes are immutable
/// and shared by every table that added the same keys in the same order; each holds its successors
/// (shape + key) in a copy-on-write array, so lookups take no lock.
/// </summary>
public sealed class Shape
{
    public static readonly Shape Root = new([]);

    private readonly string[] _keys;
    private (string Key, Shape Next)[] _transitions = [];

    private Shape(string[] keys) => _keys = keys;

    public int Count => _keys.Length;

    public string KeyAt(int i) => _keys[i];

    public int IndexOf(string key)
    {
        var keys = _keys;
        for (var i = 0; i < keys.Length; i++)
            if (string.Equals(keys[i], key))
                return i;
        return -1;
    }

    /// <summary>The shape with <paramref name="key"/> appended, shared with every table that took the same step.</summary>
    public Shape With(string key)
    {
        while (true)
        {
            var current = Volatile.Read(ref _transitions);
            foreach (var t in current)
                if (string.Equals(t.Key, key))
                    return t.Next;
            var next = new Shape([.. _keys, key]);
            if (Interlocked.CompareExchange(ref _transitions, [.. current, (key, next)], current) == current) return next;
        }
    }
}

/// <summary>
/// Table that stores only values, against a shared <see cref="Shape"/> (flyweights spike, F1). It holds string
/// keys only, up to <see cref="MaxKeys"/>. Removing a key leaves its slot holding nil, so <c>next</c> stays valid
/// during a traversal that clears fields. Any other key, or one key too many, moves the contents into a layout-B
/// <see cref="NodeTable"/> for good.
/// </summary>
public sealed class ShapedTable : LuaTable
{
    public const int MaxKeys = 16;

    private Shape _shape = Shape.Root;
    private Value[] _slots;
    private NodeTable? _fallback;

    public ShapedTable(int nhash = 0) => _slots = nhash > 0 ? new Value[Math.Min(nhash, MaxKeys)] : [];

    public override TableLayout Layout => TableLayout.Shaped;

    /// <summary>False once the table has fallen back to a node table.</summary>
    public bool IsShaped => _fallback is null;

    public Shape Shape => _shape;

    public override Value Get(in Value key)
    {
        if (_fallback is { } f) return f.Get(key);
        if (key.Ref is string s)
        {
            var i = _shape.IndexOf(s);
            if (i >= 0) return _slots[i];
        }

        return default;
    }

    public override void Set(in Value key, in Value value)
    {
        OnWrite();
        if (_fallback is { } f)
        {
            f.Set(key, value);
            return;
        }

        if (key.Ref is string s)
        {
            var i = _shape.IndexOf(s);
            if (i >= 0)
            {
                _slots[i] = value;
                return;
            }

            if (value.IsNil) return;
            var n = _shape.Count;
            if (n < MaxKeys)
            {
                if (_slots.Length == n) Array.Resize(ref _slots, Math.Min(MaxKeys, Math.Max(2, n * 2)));
                _slots[n] = value;
                _shape = _shape.With(s);
                return;
            }
        }
        else if (key.IsNil) throw NilIndex();
        else if (key.IsNumber && double.IsNaN(key.Number)) throw NaNIndex();

        Deopt().Set(key, value);
    }

    private NodeTable Deopt()
    {
        var f = new NodeTable(0, _shape.Count + 1);
        for (var i = 0; i < _shape.Count; i++)
            if (!_slots[i].IsNil)
                f.Set(_shape.KeyAt(i), _slots[i]);
        _fallback = f;
        _slots = [];
        _shape = Shape.Root;
        return f;
    }

    public override int Length => _fallback?.Length ?? 0;

    public override bool Next(ref Value key, out Value value)
    {
        if (_fallback is { } f) return f.Next(ref key, out value);
        int i;
        if (key.IsNil) i = 0;
        else if (key.Ref is string s && (i = _shape.IndexOf(s)) >= 0) i++;
        else throw InvalidNext();

        for (; i < _shape.Count; i++)
        {
            if (_slots[i].IsNil) continue;
            key = _shape.KeyAt(i);
            value = _slots[i];
            return true;
        }

        key = default;
        value = default;
        return false;
    }

    protected override void Clear()
    {
        _shape = Shape.Root;
        _slots = [];
        _fallback = null;
    }
}
