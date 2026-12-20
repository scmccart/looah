namespace MiniVm;

/// <summary>
/// Layout A (baseline): a dense 1-based array part whose length is always a border, plus a .NET
/// <see cref="Dictionary{TKey,TValue}"/>. <c>next</c> keeps a cached enumerator so traversal is O(1) per step;
/// .NET's dictionary allows overwriting and removing during enumeration, which covers Lua's rule.
/// </summary>
public sealed class DictTable : LuaTable
{
    private Value[] _array;
    private int _count;
    private Dictionary<Value, Value>? _hash;

    private Dictionary<Value, Value>.Enumerator _iter;
    private Value _iterKey;
    private bool _iterLive;

    public DictTable(int arrayCapacity = 0, int hashCapacity = 0)
    {
        _array = arrayCapacity > 0 ? new Value[arrayCapacity] : [];
        if (hashCapacity > 0) _hash = new Dictionary<Value, Value>(hashCapacity);
    }

    public override TableLayout Layout => TableLayout.Dictionary;

    public override int Length => _count;

    public override Value Get(in Value key)
    {
        if (key.IsNumber)
        {
            var d = key.Number;
            var i = (int)d;
            if (i == d && (uint)(i - 1) < (uint)_count) return _array[i - 1];
        }

        return _hash is not null && _hash.TryGetValue(key, out var v) ? v : default;
    }

    public override void Set(in Value key, in Value value)
    {
        OnWrite();
        if (key.IsNumber)
        {
            var d = key.Number;
            if (double.IsNaN(d)) throw NaNIndex();
            var i = (int)d;
            if (i == d && i >= 1)
            {
                if (i <= _count)
                {
                    _array[i - 1] = value;
                    if (i == _count && value.IsNil) ShrinkBorder();
                    return;
                }

                if (i == _count + 1 && !value.IsNil)
                {
                    Append(value);
                    return;
                }
            }
        }
        else if (key.IsNil)
        {
            throw NilIndex();
        }

        if (value.IsNil)
        {
            _hash?.Remove(key);
            return;
        }

        (_hash ??= new Dictionary<Value, Value>())[key] = value;
    }

    private void Append(in Value value)
    {
        if (_count == _array.Length) Array.Resize(ref _array, Math.Max(4, _count * 2));
        _array[_count++] = value;
        _hash?.Remove(_count);
        // Migrate following integer keys out of the hash part.
        while (_hash is { Count: > 0 } && _hash.Remove(Value.FromNumber(_count + 1), out var next))
        {
            if (_count == _array.Length) Array.Resize(ref _array, _count * 2);
            _array[_count++] = next;
        }
    }

    private void ShrinkBorder()
    {
        // Every slot dropped here is nil, so _count stays a border and nothing is lost.
        while (_count > 0 && _array[_count - 1].IsNil) _count--;
    }

    public override bool Next(ref Value key, out Value value)
    {
        int start;
        if (key.IsNil)
        {
            start = 0;
        }
        else if (AsArrayIndex(key, out var ai) && ai <= _count)
        {
            start = ai;
        }
        else if (_iterLive && _iterKey.Equals(key))
        {
            return Advance(ref key, out value);
        }
        else if (_hash is not null && _hash.ContainsKey(key))
        {
            // Out-of-sequence call: find the key by scanning, then continue after it.
            _iter = _hash.GetEnumerator();
            while (_iter.MoveNext() && !_iter.Current.Key.Equals(key))
            {
            }

            return Advance(ref key, out value);
        }
        else if (AsArrayIndex(key, out ai) && ai <= _array.Length)
        {
            // An array key cleared during traversal (the border moved below it).
            start = _count;
        }
        else
        {
            throw InvalidNext();
        }

        for (var i = start; i < _count; i++)
        {
            if (_array[i].IsNil) continue;
            key = i + 1;
            value = _array[i];
            return true;
        }

        if (_hash is null)
        {
            value = default;
            return false;
        }

        _iter = _hash.GetEnumerator();
        return Advance(ref key, out value);
    }

    private bool Advance(ref Value key, out Value value)
    {
        try
        {
            if (_iter.MoveNext())
            {
                key = _iter.Current.Key;
                value = _iter.Current.Value;
                _iterKey = key;
                _iterLive = true;
                return true;
            }
        }
        catch (InvalidOperationException)
        {
            // A new key was added during traversal: undefined in Lua; report it as Lua's error.
            _iterLive = false;
            throw InvalidNext();
        }

        _iterLive = false;
        value = default;
        return false;
    }

    protected override void Clear()
    {
        _array = [];
        _count = 0;
        _hash = null;
        _iterLive = false;
    }
}
