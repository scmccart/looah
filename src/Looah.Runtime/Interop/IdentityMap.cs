using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// The userdata each .NET object has under one binding, for as long as Lua keeps it (D-031, D-085): from the object to a
/// weak handle on its userdata, which holds the object.
/// </summary>
/// <remarks>
/// <para>Not a <c>ConditionalWeakTable</c>, over a chain of whose entries .NET's collector takes quadratic time (D-081).
/// So the object doesn't keep its userdata: once Lua has let go of it and .NET has collected it, the object gets
/// another.</para>
/// <para>Chained by the object's identity hash, a random number .NET gives it that no script can see or choose, so the
/// chains are short whatever a script does. A dead entry stays until the map is next full or measured.</para>
/// <para>It has a finalizer, for the handles, and so must not lead to its engine: what a finalizable object refers to
/// outlives a collection. It holds only numbers and weak handles.</para>
/// </remarks>
internal sealed class IdentityMap
{
    private const int MinCapacity = 8;
    private const int SlotSize = 16 + 4;   // an entry with its bucket

    private Entry[] _entries = new Entry[MinCapacity];
    private int[] _buckets = new int[MinCapacity];   // one more than the first entry's index, or 0
    private int _used;

    ~IdentityMap()
    {
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            e.Userdata.Dispose();
        }
    }

    /// <summary>The entries there is room for (tests).</summary>
    internal int Capacity => _entries.Length;

    /// <summary>The userdata of <paramref name="value"/>, or null.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuaUserdata? Find(object value)
    {
        var hash = RuntimeHelpers.GetHashCode(value);
        var entries = _entries;
        LuaUserdata? found = null;
        for (var i = _buckets[hash & (_buckets.Length - 1)] - 1; (uint)i < (uint)entries.Length; i = entries[i].Next)
        {
            ref var e = ref entries[i];
            if (e.Hash == hash && e.Userdata.TryGetTarget(out var userdata) && ReferenceEquals(userdata.Value, value))
            {
                found = userdata;
                break;
            }
        }

        GC.KeepAlive(this);   // the finalizer frees the handles read above
        return found;
    }

    /// <summary>Makes room for one more object, charging what that takes. Call it before <see cref="Add"/>: it may throw.</summary>
    public void Reserve(MemoryBudget memory)
    {
        memory.Charge(WeakStore.HandleSize);
        if (_used < _entries.Length)
        {
            return;
        }

        // As WeakStore.Rehash: the budget may measure the engine, which drops this map's dead entries, or have .NET
        // collect, which leaves fewer live ones than were counted.
        var size = SizeForLive(out _);
        if (!memory.TryCharge(Bytes(size), least: Bytes(MinCapacity)))
        {
            size = SizeForLive(out _);
            memory.Charge(Bytes(size));
        }

        if (_used == _entries.Length)
        {
            Rehash(size);
        }
    }

    /// <summary>Adds <paramref name="userdata"/>, whose object has none, after <see cref="Reserve"/>.</summary>
    public void Add(LuaUserdata userdata)
    {
        ref var e = ref _entries[_used];
        e.Hash = RuntimeHelpers.GetHashCode(userdata.Value);
        e.Userdata = new WeakGCHandle<LuaUserdata>(userdata);
        Link(_entries, _buckets, _used++);
        GC.KeepAlive(this);
    }

    /// <summary>Reports the map's size, once it has dropped what .NET has collected.</summary>
    public void MeasureMemory(MemoryTrace trace)
    {
        trace.AddScan(_used);
        var size = Math.Min(SizeForLive(out var live), _entries.Length);   // growing is Reserve's, which charges for it
        if (live < _used)
        {
            Rehash(size);
        }

        trace.AddBytes(Bytes(MinCapacity));
        trace.AddWeaklyHeld(default, ((long)(_entries.Length - MinCapacity) * SlotSize) + ((long)_used * WeakStore.HandleSize));
    }

    private static long Bytes(int size) => (2 * MemoryBudget.ArrayHeader) + ((long)size * SlotSize);

    // Twice the live entries, or a little more: the next rehash is then as many additions away as this one has entries to
    // move.
    private int SizeForLive(out int live)
    {
        live = 0;
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            live += e.Userdata.TryGetTarget(out _) ? 1 : 0;
        }

        GC.KeepAlive(this);
        return (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(live * 2, MinCapacity));
    }

    // Drops the dead entries. There is room for the others in size, which was made for at least as many.
    private void Rehash(int size)
    {
        var entries = new Entry[size];
        var buckets = new int[size];
        var used = 0;
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            if (!e.Userdata.TryGetTarget(out _))
            {
                e.Userdata.Dispose();
                continue;
            }

            entries[used] = e;
            Link(entries, buckets, used++);
        }

        _entries = entries;
        _buckets = buckets;
        _used = used;
        GC.KeepAlive(this);
    }

    private static void Link(Entry[] entries, int[] buckets, int i)
    {
        ref var bucket = ref buckets[entries[i].Hash & (buckets.Length - 1)];
        entries[i].Next = bucket - 1;
        bucket = i + 1;
    }

    private struct Entry
    {
        public WeakGCHandle<LuaUserdata> Userdata;
        public int Hash;
        public int Next;   // the next entry of the bucket, or -1
    }
}
