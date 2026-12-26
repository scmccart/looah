using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// The <see cref="LuaHandler"/> of each function that .NET has a delegate for, by type, for as long as .NET has one (D-093).
/// </summary>
/// <remarks>
/// As <see cref="IdentityMap"/>: weak handles, chained by the functions' identity hashes, which no script can choose. A dead
/// entry stays until the map is next full or measured. It has a finalizer, for the handles, and so must not lead to its
/// engine. A handler leads there, but is held weakly.
/// </remarks>
internal sealed class HandlerMap
{
    private const int MinCapacity = 8;
    private const int SlotSize = 16 + 4;   // an entry with its bucket

    private Entry[] _entries = [];
    private int[] _buckets = [];   // one more than the first entry's index, or 0
    private int _used;

    ~HandlerMap() => Free();

    /// <summary>The entries there is room for (tests).</summary>
    internal int Capacity => _entries.Length;

    /// <summary>The handler of a type for <paramref name="function"/>, or null.</summary>
    public THandler? Find<THandler>(LuaFunction function)
        where THandler : LuaHandler
    {
        var hash = RuntimeHelpers.GetHashCode(function);
        var entries = _entries;
        THandler? found = null;
        if (entries.Length > 0)
        {
            for (var i = _buckets[hash & (_buckets.Length - 1)] - 1; i >= 0; i = entries[i].Next)
            {
                ref var e = ref entries[i];
                if (e.Hash == hash && e.Handler.TryGetTarget(out var handler) && handler is THandler typed && ReferenceEquals(typed.Function, function))
                {
                    found = typed;
                    break;
                }
            }
        }

        GC.KeepAlive(this);   // the finalizer frees the handles read above
        return found;
    }

    /// <summary>Adds the handler of a function that has none of its type, charging what that takes.</summary>
    public void Add(MemoryBudget memory, LuaHandler handler)
    {
        memory.Charge(LuaHandler.Size + WeakStore.HandleSize);
        if (_used == _entries.Length)
        {
            Sweep();
            if (_used * 2 >= _entries.Length)
            {
                // The charge may measure the engine, which sweeps too, or shrinks this.
                var size = Math.Max(MinCapacity, _entries.Length * 2);
                memory.Charge(Bytes(size) - Bytes(_entries.Length));
                Resize(size);
            }
        }

        ref var e = ref _entries[_used];
        e.Hash = RuntimeHelpers.GetHashCode(handler.Function!);
        e.Handler = new WeakGCHandle<LuaHandler>(handler);
        Link(_used++);
        GC.KeepAlive(this);
    }

    /// <summary>Reports the functions that .NET may still have, as weakly held, and the map's size.</summary>
    public void MeasureMemory(MemoryTrace trace)
    {
        trace.AddScan(_used);
        Sweep();
        var size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(_used * 2, MinCapacity));
        if (size <= _entries.Length / 4)
        {
            Resize(size);
        }

        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            if (e.Handler.TryGetTarget(out var handler) && handler.Function is { } function)
            {
                trace.AddWeaklyHeld(new LuaValue(function), LuaHandler.Size + WeakStore.HandleSize);
            }
        }

        trace.AddWeaklyHeld(default, Bytes(_entries.Length));
        GC.KeepAlive(this);
    }

    /// <summary>Takes the engine and the function from every handler, and forgets them.</summary>
    public void DetachAll()
    {
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            if (e.Handler.TryGetTarget(out var handler))
            {
                handler.Detach();
            }
        }

        Free();
        (_entries, _buckets) = ([], []);
        GC.SuppressFinalize(this);
    }

    private static long Bytes(int size) => size == 0 ? 0 : (2 * MemoryBudget.ArrayHeader) + ((long)size * SlotSize);

    // Drops the dead entries.
    private void Sweep()
    {
        var live = 0;
        for (var i = 0; i < _used; i++)
        {
            if (_entries[i].Handler.TryGetTarget(out _))
            {
                _entries[live++] = _entries[i];
            }
            else
            {
                _entries[i].Handler.Dispose();
            }
        }

        if (live < _used)
        {
            Array.Clear(_entries, live, _used - live);
            _used = live;
            Relink();
        }

        GC.KeepAlive(this);
    }

    // To a size with room for all entries in use.
    private void Resize(int size)
    {
        Array.Resize(ref _entries, size);
        _buckets = new int[size];
        Relink();
    }

    private void Relink()
    {
        Array.Clear(_buckets);
        for (var i = 0; i < _used; i++)
        {
            Link(i);
        }
    }

    private void Link(int i)
    {
        ref var bucket = ref _buckets[_entries[i].Hash & (_buckets.Length - 1)];
        _entries[i].Next = bucket - 1;
        bucket = i + 1;
    }

    private void Free()
    {
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            e.Handler.Dispose();
        }

        _used = 0;
    }

    private struct Entry
    {
        public WeakGCHandle<LuaHandler> Handler;
        public int Hash;
        public int Next;   // the next entry of the bucket, or -1
    }
}
