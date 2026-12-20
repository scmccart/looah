using System.Runtime.CompilerServices;

namespace MiniVm;

/// <summary>
/// Layout C: an array part sized by Lua 5.1's rule at rehash, plus open addressing with linear probing over
/// one entry array that stores each key's hash, so a probe compares an <c>int</c> before touching the key.
/// Removing a key keeps it with a nil value (a tombstone that <c>next</c> can still find); tombstones are
/// reused by a later insert on the same probe path and dropped at rehash. Load factor at most 3/4.
/// </summary>
public sealed class OpenTable : LuaTable
{
    private struct Entry
    {
        public Value Key;
        public Value Val;
        public int Hash;
    }

    private Value[] _array = [];
    private Entry[] _entries = [];
    /// <summary>Slots with a key (live or tombstone).</summary>
    private int _used;

    public OpenTable(int narr = 0, int nhash = 0)
    {
        if (narr > 0) _array = new Value[narr];
        if (nhash > 0) AllocEntries(nhash);
    }

    public override TableLayout Layout => TableLayout.Open;

    private void AllocEntries(int n)
    {
        // Capacity for n keys at load factor <= 3/4.
        var size = n <= 0 ? 0 : (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(n + (n + 2) / 3));
        if (size is > 0 and < 4) size = 4;
        _entries = size == 0 ? [] : new Entry[size];
        _used = 0;
    }

    public override Value Get(in Value key)
    {
        if (key.IsNumber)
        {
            var d = key.Number;
            var i = (int)d;
            if (i == d && (uint)(i - 1) < (uint)_array.Length) return _array[i - 1];
        }

        var idx = Find(key, key.GetHashCode());
        return idx >= 0 ? _entries[idx].Val : default;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Find(in Value key, int hash)
    {
        var e = _entries;
        if (e.Length == 0) return -1;
        var mask = e.Length - 1;
        var i = hash & mask;
        while (true)
        {
            ref var s = ref e[i];
            if (s.Key.IsNil) return -1;
            if (s.Hash == hash && s.Key.Equals(key)) return i;
            i = (i + 1) & mask;
        }
    }

    public override void Set(in Value key, in Value value)
    {
        OnWrite();
        if (key.IsNumber)
        {
            var d = key.Number;
            var i = (int)d;
            if (i == d)
            {
                if ((uint)(i - 1) < (uint)_array.Length)
                {
                    _array[i - 1] = value;
                    return;
                }
            }
            else if (double.IsNaN(d))
            {
                throw NaNIndex();
            }
        }
        else if (key.IsNil)
        {
            throw NilIndex();
        }

        var hash = key.GetHashCode();
        var e = _entries;
        if (e.Length > 0)
        {
            // One probe: find the key, remembering the first tombstone in case the key is absent.
            var mask = e.Length - 1;
            var i = hash & mask;
            var tomb = -1;
            while (true)
            {
                ref var s = ref e[i];
                if (s.Key.IsNil) break;
                if (s.Hash == hash && s.Key.Equals(key))
                {
                    s.Val = value;
                    return;
                }

                if (tomb < 0 && s.Val.IsNil) tomb = i;
                i = (i + 1) & mask;
            }

            if (value.IsNil) return;
            if (tomb >= 0)
            {
                e[tomb] = new Entry { Key = key, Val = value, Hash = hash };
                return;
            }

            if ((_used + 1) * 4 <= e.Length * 3)
            {
                e[i] = new Entry { Key = key, Val = value, Hash = hash };
                _used++;
                return;
            }
        }
        else if (value.IsNil)
        {
            return;
        }

        Rehash(key);
        if (AsArrayIndex(key, out var ai) && ai <= _array.Length) _array[ai - 1] = value;
        else InsertFresh(key, value, hash);
    }

    /// <summary>Inserts a key known to be absent, with room guaranteed (after a rehash).</summary>
    private void InsertFresh(in Value key, in Value value, int hash)
    {
        var e = _entries;
        var mask = e.Length - 1;
        var i = hash & mask;
        while (!e[i].Key.IsNil) i = (i + 1) & mask;
        e[i] = new Entry { Key = key, Val = value, Hash = hash };
        _used++;
    }

    private void Rehash(in Value extra)
    {
        Span<int> nums = stackalloc int[32];
        var totalInt = 0;
        var total = 0;
        for (var i = 0; i < _array.Length; i++)
        {
            if (_array[i].IsNil) continue;
            nums[CeilLog2(i + 1)]++;
            totalInt++;
            total++;
        }

        foreach (ref var s in _entries.AsSpan())
        {
            if (s.Val.IsNil) continue;
            total++;
            if (AsArrayIndex(s.Key, out var k))
            {
                nums[CeilLog2(k)]++;
                totalInt++;
            }
        }

        total++;
        if (AsArrayIndex(extra, out var ek))
        {
            nums[CeilLog2(ek)]++;
            totalInt++;
        }

        var asize = ComputeArraySize(nums, totalInt, out var inArray);
        var oldArray = _array;
        var oldEntries = _entries;
        if (asize != oldArray.Length)
        {
            var na = new Value[asize];
            Array.Copy(oldArray, na, Math.Min(asize, oldArray.Length));
            _array = na;
        }

        AllocEntries(total - inArray);
        for (var i = asize; i < oldArray.Length; i++)
        {
            if (oldArray[i].IsNil) continue;
            Value k = i + 1;
            InsertFresh(k, oldArray[i], k.GetHashCode());
        }

        foreach (ref var s in oldEntries.AsSpan())
        {
            if (s.Val.IsNil) continue;
            if (AsArrayIndex(s.Key, out var k) && k <= asize) _array[k - 1] = s.Val;
            else InsertFresh(s.Key, s.Val, s.Hash);
        }
    }

    public override int Length
    {
        get
        {
            var j = _array.Length;
            if (j > 0 && _array[j - 1].IsNil)
            {
                var i = 0;
                while (j - i > 1)
                {
                    var m = (i + j) / 2;
                    if (_array[m - 1].IsNil) j = m;
                    else i = m;
                }

                return i;
            }

            return _used == 0 ? j : UnboundSearch(j);
        }
    }

    public override bool Next(ref Value key, out Value value)
    {
        var i = NextIndex(key);
        for (; i < _array.Length; i++)
        {
            if (_array[i].IsNil) continue;
            key = i + 1;
            value = _array[i];
            return true;
        }

        for (i -= _array.Length; i < _entries.Length; i++)
        {
            ref var s = ref _entries[i];
            if (s.Val.IsNil) continue;
            key = s.Key;
            value = s.Val;
            return true;
        }

        value = default;
        return false;
    }

    private int NextIndex(in Value key)
    {
        if (key.IsNil) return 0;
        if (AsArrayIndex(key, out var i) && i <= _array.Length) return i;
        var idx = Find(key, key.GetHashCode());
        if (idx < 0) throw InvalidNext();
        return _array.Length + idx + 1;
    }

    protected override void Clear()
    {
        _array = [];
        _entries = [];
        _used = 0;
    }
}
