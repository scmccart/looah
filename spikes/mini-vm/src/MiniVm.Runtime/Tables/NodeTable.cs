using System.Runtime.CompilerServices;

namespace MiniVm;

/// <summary>
/// Layout B: an array part sized by Lua 5.1's rule at rehash, plus a power-of-two node array using chained
/// scatter with Brent's variation (a colliding key that is not in its main position is moved out), and a
/// free-slot pointer that only moves down; when it runs out the table is rehashed. Written from the manual's
/// semantics and the published design of Lua 5.1's tables, not from its code.
/// Removing a key leaves its node with a nil value ("dead"), so <c>next</c> still finds the key mid-traversal.
/// </summary>
public sealed class NodeTable : LuaTable
{
    private struct Node
    {
        public Value Key;
        public Value Val;
        /// <summary>Index of the next node in the collision chain, or -1.</summary>
        public int Next;
    }

    private Value[] _array = [];
    private Node[] _node = [];
    private int _lastFree;

    public NodeTable(int narr = 0, int nhash = 0)
    {
        if (narr > 0) _array = new Value[narr];
        if (nhash > 0) AllocNodes(nhash);
    }

    public override TableLayout Layout => TableLayout.Node;

    private void AllocNodes(int n)
    {
        var size = n <= 0 ? 0 : (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)n);
        _node = size == 0 ? [] : new Node[size];
        for (var i = 0; i < size; i++) _node[i].Next = -1;
        _lastFree = size;
    }

    public override Value Get(in Value key)
    {
        if (key.IsNumber)
        {
            var d = key.Number;
            var i = (int)d;
            if (i == d && (uint)(i - 1) < (uint)_array.Length) return _array[i - 1];
        }

        var idx = Find(key);
        return idx >= 0 ? _node[idx].Val : default;
    }

    /// <summary>The node holding <paramref name="key"/> (possibly dead), or -1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Find(in Value key)
    {
        var nodes = _node;
        if (nodes.Length == 0) return -1;
        var i = key.GetHashCode() & (nodes.Length - 1);
        do
        {
            ref var n = ref nodes[i];
            if (n.Key.Equals(key)) return i;
            i = n.Next;
        }
        while (i >= 0);

        return -1;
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

        var idx = Find(key);
        if (idx >= 0)
        {
            _node[idx].Val = value;
            return;
        }

        if (!value.IsNil) Insert(key, value);
    }

    private void Insert(in Value key, in Value value)
    {
        while (true)
        {
            var nodes = _node;
            if (nodes.Length == 0)
            {
                Rehash(key);
                if (TrySetArray(key, value)) return;
                continue;
            }

            var mask = nodes.Length - 1;
            var mp = key.GetHashCode() & mask;
            if (!nodes[mp].Val.IsNil)
            {
                var f = FreePos();
                if (f < 0)
                {
                    Rehash(key);
                    if (TrySetArray(key, value)) return;
                    continue;
                }

                var other = nodes[mp].Key.GetHashCode() & mask;
                if (other != mp)
                {
                    // The colliding node is out of its main position: move it to the free slot.
                    while (nodes[other].Next != mp) other = nodes[other].Next;
                    nodes[other].Next = f;
                    nodes[f] = nodes[mp];
                    nodes[mp].Next = -1;
                }
                else
                {
                    // The colliding node is in its main position: the new key takes the free slot.
                    nodes[f].Next = nodes[mp].Next;
                    nodes[mp].Next = f;
                    mp = f;
                }
            }

            nodes[mp].Key = key;
            nodes[mp].Val = value;
            return;
        }
    }

    private bool TrySetArray(in Value key, in Value value)
    {
        if (AsArrayIndex(key, out var i) && i <= _array.Length)
        {
            _array[i - 1] = value;
            return true;
        }

        return false;
    }

    private int FreePos()
    {
        while (_lastFree > 0)
        {
            _lastFree--;
            if (_node[_lastFree].Key.IsNil) return _lastFree;
        }

        return -1;
    }

    /// <summary>Recounts the keys (plus <paramref name="extra"/>), resizes both parts by Lua 5.1's rule and reinserts.</summary>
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

        foreach (ref var n in _node.AsSpan())
        {
            if (n.Val.IsNil) continue;
            total++;
            if (AsArrayIndex(n.Key, out var k))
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
        Resize(asize, total - inArray);
    }

    private void Resize(int asize, int hsize)
    {
        var oldArray = _array;
        var oldNodes = _node;
        if (asize != oldArray.Length)
        {
            var na = new Value[asize];
            Array.Copy(oldArray, na, Math.Min(asize, oldArray.Length));
            _array = na;
        }

        AllocNodes(hsize);
        // Array slots beyond the new size go to the hash part.
        for (var i = asize; i < oldArray.Length; i++)
            if (!oldArray[i].IsNil) Set(i + 1, oldArray[i]);
        foreach (ref var n in oldNodes.AsSpan())
            if (!n.Val.IsNil) Set(n.Key, n.Val);
    }

    public override int Length
    {
        get
        {
            var j = _array.Length;
            if (j > 0 && _array[j - 1].IsNil)
            {
                // Binary search for a border inside the array part.
                var i = 0;
                while (j - i > 1)
                {
                    var m = (i + j) / 2;
                    if (_array[m - 1].IsNil) j = m;
                    else i = m;
                }

                return i;
            }

            return _node.Length == 0 ? j : UnboundSearch(j);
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

        for (i -= _array.Length; i < _node.Length; i++)
        {
            ref var n = ref _node[i];
            if (n.Val.IsNil) continue;
            key = n.Key;
            value = n.Val;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>The traversal index after <paramref name="key"/>: array slots first, then nodes.</summary>
    private int NextIndex(in Value key)
    {
        if (key.IsNil) return 0;
        if (AsArrayIndex(key, out var i) && i <= _array.Length) return i;
        var idx = Find(key);
        if (idx < 0) throw InvalidNext();
        return _array.Length + idx + 1;
    }

    protected override void Clear()
    {
        _array = [];
        _node = [];
        _lastFree = 0;
    }
}
