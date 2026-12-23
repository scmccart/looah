using System.Numerics;
using System.Runtime.InteropServices;

namespace HashFlooding;

/// <summary>What a table does when a chain passes the threshold.</summary>
public enum Fallback
{
    /// <summary>Nothing: the product today, and (b) and (c), whose keys come with a different hash.</summary>
    None,

    /// <summary>(a) Rehash the table with the product's hash, started from a seed.</summary>
    Reseed,

    /// <summary>(a) with SipHash-1-3 and that seed.</summary>
    ReseedSip,

    /// <summary>(d) An error.</summary>
    Error,

    /// <summary>(e) A balanced tree over the table's nodes, ordered by hash and then content.</summary>
    Tree,

    /// <summary>(f) Nodes in insertion order, found through buckets of a hash keyed by a per-process secret.</summary>
    InsertionOrder,
}

/// <summary>A string key with its hash, as LuaString caches it.</summary>
public sealed class Key(byte[] bytes, int hash)
{
    public readonly byte[] Bytes = bytes;
    public readonly int Hash = hash;

    public bool Same(Key other) => ReferenceEquals(this, other)
        || (Hash == other.Hash && Bytes.Length == other.Bytes.Length && Bytes.AsSpan().SequenceEqual(other.Bytes));

    public int Compare(Key other)
    {
        var c = Hash.CompareTo(other.Hash);
        c = c != 0 ? c : Bytes.Length.CompareTo(other.Bytes.Length);
        return c != 0 ? c : Bytes.AsSpan().SequenceCompareTo(other.Bytes);
    }
}

/// <summary>
/// The node part of LuaTable for string keys (chained scatter with Brent's variation, dead nodes ignored), with each
/// candidate's fallback. <see cref="Steps"/> counts the keys compared, which needs no clock.
/// </summary>
public sealed class CandidateTable(Fallback fallback, int threshold = 32, ulong seed = 0x0123_4567_89AB_CDEF)
{
    private readonly SipHash _sip = new(seed, ~seed);
    private Node[] _nodes = [];
    private int _lastFree;
    private int _count;
    private bool _fallen;
    private int[] _buckets = [];
    private Link[] _links = [];
    private int _root = -1;

    public long Steps { get; private set; }

    public bool HasFallen => _fallen;

    public IEnumerable<Key> Keys => _nodes.Where(n => n.Key is not null).Select(n => n.Key!);

    public double Get(Key key)
    {
        var i = Find(key);
        return i >= 0 ? _nodes[i].Value : double.NaN;
    }

    public void Set(Key key, double value)
    {
        var i = Find(key);
        if (i >= 0)
        {
            _nodes[i].Value = value;
            return;
        }

        if (_count == _nodes.Length)
        {
            Resize(Math.Max(4, _nodes.Length * 2));
        }

        Insert(key, value);
    }

    // The nodes fill from the front and are found through something other than their positions.
    private bool Dense => _fallen && fallback is Fallback.Tree or Fallback.InsertionOrder;

    private int Main(Key key) => (_fallen ? fallback == Fallback.Reseed ? CollidingKeys.Hash(key.Bytes, seed) : _sip.Hash32(key.Bytes) : key.Hash) & (_nodes.Length - 1);

    // Marvin with .NET's per-process secret. The odd last byte joins by addition, which can't make two keys of one
    // length and one prefix meet.
    public static int Keyed(ReadOnlySpan<byte> bytes)
    {
        var h = string.GetHashCode(MemoryMarshal.Cast<byte, char>(bytes));
        return (bytes.Length & 1) == 0 ? h : (h * 31) + bytes[^1] + 1;
    }

    private int Find(Key key)
    {
        if (_nodes.Length == 0)
        {
            return -1;
        }

        int i;
        if (Dense)
        {
            if (fallback == Fallback.Tree)
            {
                for (i = _root; i >= 0;)
                {
                    Steps++;
                    var c = ReferenceEquals(key, _nodes[i].Key) ? 0 : key.Compare(_nodes[i].Key!);
                    if (c == 0)
                    {
                        return i;
                    }

                    i = c < 0 ? _links[i].Left : _links[i].Right;
                }

                return -1;
            }

            i = _buckets[Keyed(key.Bytes) & (_buckets.Length - 1)] - 1;
        }
        else
        {
            i = Main(key);
        }

        while (i >= 0)
        {
            Steps++;
            ref var node = ref _nodes[i];
            if (node.Key is not null && node.Key.Same(key))
            {
                return i;
            }

            i = node.Next;
        }

        return -1;
    }

    private void Insert(Key key, double value)
    {
        _count++;
        if (Dense)
        {
            var at = _count - 1;
            _nodes[at] = new Node { Key = key, Value = value, Next = -1 };
            if (fallback == Fallback.Tree)
            {
                _links[at] = new Link { Left = -1, Right = -1, Height = 1 };
                _root = InsertBelow(_root, at);
            }
            else
            {
                ref var bucket = ref _buckets[Keyed(key.Bytes) & (_buckets.Length - 1)];
                _nodes[at].Next = bucket - 1;
                bucket = at + 1;
            }

            return;
        }

        var main = Main(key);
        if (_nodes[main].Key is { } there)
        {
            do
            {
                _lastFree--;
            }
            while (_nodes[_lastFree].Key is not null);
            var free = _lastFree;
            var other = Main(there);
            if (other != main)
            {
                while (_nodes[other].Next != main)
                {
                    other = _nodes[other].Next;
                    Steps++;
                }

                _nodes[other].Next = free;
                _nodes[free] = _nodes[main];
                _nodes[main].Next = -1;
            }
            else
            {
                if (fallback != Fallback.None && !_fallen)
                {
                    var length = 1;
                    for (var i = _nodes[main].Next; i >= 0 && length <= threshold; i = _nodes[i].Next)
                    {
                        length++;
                        Steps++;
                    }

                    if (length > threshold)
                    {
                        if (fallback == Fallback.Error)
                        {
                            throw new InvalidOperationException("too many colliding keys");
                        }

                        _count--;
                        _fallen = true;
                        Resize(_nodes.Length);
                        Insert(key, value);
                        return;
                    }
                }

                _nodes[free].Next = _nodes[main].Next;
                _nodes[main].Next = free;
                main = free;
            }
        }

        _nodes[main].Key = key;
        _nodes[main].Value = value;
    }

    private void Resize(int size)
    {
        var old = _nodes;
        _nodes = new Node[size];
        Array.Fill(_nodes, new Node { Next = -1 });
        _lastFree = size;
        _count = 0;
        if (Dense)
        {
            _root = -1;
            if (fallback == Fallback.Tree)
            {
                _links = new Link[size];
            }
            else
            {
                _buckets = new int[size];
            }
        }

        foreach (ref var node in old.AsSpan())
        {
            if (node.Key is not null)
            {
                Insert(node.Key, node.Value);
            }
        }
    }

    // An AVL tree without removal.
    private int InsertBelow(int at, int added)
    {
        if (at < 0)
        {
            return added;
        }

        Steps++;
        if (_nodes[added].Key!.Compare(_nodes[at].Key!) < 0)
        {
            _links[at].Left = InsertBelow(_links[at].Left, added);
        }
        else
        {
            _links[at].Right = InsertBelow(_links[at].Right, added);
        }

        return Balance(at);
    }

    private int Balance(int at)
    {
        ref var l = ref _links[at];
        var lean = Height(l.Left) - Height(l.Right);
        if (lean > 1)
        {
            if (Height(_links[l.Left].Left) < Height(_links[l.Left].Right))
            {
                l.Left = RotateLeft(l.Left);
            }

            return RotateRight(at);
        }

        if (lean < -1)
        {
            if (Height(_links[l.Right].Right) < Height(_links[l.Right].Left))
            {
                l.Right = RotateRight(l.Right);
            }

            return RotateLeft(at);
        }

        SetHeight(at);
        return at;
    }

    private int RotateRight(int at)
    {
        var up = _links[at].Left;
        _links[at].Left = _links[up].Right;
        _links[up].Right = at;
        SetHeight(at);
        SetHeight(up);
        return up;
    }

    private int RotateLeft(int at)
    {
        var up = _links[at].Right;
        _links[at].Right = _links[up].Left;
        _links[up].Left = at;
        SetHeight(at);
        SetHeight(up);
        return up;
    }

    private int Height(int at) => at < 0 ? 0 : _links[at].Height;

    private void SetHeight(int at) => _links[at].Height = 1 + Math.Max(Height(_links[at].Left), Height(_links[at].Right));

    private struct Node
    {
        public Key? Key;
        public double Value;
        public int Next;
    }

    private struct Link
    {
        public int Left, Right, Height;
    }
}
