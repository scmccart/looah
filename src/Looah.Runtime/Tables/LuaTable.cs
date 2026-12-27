using System.Collections;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// A Lua table: raw access, length and traversal (§2.5.5, §5.1 <c>next</c>), and a metatable slot. Every member here
/// is raw: metamethods are the interpreter's, which reaches them through the cached lookup on the metatable.
/// </summary>
/// <remarks>
/// <para>One class whose storage changes without callers noticing (design D1). An array part holds the keys 1 to n.
/// The rest is one of:</para>
/// <list type="bullet">
/// <item><b>shaped</b>: up to 16 string keys, described by a <see cref="Shape"/> the engine shares between tables,
/// with only the values here (D-038). A table starts this way when its engine has shapes;</item>
/// <item><b>nodes</b>: Lua 5.1's chained node array (D-021), for any other key. Leaving "shaped" is one-way;</item>
/// <item><b>keyed nodes</b>: the same array in insertion order, found through a hash no script can predict, once more
/// than <see cref="KeyedHash.MaxChain"/> keys would share a chain (D-082);</item>
/// <item><b>weak</b>: a <see cref="WeakStore"/>, once a metatable with <c>__mode</c> is set (D-024).</item>
/// </list>
/// <para>The array and node parts follow Lua 5.1's rules (design D3): the array part is resized at rehash to the
/// largest n with more than half of 1..n in use, a removed key stays as a dead node until then so <c>next</c> still
/// finds it, and the length is a binary search in the array part, then an unbounded search. One rule differs: once keys
/// were removed, a rehash leaves some nodes free (<see cref="Rehash"/>, D-082). Written from the
/// description of those rules and the M0 spike, not from PUC-Rio's source.</para>
/// <para>Not thread-safe: a table belongs to one engine (engine R8).</para>
/// </remarks>
public sealed class LuaTable : LuaObject, IEnumerable<KeyValuePair<LuaValue, LuaValue>>
{
    private LuaValue[] _array = [];

    // Shaped storage: non-null exactly while the table is shaped.
    private Shape? _shape;
    private LuaValue[] _slots = [];

    // Node storage: a power-of-two array, and the free-slot pointer that only moves down. In a keyed table (IsKeyed),
    // the first n nodes are taken, in insertion order, and _lastFree is -1 - n.
    private Node[] _nodes = [];
    private int _lastFree;

    /// <summary>The number of the last trace that visited this table (<see cref="MemoryTrace"/>); beside _lastFree, so it is free.</summary>
    internal int MemoryMark;

    private LuaTable? _metatable;

    // Present once this table has been asked for a metamethod, which only happens to metatables, or is weak or keyed.
    private MetaCache? _meta;

    // What this table's growth is charged to, and where a weak table finds its engine's sweeper; null for a table made
    // without an engine.
    private readonly MemoryBudget? _memory;

    /// <summary>The budget of this table's engine, or null for a table made without one.</summary>
    internal MemoryBudget? Budget => _memory;

    /// <summary>The weak storage, if any.</summary>
    internal WeakStore? Weak
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _meta?.Weak;
    }

    // Without an engine, for tests and benchmarks: a script that got such a table could grow it without bound, so a host
    // makes its tables with LuaEngine.CreateTable.
    internal LuaTable()
    {
    }

    internal LuaTable(int arrayCount, int recordCount)
        : this(null, arrayCount, recordCount)
    {
    }

    /// <summary>Creates a table of the engine <paramref name="shapes"/> belongs to.</summary>
    internal LuaTable(ShapeTree? shapes, int arrayCount = 0, int recordCount = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(arrayCount);
        ArgumentOutOfRangeException.ThrowIfNegative(recordCount);
        _memory = shapes?.Memory;

        // Nodes are charged where they are allocated.
        _memory?.Charge(MemoryBudget.TableSize + MemoryBudget.ValueArrayBytes(arrayCount)
            + (recordCount <= ShapeTree.MaxKeys ? MemoryBudget.ValueArrayBytes(recordCount) : 0));

        if (arrayCount > 0)
        {
            _array = new LuaValue[arrayCount];
        }

        if (shapes is not null && recordCount <= ShapeTree.MaxKeys)
        {
            _shape = shapes.Root;
            _slots = recordCount > 0 ? new LuaValue[recordCount] : [];
        }
        else if (recordCount > 0)
        {
            ChargeNodes(recordCount);
            AllocateNodes(recordCount);
        }
    }

    // An empty table without a shape, for ChangeMode, which charges it.
    private LuaTable(MemoryBudget? memory) => _memory = memory;

    /// <inheritdoc/>
    public override LuaType Type => LuaType.Table;

    /// <summary>
    /// The metatable, or null. Setting one whose <c>__mode</c> holds <c>k</c> or <c>v</c> makes this table weak;
    /// setting one without, or none, makes it strong again.
    /// </summary>
    /// <remarks>
    /// The mode is read when the metatable is set (design D5, D-053). PUC-Rio rereads it at each collection, so a mode
    /// written into a metatable already in use takes effect there but not here.
    /// </remarks>
    public LuaTable? Metatable
    {
        get => _metatable;
        set
        {
            bool weakKeys = false, weakValues = false;
            // Through the metatable's cache, so setmetatable(obj, Class) per object reads __mode once.
            if (value?.GetMetamethod(MetaMethod.Mode) is { IsString: true } mode)
            {
                var text = mode.AsString().AsSpan();
                weakKeys = text.Contains((byte)'k');
                weakValues = text.Contains((byte)'v');
            }

            if (weakKeys != (Weak?.WeakKeys ?? false) || weakValues != (Weak?.WeakValues ?? false))
            {
                ChangeMode(weakKeys, weakValues);
            }

            // Last: until here the budget may refuse the change, which then leaves the table as it was.
            _metatable = value;
        }
    }

    /// <summary>Whether a metatable's <c>__mode</c> has made this table weak.</summary>
    public bool IsWeak => Weak is not null;

    /// <summary>Whether string keys are stored against a shared shape (tests and benchmarks).</summary>
    internal bool IsShaped => _shape is not null;

    /// <summary>
    /// Whether the table's keys collided too often under the fixed hash, so that its nodes are in insertion order and are
    /// found through <see cref="KeyedHash"/> (D-082). It stays so until a change of <c>__mode</c>.
    /// </summary>
    internal bool IsKeyed => _lastFree < 0;

    /// <summary>The node array: another one after each rehash (tests).</summary>
    internal Array NodeStorage => _nodes;

    /// <summary>The slots of the array part.</summary>
    internal int ArraySize => _array.Length;

    // Array slots for each node a rehash leaves free once keys were removed. At most 2.5 bytes per 16-byte slot, as the
    // nodes' number is then rounded up to a power of two.
    private const int SlotsPerFreeNode = 32;

    /// <summary>At least as many as the table has integer keys: the slots allocated that can hold one.</summary>
    internal int Capacity => _array.Length + _nodes.Length + (Weak?.Capacity ?? 0);

    /// <summary>The metamethod cache's validity bits, one per <see cref="MetaMethod"/> (tests).</summary>
    internal uint CachedMetamethods => _meta?.Valid ?? 0;

    /// <summary>The shared layout, while shaped.</summary>
    internal Shape? Shape => _shape;

    /// <summary>Raw access: <c>rawget</c> and <c>rawset</c>.</summary>
    public LuaValue this[LuaValue key]
    {
        get => RawGet(key);
        set => RawSet(key, value);
    }

    /// <summary>Raw access by integer key.</summary>
    public LuaValue this[int key]
    {
        get => RawGet(key);
        set => RawSet(new LuaValue(key), value);
    }

    /// <summary>
    /// A border (§2.5.5): an n with <c>t[n]</c> not nil and <c>t[n+1]</c> nil, or 0 if <c>t[1]</c> is nil. Which border,
    /// when there are several, follows Lua 5.1's search, so it matches PUC-Rio for tables built the same way.
    /// </summary>
    public int Length
    {
        get
        {
            var j = _array.Length;
            if (j > 0 && _array[j - 1].IsNil)
            {
                // A border inside the array part, by binary search.
                var i = 0;
                while (j - i > 1)
                {
                    var m = (i + j) >>> 1;
                    if (_array[m - 1].IsNil)
                    {
                        j = m;
                    }
                    else
                    {
                        i = m;
                    }
                }

                return i;
            }

            // A shaped table has no integer keys outside its array part.
            return _nodes.Length == 0 && Weak is null ? j : UnboundSearch(j);
        }
    }

    /// <summary>The values of the keys 1 to <see cref="ArraySize"/>, until the table changes.</summary>
    internal ReadOnlySpan<LuaValue> ArrayPart => _array;

    /// <summary>
    /// The last index up to<see cref="ArraySize"/> with a value, or <paramref name="border"/> if none is after it: the
    /// border a table with nils between its values has isn't always the last (<c>{ 1, nil, 3, nil }</c>).
    /// </summary>
    internal int LastIndexAfter(int border)
    {
        for (var i = _array.Length; i > border; i--)
        {
            if (!_array[i - 1].IsNil)
            {
                return i;
            }
        }

        return border;
    }

    /// <summary>Raw get: the value stored under <paramref name="key"/>, or nil. A nil or NaN key reads as nil.</summary>
    public LuaValue RawGet(LuaValue key)
    {
        if (key.IsNumber)
        {
            var d = key.NumberUnchecked;
            var i = (int)d;
            if (i == d && (uint)(i - 1) < (uint)_array.Length)
            {
                return _array[i - 1];
            }
        }
        else if (key.IsString && _shape is { } shape)
        {
            var slot = shape.IndexOf(key.StringUnchecked);
            return slot >= 0 ? _slots[slot] : default;
        }

        return GetFromHash(key);
    }

    /// <summary>Raw get by integer key.</summary>
    public LuaValue RawGet(int key)
    {
        if ((uint)(key - 1) < (uint)_array.Length)
        {
            return _array[key - 1];
        }

        return GetFromHash(new LuaValue(key));
    }

    /// <summary>Raw get by string key.</summary>
    public LuaValue RawGet(LuaString key)
    {
        if (_shape is { } shape)
        {
            var slot = shape.IndexOf(key);
            return slot >= 0 ? _slots[slot] : default;
        }

        return GetFromHash(new LuaValue(key));
    }

    /// <summary>Raw set: stores <paramref name="value"/> under <paramref name="key"/>; nil removes the entry.</summary>
    /// <exception cref="LuaException">"table index is nil" or "table index is NaN".</exception>
    public void RawSet(LuaValue key, LuaValue value)
    {
        if (_meta is { } meta)
        {
            meta.Valid = 0;
        }

        if (key.IsNumber)
        {
            var d = key.NumberUnchecked;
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
                LuaThrow.TableIndexIsNaN();
            }
        }
        else if (key.IsString)
        {
            if (_shape is { } shape)
            {
                SetShaped(shape, key, value);
                return;
            }
        }
        else if (key.IsNil)
        {
            LuaThrow.TableIndexIsNil();
        }

        SetInHash(key, value);
    }

    /// <summary>Stores to a slot that the array part has, or returns false. Allocates and charges nothing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TrySetItem(double key, in LuaValue value)
    {
        var i = (int)key;
        var array = _array;
        if (i != key || (uint)(i - 1) >= (uint)array.Length || _meta is not null)
        {
            return false;
        }

        array[i - 1] = value;
        return true;
    }

    /// <summary>Whether <paramref name="site"/> says where this shaped table has the site's key: <see cref="FieldAt"/> then has it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool HasFieldAt(ref FieldSite site) => _shape is { } shape && shape.Id == site.Shape;

    /// <summary>The slot that <see cref="HasFieldAt"/> found. The key can be absent all the same: its value is then nil.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref LuaValue FieldAt(ref FieldSite site) => ref _slots[site.Index];

    /// <summary>The same as <see cref="HasFieldAt"/> for a table with nodes, whose value is then <see cref="NodeAt"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool HasNodeAt(LuaString key, ref FieldSite site)
    {
        // A key is in one node at most, and a node that has the key is in its chain, live or dead: what Find would find.
        var nodes = _nodes;
        return (uint)site.Index < (uint)nodes.Length && ReferenceEquals(nodes[site.Index].Key.AsObject(), key);
    }

    /// <summary>The value in the node that <see cref="HasNodeAt"/> found.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref LuaValue NodeAt(ref FieldSite site) => ref _nodes[site.Index].Value;

    /// <summary>Whether metamethods may be cached here. A write in place doesn't drop them, so it must be a <c>RawSet</c> then.</summary>
    internal bool HasMetaCache
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _meta is not null;
    }

    /// <summary><see cref="RawGet(LuaString)"/> that looks where <paramref name="site"/> says first, and brings it up to date.</summary>
    internal LuaValue RawGet(LuaString key, ref FieldSite site)
    {
        if (_shape is { } shape)
        {
            return Locate(shape, key, ref site) ? _slots[site.Index] : default;
        }

        if (Weak is { } weak)
        {
            return weak.Get(new LuaValue(key));
        }

        return LocateNode(key, ref site) ? _nodes[site.Index].Value : default;
    }

    /// <summary><see cref="RawSet(LuaValue, LuaValue)"/> for a string, as <see cref="RawGet(LuaString, ref FieldSite)"/>.</summary>
    internal void RawSet(LuaString key, in LuaValue value, ref FieldSite site)
    {
        if (_meta is { } meta)
        {
            meta.Valid = 0;
        }

        if (_shape is { } shape)
        {
            if (Locate(shape, key, ref site))
            {
                _slots[site.Index] = value;
            }
            else if (!value.IsNil)
            {
                AddShaped(shape, key, in value);
            }
        }
        else if (Weak is null && LocateNode(key, ref site))
        {
            _nodes[site.Index].Value = value;
        }
        else
        {
            RawSet(new LuaValue(key), value);
        }
    }

    private static bool Locate(Shape shape, LuaString key, ref FieldSite site)
    {
        var id = shape.Id;
        if (id == site.Shape)
        {
            return true;
        }

        if (id == site.Absent || id == site.AbsentBefore)
        {
            return false;
        }

        var slot = shape.IndexOf(key);
        if (slot < 0)
        {
            site.AbsentBefore = site.Absent;
            site.Absent = id;
            return false;
        }

        site.Index = slot;
        site.Shape = id;
        return true;
    }

    private bool LocateNode(LuaString key, ref FieldSite site)
    {
        if (HasNodeAt(key, ref site))
        {
            return true;
        }

        var node = Find(new LuaValue(key));
        if (node < 0)
        {
            return false;
        }

        site.Shape = 0;   // Index is no slot any more
        site.Index = node;
        return true;
    }

    /// <summary>
    /// Lua's <c>next</c>: from nil, gives the first entry; from a key, the entry after it. Entries may be changed or
    /// removed during a traversal; adding keys during one has undefined order, as in Lua.
    /// </summary>
    /// <returns>False, with <paramref name="key"/> and <paramref name="value"/> nil, after the last entry.</returns>
    /// <exception cref="LuaException">"invalid key to 'next'": the key isn't in the table.</exception>
    public bool Next(ref LuaValue key, out LuaValue value)
    {
        if (Weak is { } weak)
        {
            return weak.Next(ref key, out value);
        }

        var position = PositionAfter(key);
        if (TryGetAt(ref position, out key, out value))
        {
            return true;
        }

        key = default;
        return false;
    }

    /// <summary>
    /// Makes room for at least <paramref name="arrayCount"/> items at 1, 2, … and <paramref name="recordCount"/> other
    /// keys, as a constructor's sizes do. Existing entries are kept.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A count is negative.</exception>
    public void Presize(int arrayCount, int recordCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(arrayCount);
        ArgumentOutOfRangeException.ThrowIfNegative(recordCount);
        if (Weak is not null)
        {
            return;
        }

        if (_shape is not null)
        {
            if (arrayCount > _array.Length)
            {
                GrowArray(arrayCount);
            }

            if (recordCount > _slots.Length && recordCount <= ShapeTree.MaxKeys)
            {
                _memory?.Charge(MemoryBudget.ValueArrayBytes(recordCount));
                Array.Resize(ref _slots, recordCount);
            }

            return;
        }

        if (arrayCount > _array.Length || recordCount > _nodes.Length)
        {
            Resize(Math.Max(arrayCount, _array.Length), Math.Max(recordCount, CountNodes()));
        }
    }

    /// <summary>
    /// Removes every entry and keeps the storage, as LuaJIT's <c>table.clear</c> does: the array part, the shaped slots,
    /// the nodes and a weak table's store keep their sizes, so refilling the table to the same size allocates nothing on
    /// the heap. A weak table's entries still need new GC handles for the objects they hold. The metatable stays. A shaped table goes back to the empty shape (D-038), and the cached metamethods are dropped
    /// as by any raw write (D-023).
    /// </summary>
    /// <remarks>
    /// A table that had left its shape for nodes keeps its nodes: leaving a shape is one-way. Clearing during a traversal
    /// removes the keys themselves, not only their values, so continuing it from a key outside the array part raises
    /// "invalid key to 'next'".
    /// </remarks>
    public void Clear()
    {
        if (_meta is { } meta)
        {
            meta.Valid = 0;
            if (meta.Values is { } values)
            {
                Array.Clear(values);
            }
        }

        Array.Clear(_array);
        if (_shape is { } shape)
        {
            Array.Clear(_slots);
            _shape = shape.Tree.Root;
        }
        else if (Weak is { } weak)
        {
            weak.Clear();
        }
        else if (_nodes.Length > 0)
        {
            ResetNodes();
        }
    }

    /// <summary>Enumerates the entries in traversal order, without allocating.</summary>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<KeyValuePair<LuaValue, LuaValue>> IEnumerable<KeyValuePair<LuaValue, LuaValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    public override string ToString() => "table: " + LuaObjectText.Address(this);

    /// <summary>
    /// The metamethod <paramref name="method"/> of this table used as a metatable, or nil. Lookups are cached until
    /// the next raw write to this table (design D4).
    /// </summary>
    internal LuaValue GetMetamethod(MetaMethod method)
    {
        var meta = _meta ?? MakeMetaCache();
        var bit = 1u << (int)method;
        if ((meta.Valid & bit) != 0)
        {
            return meta.Values![(int)method];
        }

        var value = RawGet(MetaCache.Names[(int)method]);
        (meta.Values ?? MakeMetaValues(meta))[(int)method] = value;
        meta.Valid |= bit;
        return value;
    }

    private MetaCache MakeMetaCache()
    {
        _memory?.Charge(MemoryBudget.MetaCacheSize);
        return _meta = new MetaCache();
    }

    private LuaValue[] MakeMetaValues(MetaCache meta)
    {
        _memory?.Charge(MemoryBudget.ValueArrayBytes(MetaCache.Count));
        return meta.Values = new LuaValue[MetaCache.Count];
    }

    private void GrowArray(int size)
    {
        _memory?.Charge(MemoryBudget.ValueArrayBytes(size));
        Array.Resize(ref _array, size);
    }

    private static unsafe long NodeBytes(int length) => length == 0 ? 0 : MemoryBudget.ArrayHeader + ((long)length * Unsafe.SizeOf<Node>());

    // A keyed table's buckets.
    private static long BucketBytes(int length) => length == 0 ? 0 : MemoryBudget.ArrayHeader + (((4L * length) + 7) & ~7L);

    /// <summary>This table's size, after marking what it refers to.</summary>
    internal long MeasureMemory(MemoryTrace trace)
    {
        var size = MemoryBudget.TableSize + MemoryBudget.ValueArrayBytes(_array.Length) + MemoryBudget.ValueArrayBytes(_slots.Length) + NodeBytes(_nodes.Length);
        trace.MarkAll(_array);
        trace.MarkAll(_slots);
        trace.Mark(_shape);
        trace.AddScan(2 * _nodes.Length);
        foreach (ref var node in _nodes.AsSpan())
        {
            // A dead node keeps its key until the next rehash.
            trace.Mark(node.Key);
            trace.Mark(node.Value);
        }

        trace.Mark(_metatable);
        if (_meta is { } meta)
        {
            size += MemoryBudget.MetaCacheSize + BucketBytes(meta.Buckets?.Length ?? 0);
            if (meta.Values is { } values)
            {
                size += MemoryBudget.ValueArrayBytes(values.Length);
                trace.MarkAll(values);
            }

            if (meta.Weak is { } weak)
            {
                size += weak.MeasureMemory(trace);
            }
        }

        return size;
    }

    /// <summary>The table hash: deterministic for numbers, strings and booleans (D3), identity for other objects.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Hash(LuaValue key)
    {
        if (key.IsString)
        {
            return key.StringUnchecked.GetHashCode();   // already well mixed
        }

        if (key.IsNumber)
        {
            return NumberHash(key.NumberUnchecked);
        }

        // Other values hash by LuaValue's hash (identity for objects); a multiply spreads it over the low bits.
        return (int)((ulong)(uint)key.GetHashCode() * LuaString.Multiplier >> 32);
    }

    // A number's bits, both halves folded, then spread by a multiply. Adding 0.0 turns -0 into 0, so they hash alike;
    // NaN is never a key. Equal to the general formula on double.GetHashCode, so the order is the same.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int NumberHash(double d)
    {
        var bits = BitConverter.DoubleToUInt64Bits(d + 0.0);
        return (int)((ulong)(uint)(bits ^ (bits >> 32)) * LuaString.Multiplier >> 32);
    }

    // Traversal position: 0 .. array length - 1 for the array part, then the hash part's slots or nodes.
    internal bool TryGetAt(ref int position, out LuaValue key, out LuaValue value)
    {
        var array = _array;
        for (; position < array.Length; position++)
        {
            if (!array[position].IsNil)
            {
                key = new LuaValue(position + 1);
                value = array[position];
                position++;
                return true;
            }
        }

        var i = position - array.Length;
        if (_shape is { } shape)
        {
            var slots = _slots;
            for (; i < shape.Count; i++)
            {
                if (!slots[i].IsNil)
                {
                    key = new LuaValue(shape.Keys[i]);
                    value = slots[i];
                    position = array.Length + i + 1;
                    return true;
                }
            }
        }
        else
        {
            var nodes = _nodes;
            for (; i < nodes.Length; i++)
            {
                if (!nodes[i].Value.IsNil)
                {
                    key = nodes[i].Key;
                    value = nodes[i].Value;
                    position = array.Length + i + 1;
                    return true;
                }
            }
        }

        position = array.Length + i;
        key = default;
        value = default;
        return false;
    }

    private static bool AsArrayIndex(LuaValue key, out int index)
    {
        if (key.IsNumber)
        {
            var d = key.NumberUnchecked;
            index = (int)d;
            return index == d && index >= 1;
        }

        index = 0;
        return false;
    }

    // ceil(log2(k)) for k >= 1: the bucket of Lua's array-size count.
    private static int CeilLog2(int k) => k <= 1 ? 0 : 32 - BitOperations.LeadingZeroCount((uint)(k - 1));

    // Lua 5.1's array-size rule: the largest power of two n such that more than half of 1..n would be in use.
    // nums[i] counts integer keys in (2^(i-1), 2^i]; inArray is set to how many keys the array part then takes.
    private static int ComputeArraySize(ReadOnlySpan<int> nums, int totalIntegerKeys, out int inArray)
    {
        int a = 0, taken = 0, size = 0;
        for (int i = 0, twoToI = 1; i < nums.Length && twoToI / 2 < totalIntegerKeys; i++, twoToI *= 2)
        {
            if (nums[i] <= 0)
            {
                continue;
            }

            a += nums[i];
            if (a > twoToI / 2)
            {
                size = twoToI;
                taken = a;
            }
        }

        inArray = taken;
        return size;
    }

    private LuaValue GetFromHash(LuaValue key)
    {
        if (_nodes.Length > 0)
        {
            var index = Find(key);
            return index >= 0 ? _nodes[index].Value : default;
        }

        return Weak is { } weak ? weak.Get(key) : default;
    }

    private void SetInHash(LuaValue key, LuaValue value)
    {
        if (_shape is not null)
        {
            if (value.IsNil)
            {
                return;   // absent already: a shaped table holds only string keys outside its array part
            }

            if (AsArrayIndex(key, out var index) && TryGrowArray(index))
            {
                _array[index - 1] = value;
                return;
            }

            LeaveShape();
        }
        else if (Weak is { } weak)
        {
            weak.Set(key, value);
            return;
        }

        var found = Find(key);
        if (found >= 0)
        {
            _nodes[found].Value = value;
        }
        else if (!value.IsNil)
        {
            Insert(key, value);
        }
    }

    private void SetShaped(Shape shape, LuaValue key, LuaValue value)
    {
        var name = key.StringUnchecked;
        var slot = shape.IndexOf(name);
        if (slot >= 0)
        {
            _slots[slot] = value;
            return;
        }

        if (!value.IsNil)
        {
            AddShaped(shape, name, in value);
        }
    }

    // A key the shape doesn't have. Apart, so that RawSet, which SetShaped is inlined into, has only what every write to an
    // existing field needs. The value comes by reference, as every field of every constructor passes here.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AddShaped(Shape shape, LuaString key, in LuaValue value)
    {
        var next = shape.Tree.Extend(shape, key);
        if (next is null)
        {
            LeaveShape();
            SetInHash(new LuaValue(key), value);
            return;
        }

        var count = shape.Count;
        if (_slots.Length == count)
        {
            var size = Math.Min(ShapeTree.MaxKeys, Math.Max(2, count * 2));
            _memory?.Charge(MemoryBudget.ValueArrayBytes(size));
            Array.Resize(ref _slots, size);
        }

        _slots[count] = value;
        _shape = next;
    }

    // A shaped table's integer key outside the array part: grow the array if Lua's rule would put the key there.
    private bool TryGrowArray(int key)
    {
        Span<int> nums = stackalloc int[32];
        nums[CeilLog2(key)]++;
        var total = 1 + CountArrayPart(nums);
        var size = ComputeArraySize(nums, total, out _);
        if (size < key)
        {
            return false;
        }

        GrowArray(Math.Max(size, _array.Length));
        return true;
    }

    // Moves the string keys from the shape into nodes, for good.
    private void LeaveShape()
    {
        var shape = _shape!;
        var slots = _slots;
        ChargeNodes(shape.Count + 1);   // before anything changes, as it may be refused
        _shape = null;
        _slots = [];
        AllocateNodes(shape.Count + 1);
        for (var i = 0; i < shape.Count; i++)
        {
            if (!slots[i].IsNil)
            {
                Insert(new LuaValue(shape.Keys[i]), slots[i]);
            }
        }
    }

    // Moves the entries into storage for the new mode: a weak store, or the array part and nodes when neither keys nor
    // values are weak. A table that was weak doesn't get its shape back. Rare (setmetatable with a different mode), so
    // the copy may allocate.
    //
    // The new storage grows in a table of its own, charged as any table's is, and is taken over once it is whole. So the
    // budget may refuse it at any point, and this table is then as it was.
    private void ChangeMode(bool weakKeys, bool weakValues)
    {
        var toWeak = weakKeys || weakValues;
        _memory?.Charge(MemoryBudget.TableSize
            + (toWeak ? MemoryBudget.MetaCacheSize + MemoryBudget.WeakStoreSize + WeakSweeper.StoreSize : 0));
        var fresh = new LuaTable(_memory);
        if (toWeak)
        {
            // A table made without an engine sweeps itself as it is written.
            fresh._meta = new MetaCache { Weak = new WeakStore(weakKeys, weakValues, _memory?.WeakSweeper ?? new WeakSweeper()) };
        }

        try
        {
            if (_memory is not null)
            {
                _memory.Building = fresh;
            }

            foreach (var (key, value) in this)
            {
                fresh.RawSet(key, value);
            }
        }
        catch
        {
            fresh.Weak?.Release();
            throw;
        }
        finally
        {
            if (_memory is not null)
            {
                _memory.Building = null;
            }
        }

        var old = Weak;
        _array = fresh._array;
        _shape = null;
        _slots = [];
        _nodes = fresh._nodes;
        _lastFree = fresh._lastFree;
        if (_meta is { } meta)
        {
            meta.Weak = fresh.Weak;
            meta.Buckets = fresh._meta?.Buckets;
            meta.Valid = 0;   // as after any raw write
        }
        else
        {
            _meta = fresh._meta;
        }

        old?.Release();
    }

    // Charged by the caller (ChargeNodes), before it changes the table.
    private void AllocateNodes(int count)
    {
        var size = NodeCapacity(count);
        _nodes = size == 0 ? [] : new Node[size];
        ResetNodes();
    }

    private static int NodeCapacity(int count) => count <= 0 ? 0 : (int)BitOperations.RoundUpToPowerOf2((uint)count);

    private void ChargeNodes(int count) => _memory?.Charge(NodeBytes(NodeCapacity(count)));

    // Every node empty and in no chain. A keyed table stays keyed: which keys it had says what to expect.
    private void ResetNodes()
    {
        Array.Fill(_nodes, new Node { Next = -1 });
        if (IsKeyed)
        {
            _lastFree = -1;
            ref var buckets = ref _meta!.Buckets;
            if (buckets!.Length == _nodes.Length)
            {
                Array.Clear(buckets);
            }
            else
            {
                buckets = _nodes.Length == 0 ? [] : new int[_nodes.Length];
            }
        }
        else
        {
            _lastFree = _nodes.Length;
        }
    }

    // Moves the entries to the front in their present order and indexes them by the keyed hash. That order depends on what
    // the script did, never on the secret, so it is the same in every process (D-055).
    private void BecomeKeyed()
    {
        // Never refused: a resize may be half done. What bounds it is the node array, charged when it was made and ten
        // times as large.
        _memory?.ChargeAlways(BucketBytes(_nodes.Length) + (_meta is null ? MemoryBudget.MetaCacheSize : 0));
        (_meta ??= new MetaCache()).Buckets = new int[_nodes.Length];
        _lastFree = -1;
        for (var i = 0; i < _nodes.Length; i++)
        {
            var node = _nodes[i];
            _nodes[i] = new Node { Next = -1 };
            if (!node.Value.IsNil)
            {
                InsertKeyed(node.Key, node.Value);   // at i or before it
            }
        }
    }

    // A removed key keeps its node until the next rehash, as in a chain.
    private void InsertKeyed(LuaValue key, LuaValue value)
    {
        var at = -1 - _lastFree;
        if (at == _nodes.Length)
        {
            Rehash(key);
            Reinsert(key, value);
            return;
        }

        var hash = KeyedHash.Of(key);
        ref var bucket = ref _meta!.Buckets![hash & (_nodes.Length - 1)];
        _nodes[at] = new Node { Key = key, Value = value, Next = bucket - 1, KeyedHash = hash };
        bucket = at + 1;
        _lastFree--;
    }

    private int FindKeyed(LuaValue key)
    {
        if (key.IsNil)
        {
            return -1;
        }

        // The hashes are compared first, so that long strings that differ only at their ends aren't read.
        var nodes = _nodes;
        var hash = KeyedHash.Of(key);
        var i = _meta!.Buckets![hash & (nodes.Length - 1)] - 1;
        while (i >= 0 && !(nodes[i].KeyedHash == hash && LuaValue.RawEquals(nodes[i].Key, key)))
        {
            i = nodes[i].Next;
        }

        return i;
    }

    // The nodes from a main position on. Every chain is bounded when it grows, so this walk is too.
    private int ChainLength(int main)
    {
        var length = 0;
        for (var i = main; i >= 0; i = _nodes[i].Next)
        {
            length++;
        }

        return length;
    }

    // The node before this one in its chain, whose first node is its key's main position.
    private int Predecessor(int node, int first)
    {
        while (_nodes[first].Next != node)
        {
            first = _nodes[first].Next;
        }

        return first;
    }

    /// <summary>The most nodes a lookup can visit now, in ordinary or keyed nodes (tests).</summary>
    internal int LongestWalk()
    {
        var longest = 0;
        for (var i = 0; i < _nodes.Length; i++)
        {
            longest = Math.Max(longest, ChainLength(IsKeyed ? _meta!.Buckets![i] - 1 : i));
        }

        return longest;
    }

    private int CountNodes()
    {
        var count = 0;
        foreach (ref var node in _nodes.AsSpan())
        {
            if (!node.Value.IsNil)
            {
                count++;
            }
        }

        return count;
    }

    // The node holding the key, live or dead, or -1.
    private int Find(LuaValue key)
    {
        var nodes = _nodes;
        if (nodes.Length == 0)
        {
            return -1;
        }

        if (_lastFree < 0)
        {
            return FindKeyed(key);
        }

        var mask = nodes.Length - 1;
        int i;
        if (key.IsNumber)
        {
            // A nil node key is never a number, so dead and empty nodes need no separate check.
            var d = key.NumberUnchecked;
            i = NumberHash(d) & mask;
            do
            {
                ref var node = ref nodes[i];
                if (node.Key.IsNumber && node.Key.NumberUnchecked == d)
                {
                    return i;
                }

                i = node.Next;
            }
            while (i >= 0);

            return -1;
        }

        if (key.IsString)
        {
            var s = key.StringUnchecked;
            i = s.GetHashCode() & mask;
            do
            {
                ref var node = ref nodes[i];
                if (node.Key.IsString && (ReferenceEquals(node.Key.StringUnchecked, s) || node.Key.StringUnchecked.Equals(s)))
                {
                    return i;
                }

                i = node.Next;
            }
            while (i >= 0);

            return -1;
        }

        if (key.IsNil)
        {
            return -1;   // empty nodes have nil keys, which a nil key would otherwise match
        }

        i = Hash(key) & mask;
        do
        {
            ref var node = ref nodes[i];
            if (LuaValue.RawEquals(node.Key, key))
            {
                return i;
            }

            i = node.Next;
        }
        while (i >= 0);

        return -1;
    }

    // Chained scatter with Brent's variation: a colliding key that isn't in its main position moves to the free slot.
    private void Insert(LuaValue key, LuaValue value)
    {
        var nodes = _nodes;
        if (nodes.Length == 0)
        {
            // Rehash makes room for this key, so the second attempt goes no deeper.
            Rehash(key);
            Reinsert(key, value);
            return;
        }

        if (_lastFree < 0)
        {
            InsertKeyed(key, value);
            return;
        }

        var mask = nodes.Length - 1;
        var main = Hash(key) & mask;
        // A dead node (key kept, value nil) in the main position is reused, as Lua 5.1 does. If it belongs to another
        // position's chain, it leaves that chain first: staying would join the two chains, and a script could string
        // together any number of chains that are each short enough (D-082).
        if (nodes[main].Value.IsNil)
        {
            if (!nodes[main].Key.IsNil)
            {
                var first = Hash(nodes[main].Key) & mask;
                if (first != main)
                {
                    nodes[Predecessor(main, first)].Next = nodes[main].Next;
                    nodes[main].Next = -1;
                }
            }
        }
        else
        {
            var free = FreePosition();
            if (free < 0)
            {
                Rehash(key);
                Reinsert(key, value);
                return;
            }

            var other = Hash(nodes[main].Key) & mask;
            if (other != main)
            {
                // The colliding node is out of its main position: move it to the free slot.
                nodes[Predecessor(main, other)].Next = free;
                nodes[free] = nodes[main];
                nodes[main].Next = -1;
            }
            else
            {
                // The colliding node is in its main position: the new key takes the free slot, if the chain may grow.
                if (ChainLength(main) >= KeyedHash.MaxChain)
                {
                    BecomeKeyed();
                    InsertKeyed(key, value);
                    return;
                }

                nodes[free].Next = nodes[main].Next;
                nodes[main].Next = free;
                main = free;
            }
        }

        nodes[main].Key = key;
        nodes[main].Value = value;
    }

    private bool TrySetInArray(LuaValue key, LuaValue value)
    {
        if (AsArrayIndex(key, out var index) && index <= _array.Length)
        {
            _array[index - 1] = value;
            return true;
        }

        return false;
    }

    private int FreePosition()
    {
        while (_lastFree > 0)
        {
            _lastFree--;
            if (_nodes[_lastFree].Key.IsNil)
            {
                return _lastFree;
            }
        }

        return -1;
    }

    // Counts the keys, plus the one being inserted, and resizes both parts by Lua 5.1's rule.
    // Adds the array part's items to Lua's histogram of integer keys by power-of-two range; returns how many there are.
    private int CountArrayPart(Span<int> nums)
    {
        var count = 0;
        for (var i = 0; i < _array.Length; i++)
        {
            if (!_array[i].IsNil)
            {
                nums[CeilLog2(i + 1)]++;
                count++;
            }
        }

        return count;
    }

    private void Rehash(LuaValue extra)
    {
        Span<int> nums = stackalloc int[32];   // zeroed: this assembly doesn't skip locals init
        var totalIntegerKeys = CountArrayPart(nums);
        var total = totalIntegerKeys;
        var removed = false;
        foreach (ref var node in _nodes.AsSpan())
        {
            if (node.Value.IsNil)
            {
                removed |= !node.Key.IsNil;
                continue;
            }

            total++;
            if (AsArrayIndex(node.Key, out var k))
            {
                nums[CeilLog2(k)]++;
                totalIntegerKeys++;
            }
        }

        total++;
        if (AsArrayIndex(extra, out var e))
        {
            nums[CeilLog2(e)]++;
            totalIntegerKeys++;
        }

        var arraySize = ComputeArraySize(nums, totalIntegerKeys, out var inArray);
        var nodeCount = total - inArray;

        // Where keys were removed, not Lua 5.1's rule, which may leave one node free, or none: a script that adds and removes
        // a key in turn could then make nearly every write a rehash. Each insert takes at most one free node, so leaving a
        // quarter of the nodes free, and one for every 32 array slots, which a rehash visits too, bounds the work per insert
        // (D-082). An array that shrinks had items removed, though no node shows it. A table that only grows gets here with
        // neither, and keeps Lua's sizes; one whose keys all fit in its array gets no nodes.
        if (nodeCount > 0 && (removed || arraySize < _array.Length))
        {
            var capacity = NodeCapacity(nodeCount + (arraySize / SlotsPerFreeNode));
            nodeCount = nodeCount * 4L > capacity * 3L ? capacity + 1 : capacity;   // + 1: the next power of two
        }

        Resize(arraySize, nodeCount);
    }

    private void Resize(int arraySize, int nodeCount)
    {
        var oldArray = _array;
        var oldNodes = _nodes;
        var arrayBytes = arraySize == oldArray.Length ? 0 : MemoryBudget.ValueArrayBytes(arraySize);
        var capacity = NodeCapacity(nodeCount);
        var bucketBytes = IsKeyed && capacity != oldNodes.Length ? BucketBytes(capacity) : 0;   // else ResetNodes keeps them
        _memory?.Charge(arrayBytes + NodeBytes(capacity) + bucketBytes);
        if (arraySize != oldArray.Length)
        {
            var array = new LuaValue[arraySize];
            Array.Copy(oldArray, array, Math.Min(arraySize, oldArray.Length));
            _array = array;
        }

        AllocateNodes(nodeCount);

        // Array items past the new size move to the node part, then the old nodes are reinserted.
        for (var i = arraySize; i < oldArray.Length; i++)
        {
            if (!oldArray[i].IsNil)
            {
                Reinsert(new LuaValue(i + 1), oldArray[i]);
            }
        }

        foreach (ref var node in oldNodes.AsSpan())
        {
            if (!node.Value.IsNil)
            {
                Reinsert(node.Key, node.Value);
            }
        }
    }

    private void Reinsert(LuaValue key, LuaValue value)
    {
        if (!TrySetInArray(key, value))
        {
            Insert(key, value);
        }
    }

    // The traversal position after a key: 0 for nil, else one past the key's own position.
    private int PositionAfter(LuaValue key)
    {
        if (key.IsNil)
        {
            return 0;
        }

        if (AsArrayIndex(key, out var index) && index <= _array.Length)
        {
            return index;
        }

        if (_shape is { } shape)
        {
            var slot = key.IsString ? shape.IndexOf(key.StringUnchecked) : -1;
            if (slot >= 0)
            {
                return _array.Length + slot + 1;
            }
        }
        else
        {
            var node = Find(key);
            if (node >= 0)
            {
                return _array.Length + node + 1;
            }
        }

        LuaThrow.InvalidKeyToNext();
        return 0;
    }

    // Lua 5.1's unbound_search: doubles j past the array part until t[j] is nil, then searches between.
    private int UnboundSearch(int j)
    {
        var i = j;
        j++;
        while (!RawGet(j).IsNil)
        {
            i = j;
            if (j > int.MaxValue / 2)
            {
                // A pathological table: a linear search, as Lua does.
                var n = 1;
                while (!RawGet(n).IsNil)
                {
                    n++;
                }

                return n - 1;
            }

            j *= 2;
        }

        while (j - i > 1)
        {
            var m = (int)(((long)i + j) / 2);
            if (RawGet(m).IsNil)
            {
                j = m;
            }
            else
            {
                i = m;
            }
        }

        return i;
    }

    private struct Node
    {
        public LuaValue Key;
        public LuaValue Value;

        // The next node in the collision chain, or in a keyed table's bucket, or -1.
        public int Next;

        // In a keyed table, the key's KeyedHash. It takes what would be padding.
        public int KeyedHash;
    }

    /// <summary>Enumerates a table's entries in traversal order. Changing values during enumeration is allowed.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<LuaValue, LuaValue>>
    {
        private readonly LuaTable _table;

        // The traversal position (TryGetAt), or -1 once a weak table's traversal has ended. A weak table continues
        // from Current's key instead, since its store is traversed by key.
        private int _position;

        internal Enumerator(LuaTable table) => _table = table;

        /// <inheritdoc/>
        public KeyValuePair<LuaValue, LuaValue> Current { get; private set; }

        readonly object IEnumerator.Current => Current;

        /// <inheritdoc/>
        public bool MoveNext()
        {
            if (_position < 0)
            {
                return false;
            }

            LuaValue key, value;
            bool found;
            if (_table.Weak is { } weak)
            {
                key = Current.Key;
                found = weak.Next(ref key, out value);
                if (!found)
                {
                    _position = -1;
                }
            }
            else
            {
                found = _table.TryGetAt(ref _position, out key, out value);
            }

            Current = new(key, value);
            return found;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _position = 0;
            Current = default;
        }

        /// <inheritdoc/>
        public readonly void Dispose()
        {
        }
    }
}
