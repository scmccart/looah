using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// What conversions of scripts' values gave to the host, which may keep it: a table assigned to a property, or a long string
/// passed to a method. The engine sees nothing of that otherwise, so it counts against the memory limit from here for as
/// long as .NET has it (engine R4, D-090).
/// </summary>
/// <remarks>
/// <para>Weak handles, chained by the objects' identity hashes, a random number .NET gives an object that no script can see
/// or choose. The handles of what .NET has collected are used again, so a script that passes a new table at each call
/// allocates nothing here once there are as many handles as calls between two collections.</para>
/// <para>It has a finalizer, for the handles, and so must not lead to its engine: what a finalizable object refers to outlives
/// a collection.</para>
/// </remarks>
internal sealed class HostKept
{
    /// <summary>What a conversion makes is counted from this size on: less isn't worth a handle.</summary>
    public const int MinBytes = 256;

    private const int MinCapacity = 16;
    private const int SlotSize = 24 + 4;   // an entry with its bucket

    private Entry[] _entries = [];
    private int[] _buckets = [];   // one more than the first entry's index, or 0
    private int _used;
    private int _handles;          // the first so many entries have one, used or not
    private int _peak;             // the most entries in use since the last measurement, as of the last sweep

    ~HostKept() => Free(0);

    /// <summary>The entries there is room for (tests).</summary>
    internal int Capacity => _entries.Length;

    /// <summary>
    /// Counts an object the host is about to get, unless it is known. Call it before the host has it, as it may raise "not
    /// enough memory".
    /// </summary>
    /// <param name="memory">The engine's budget.</param>
    /// <param name="value">A Lua object, which a measurement marks, or one of .NET's.</param>
    /// <param name="bytes">What an object of .NET's takes. It is charged.</param>
    public void Keep(MemoryBudget memory, object value, long bytes)
    {
        var hash = RuntimeHelpers.GetHashCode(value);
        if (!Knows(value, hash))
        {
            Add(memory, value, bytes, hash);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Knows(object value, int hash)
    {
        var entries = _entries;
        var buckets = _buckets;
        var found = false;
        if (buckets.Length > 0)
        {
            for (var i = buckets[hash & (buckets.Length - 1)] - 1; (uint)i < (uint)entries.Length; i = entries[i].Next)
            {
                ref var e = ref entries[i];
                if (e.Hash == hash && e.Value.TryGetTarget(out var target) && ReferenceEquals(target, value))
                {
                    found = true;
                    break;
                }
            }
        }

        GC.KeepAlive(this);   // the finalizer frees the handles read above
        return found;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Add(MemoryBudget memory, object value, long bytes, int hash)
    {
        memory.Charge(bytes);
        if (_used == _entries.Length)
        {
            Sweep();
            if (_used * 2 >= _entries.Length)
            {
                // The charge may measure the engine, which sweeps too, or shrinks this.
                var size = Math.Max(MinCapacity, _entries.Length * 2);
                memory.Charge(Bytes(size) - Bytes(_entries.Length) + ((size - _handles) * (long)WeakStore.HandleSize));
                Resize(size);
            }
        }

        ref var e = ref _entries[_used];
        if (_used < _handles)
        {
            e.Value.SetTarget(value);
        }
        else
        {
            e.Value = new WeakGCHandle<object>(value);
            _handles++;
        }

        e.Hash = hash;
        e.Bytes = bytes;
        Link(_used++);
        GC.KeepAlive(this);
    }

    /// <summary>
    /// Reports what the host may still have, as weakly held: .NET may not have collected yet what the host has dropped.
    /// </summary>
    /// <param name="trace">The measurement.</param>
    /// <param name="max">The memory limit.</param>
    public void MeasureMemory(MemoryTrace trace, long max)
    {
        trace.AddScan(_used);
        Sweep();

        // Room that was needed since the last measurement is kept, or a script that passes new objects would have it
        // allocated again and again. But not if it is much of the limit, as it isn't the script's to let go of.
        var needed = TotalBytes > max / 32 ? _used : _peak;
        var size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(needed * 2, MinCapacity));
        if (size <= _entries.Length / 4)
        {
            Resize(size);
        }

        _peak = _used;
        var bytes = TotalBytes;
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            if (e.Value.TryGetTarget(out var target))
            {
                bytes += e.Bytes;
                if (target is LuaObject value)
                {
                    trace.AddWeaklyHeld(new LuaValue(value), 0);
                }
            }
        }

        trace.AddWeaklyHeld(default, bytes);
        GC.KeepAlive(this);
    }

    private long TotalBytes => Bytes(_entries.Length) + ((long)_handles * WeakStore.HandleSize);

    private static long Bytes(int size) => size == 0 ? 0 : (2 * MemoryBudget.ArrayHeader) + ((long)size * SlotSize);

    // Moves the entries of what is alive to the front, and leaves the others' handles behind them for the next to come.
    private void Sweep()
    {
        _peak = Math.Max(_peak, _used);
        var live = 0;
        for (var i = 0; i < _used; i++)
        {
            if (_entries[i].Value.TryGetTarget(out _))
            {
                (_entries[live], _entries[i]) = (_entries[i], _entries[live]);
                live++;
            }
        }

        if (live < _used)
        {
            _used = live;
            Relink();
        }

        GC.KeepAlive(this);
    }

    // To a size with room for all entries in use.
    private void Resize(int size)
    {
        Free(size);
        Array.Resize(ref _entries, size);
        _buckets = new int[size];
        Relink();
    }

    private void Free(int from)
    {
        for (; _handles > from; _handles--)
        {
            _entries[_handles - 1].Value.Dispose();
        }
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
        ref var e = ref _entries[i];
        ref var bucket = ref _buckets[e.Hash & (_buckets.Length - 1)];
        e.Next = bucket - 1;
        bucket = i + 1;
    }

    private struct Entry
    {
        public WeakGCHandle<object> Value;
        public long Bytes;   // 0 for a Lua object
        public int Hash;
        public int Next;   // the next entry of the bucket, or -1
    }
}

/// <summary>Counts what the host is about to get (<see cref="HostKept.Keep"/>), with the engine's budget.</summary>
internal static class HostKeeping
{
    /// <summary>Counts a Lua object, or one of .NET's that takes <paramref name="bytes"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Keep(this LuaEngine engine, object value, long bytes) => engine.Kept.Keep(engine.Memory, value, bytes);

    /// <summary>Counts a bound object. What it takes only the host knows, so a small one's size stands for it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void KeepBound(this LuaEngine engine, object value) => engine.Keep(value, LuaReading.ObjectSize);

    /// <summary>Counts what <see cref="LuaConvert{T}"/> made of <paramref name="value"/>, if it is a Lua object, a bound one or a long string.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void KeepConverted<T>(this LuaEngine engine, LuaValue value, T result)
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            KeepReference(engine, value, result);
        }
    }

    private static void KeepReference<T>(LuaEngine engine, LuaValue value, T result)
    {
        if (ViewElement<T>.IsLua)
        {
            if (value.AsObject() is { } o)
            {
                engine.Keep(o, 0);
            }
        }
        else if (result is string text)
        {
            if (MemoryBudget.TextBytes(text.Length) is >= HostKept.MinBytes and var bytes)
            {
                engine.Keep(text, bytes);
            }
        }
        else if (!typeof(T).IsValueType && value.IsUserdata && result is not null)
        {
            engine.KeepBound(result);
        }
    }
}
