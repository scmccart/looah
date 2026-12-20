namespace Looah.Spikes.Interop;

/// <summary>
/// Stand-in Lua table (design D2): a 1-based array part plus a hash part and a
/// metatable slot. Integral number keys from 1 to Count+1 go to the array part.
/// </summary>
public sealed class LuaTable
{
    private LuaValue[] _array;
    private int _count;
    private Dictionary<LuaValue, LuaValue>? _hash;

    public LuaTable(int arrayCapacity = 0, int hashCapacity = 0)
    {
        _array = arrayCapacity == 0 ? [] : new LuaValue[arrayCapacity];
        if (hashCapacity > 0) _hash = new Dictionary<LuaValue, LuaValue>(hashCapacity);
    }

    public LuaTable? Metatable { get; set; }

    /// <summary>The array part's border, Lua's <c>#t</c> for tables without holes.</summary>
    public int Length => _count;

    public int HashCount => _hash?.Count ?? 0;

    public LuaValue this[int index]
    {
        get => index >= 1 && index <= _count ? _array[index - 1] : GetSlow(LuaValue.FromNumber(index));
        set => Set(index, value);
    }

    public LuaValue this[string key]
    {
        get => _hash is not null && _hash.TryGetValue(LuaValue.FromString(key), out var v) ? v : default;
        set => SetHash(LuaValue.FromString(key), value);
    }

    public LuaValue Get(in LuaValue key)
    {
        if (key.TryGetNumber(out var d))
        {
            var i = (int)d;
            if (i == d && i >= 1 && i <= _count) return _array[i - 1];
        }

        return GetSlow(key);
    }

    private LuaValue GetSlow(in LuaValue key) =>
        _hash is not null && _hash.TryGetValue(key, out var v) ? v : default;

    public void Set(in LuaValue key, in LuaValue value)
    {
        if (key.IsNil) throw new LuaRuntimeException("table index is nil");
        if (key.TryGetNumber(out var d))
        {
            if (double.IsNaN(d)) throw new LuaRuntimeException("table index is NaN");
            var i = (int)d;
            if (i == d && i >= 1)
            {
                Set(i, value);
                return;
            }
        }

        SetHash(key, value);
    }

    public void Set(int index, in LuaValue value)
    {
        if (index >= 1 && index <= _count)
        {
            _array[index - 1] = value;
            if (value.IsNil && index == _count) Shrink();
            return;
        }

        if (index == _count + 1 && !value.IsNil)
        {
            if (_count == _array.Length) Array.Resize(ref _array, Math.Max(4, _count * 2));
            _array[_count++] = value;
            _hash?.Remove(LuaValue.FromNumber(index));
            MigrateFromHash();
            return;
        }

        SetHash(LuaValue.FromNumber(index), value);
    }

    public void Add(in LuaValue value) => Set(_count + 1, value);

    private void SetHash(in LuaValue key, in LuaValue value)
    {
        if (value.IsNil)
        {
            _hash?.Remove(key);
            return;
        }

        (_hash ??= new Dictionary<LuaValue, LuaValue>())[key] = value;
    }

    private void Shrink()
    {
        while (_count > 0 && _array[_count - 1].IsNil) _count--;
    }

    private void MigrateFromHash()
    {
        if (_hash is null || _hash.Count == 0) return;
        while (_hash.Remove(LuaValue.FromNumber(_count + 1), out var next))
        {
            if (_count == _array.Length) Array.Resize(ref _array, _count * 2);
            _array[_count++] = next;
        }
    }

    /// <summary>All entries: the array part in order, then the hash part.</summary>
    public IEnumerable<KeyValuePair<LuaValue, LuaValue>> Pairs()
    {
        for (var i = 0; i < _count; i++) yield return new(LuaValue.FromNumber(i + 1), _array[i]);
        if (_hash is null) yield break;
        foreach (var kv in _hash) yield return kv;
    }

    /// <summary>Allocation-free enumeration of the hash part, for generated code.</summary>
    public Dictionary<LuaValue, LuaValue>.Enumerator HashEntries() =>
        (_hash ?? EmptyHash).GetEnumerator();

    private static readonly Dictionary<LuaValue, LuaValue> EmptyHash = new();

    public ReadOnlySpan<LuaValue> ArrayPart => _array.AsSpan(0, _count);
}

public class LuaRuntimeException(string message) : Exception(message);
