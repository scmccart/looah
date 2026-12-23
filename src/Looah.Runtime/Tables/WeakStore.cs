using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// The contents of a weak table (<c>__mode</c> with <c>k</c>, <c>v</c> or both; design D5, D-024, D-081). A weak key or
/// weak value is a weak handle. A weak key's value is held strongly until the key dies, as in Lua 5.1: a value that leads
/// to its own key keeps the entry.
/// </summary>
/// <remarks>
/// <para>Only objects (tables, functions, threads, userdata) are held weakly. Strings, numbers and booleans are values
/// and stay (§2.10.2). A collected entry reads as absent at once. What it still holds is dropped by the engine's
/// <see cref="WeakSweeper"/>, or at the table's next rehash, which also reclaims its slot.</para>
/// <para>Not on <c>DependentHandle</c>, which would free such values at once and collect entries that keep themselves
/// alive: .NET's collector takes quadratic time over a chain of them, inside one collection, where nothing can stop it
/// (D-081).</para>
/// <para>Open addressing with linear probing. A removed or collected entry keeps its place, so <c>next</c> can continue
/// from it. Handles are freed when their entry is dropped, and by the finalizer when the table is dropped.</para>
/// </remarks>
internal sealed class WeakStore
{
    private const int MinCapacity = 4;

    /// <summary>A slot's size, and that of a weak handle: a slot in a native table, with what .NET keeps beside it.</summary>
    public const int EntrySize = 56, HandleSize = 16;

    private readonly WeakSweeper _sweeper;
    private Entry[] _entries = new Entry[MinCapacity];
    private int _used;
    private bool _registered;

    public WeakStore(bool weakKeys, bool weakValues, WeakSweeper sweeper)
    {
        _sweeper = sweeper;
        WeakKeys = weakKeys;
        WeakValues = weakValues;
    }

    /// <summary>
    /// The store's size, after marking what it holds strongly, but for the values of weak keys: the trace counts those
    /// last (<see cref="MarkWeakKeysValues"/>). Objects held weakly aren't marked.
    /// </summary>
    public long MeasureMemory(MemoryTrace trace)
    {
        // The slots go with dead entries too, at the next rehash.
        trace.AddWeaklyHeld(default, (long)(_entries.Length - MinCapacity) * EntrySize);
        trace.AddScan(3 * _entries.Length);
        long size = MemoryBudget.WeakStoreSize + (_registered ? WeakSweeper.StoreSize : 0);
        var deferred = false;
        foreach (ref var e in _entries.AsSpan())
        {
            size += (e.WeakKey ? HandleSize : 0) + (e.WeakValue ? HandleSize : 0);
            trace.Mark(e.Key);
            if (!e.WeakKey)
            {
                trace.Mark(e.Value);
            }
            else if (e.Value.AsObject() is not null)
            {
                deferred = true;
            }
        }

        if (deferred)
        {
            trace.AddWeakKeyed(this);
        }

        return size;
    }

    /// <summary>
    /// Marks the values of weak keys. All of them, whether the trace has reached the key or not: .NET holds the value until
    /// it has collected the key, which is never if the value leads to it.
    /// </summary>
    public void MarkWeakKeysValues(MemoryTrace trace)
    {
        foreach (ref var e in _entries.AsSpan())
        {
            if (e.WeakKey)
            {
                trace.Mark(e.Value);
            }
        }
    }

    /// <summary>The weak keys that <paramref name="trace"/> has reached.</summary>
    public int CountKeys(MemoryTrace trace)
    {
        var count = 0;
        foreach (ref var e in _entries.AsSpan())
        {
            if (e.WeakKey && Target(e.KeyHandle) is { } key && trace.IsMarked(key))
            {
                count++;
            }
        }

        GC.KeepAlive(this);
        return count;
    }

    ~WeakStore() => FreeAll(_entries);

    /// <summary>Whether object keys are held weakly.</summary>
    public bool WeakKeys { get; }

    /// <summary>Whether object values are held weakly.</summary>
    public bool WeakValues { get; }

    /// <summary>The slots there are, used or not.</summary>
    public int Capacity => _entries.Length;

    /// <summary>Frees every handle now, when the table stops using this store. The store must not be used again.</summary>
    public void Release()
    {
        FreeAll(_entries);
        _entries = [];
        GC.SuppressFinalize(this);
    }

#if DEBUG
    /// <summary>Handles allocated and not yet freed by any store (tests, debug builds only).</summary>
    internal static int LiveHandles;
#endif

    public LuaValue Get(LuaValue key)
    {
        if (key.IsNil)
        {
            return default;
        }

        var i = Find(key, LuaTable.Hash(key));
        if (i < 0)
        {
            return default;
        }

        ref var e = ref _entries[i];
        var value = IsAlive(ref e) ? ValueOf(ref e) : default;

        // Every method that reads a handle keeps the store alive to its end, so the finalizer can't free the handle
        // while it is in use (the table may be dropped during the call).
        GC.KeepAlive(this);
        return value;
    }

    /// <summary>
    /// Drops the collected entries among <paramref name="count"/> slots from <paramref name="start"/>. They keep their
    /// places, as after a removal. A rehash may have moved entries since the last call, which misses none that matter: it
    /// drops every collected one itself.
    /// </summary>
    /// <returns>The slots visited: fewer than <paramref name="count"/> at the end.</returns>
    public int Sweep(int start, int count)
    {
        if (start >= _entries.Length)
        {
            return 0;
        }

        var slots = _entries.AsSpan(start);
        slots = slots[..Math.Min(count, slots.Length)];
        foreach (ref var e in slots)
        {
            if (e.Used && !e.Removed && !IsAlive(ref e))
            {
                FreeEntry(ref e);
                e = new Entry { Used = true, Removed = true, Hash = e.Hash };
            }
        }

        GC.KeepAlive(this);
        return slots.Length;
    }

    /// <summary>Removes every entry and frees its handles, keeping the entry array's size (<c>table.clear</c>).</summary>
    public void Clear()
    {
        foreach (ref var e in _entries.AsSpan())
        {
            FreeEntry(ref e);
            e = default;
        }

        _used = 0;
        GC.KeepAlive(this);
    }

    public void Set(LuaValue key, LuaValue value)
    {
        try
        {
            _sweeper.BeforeWrite();
            SetCore(key, value);
        }
        finally
        {
            GC.KeepAlive(this);
        }
    }

    /// <summary>Lua's <c>next</c> over the live entries.</summary>
    public bool Next(ref LuaValue key, out LuaValue value)
    {
        try
        {
            return NextCore(ref key, out value);
        }
        finally
        {
            GC.KeepAlive(this);
        }
    }

    private void SetCore(LuaValue key, LuaValue value)
    {
        // The table has already rejected nil and NaN keys.
        var hash = LuaTable.Hash(key);
        var i = Find(key, hash);
        if (i >= 0)
        {
            ref var e = ref _entries[i];
            ReleaseValue(ref e);
            if (value.IsNil)
            {
                e.Removed = true;
            }
            else
            {
                StoreValue(ref e, value);
            }

            return;
        }

        if (value.IsNil)
        {
            return;
        }

        if ((_used + 1) * 4 > _entries.Length * 3)
        {
            Rehash();
        }

        var mask = _entries.Length - 1;
        var j = hash & mask;
        while (_entries[j].Used)
        {
            j = (j + 1) & mask;
        }

        ref var entry = ref _entries[j];
        entry = new Entry { Used = true, Hash = hash };
        if (WeakKeys && IsObject(key))
        {
            entry.KeyHandle = Allocate(key.AsObject()!);
            entry.WeakKey = true;
        }
        else
        {
            entry.Key = key;
        }

        StoreValue(ref entry, value);
        _used++;
    }

    private bool NextCore(ref LuaValue key, out LuaValue value)
    {
        var i = 0;
        if (!key.IsNil)
        {
            // The caller holds the key, so its entry can't have been collected; its value may have been.
            var at = Find(key, LuaTable.Hash(key));
            if (at < 0)
            {
                LuaThrow.InvalidKeyToNext();
            }

            i = at + 1;
        }

        for (; i < _entries.Length; i++)
        {
            ref var e = ref _entries[i];
            if (!e.Used || e.Removed || !IsAlive(ref e))
            {
                continue;
            }

            var v = ValueOf(ref e);
            var k = KeyOf(ref e);
            if (v.IsNil || k.IsNil)
            {
                continue;   // collected after the check above
            }

            key = k;
            value = v;
            return true;
        }

        key = default;
        value = default;
        return false;
    }

    private static bool IsObject(LuaValue v) => v.Type is LuaType.Table or LuaType.Function or LuaType.Thread or LuaType.Userdata;

    private static bool IsAlive(ref Entry e) =>
        (!e.WeakKey || Target(e.KeyHandle) is not null) && (!e.WeakValue || Target(e.ValueHandle) is not null);

    private static LuaObject? Target(WeakGCHandle<LuaObject> handle) => handle.TryGetTarget(out var target) ? target : null;

    private static LuaValue KeyOf(ref Entry e) =>
        e.WeakKey ? new LuaValue(Target(e.KeyHandle)) : e.Key;

    private static LuaValue ValueOf(ref Entry e)
    {
        if (e.Removed)
        {
            return default;
        }

        return e.WeakValue ? new LuaValue(Target(e.ValueHandle)) : e.Value;
    }

    // Tracks resurrection: a key that a finalizer still sees is still in the table (§2.10.2).
    private static WeakGCHandle<LuaObject> Allocate(LuaObject target)
    {
#if DEBUG
        Interlocked.Increment(ref LiveHandles);
#endif
        return new WeakGCHandle<LuaObject>(target, trackResurrection: true);
    }

    private static void Free(ref WeakGCHandle<LuaObject> handle)
    {
        if (handle.IsAllocated)
        {
            handle.Dispose();
#if DEBUG
            Interlocked.Decrement(ref LiveHandles);
#endif
        }

        handle = default;
    }

    private static void FreeAll(Entry[] entries)
    {
        foreach (ref var e in entries.AsSpan())
        {
            FreeEntry(ref e);
        }
    }

    private static void FreeEntry(ref Entry e)
    {
        Free(ref e.KeyHandle);
        Free(ref e.ValueHandle);
    }

    private static void ReleaseValue(ref Entry e)
    {
        Free(ref e.ValueHandle);
        e.WeakValue = false;
        e.Value = default;
    }

    private int Find(LuaValue key, int hash)
    {
        var target = IsObject(key) ? key.AsObject() : null;
        var mask = _entries.Length - 1;
        for (var i = hash & mask; ; i = (i + 1) & mask)
        {
            ref var e = ref _entries[i];
            if (!e.Used)
            {
                return -1;
            }

            if (e.Hash == hash && (e.WeakKey ? target is not null && ReferenceEquals(Target(e.KeyHandle), target) : LuaValue.RawEquals(e.Key, key)))
            {
                return i;
            }
        }
    }

    private void StoreValue(ref Entry e, LuaValue value)
    {
        e.Removed = false;
        if (WeakValues && IsObject(value))
        {
            e.ValueHandle = Allocate(value.AsObject()!);
            e.WeakValue = true;
            return;
        }

        // Strings and scalars are never weak. A string can be as large as any object, so it is swept too.
        if (e.WeakKey && !_registered && value.AsObject() is not null)
        {
            _registered = true;
            _sweeper.Register(this);
        }

        e.Value = value;
    }

    private long Bytes(int size) =>
        MemoryBudget.ArrayHeader + ((long)size * (EntrySize + (WeakKeys ? HandleSize : 0) + (WeakValues ? HandleSize : 0)));

    // The slots for the live entries and one more: at most half full, so the next rehash is at least a quarter of the size
    // away. Any fuller, and a script that adds and removes one key could make every other write a rehash.
    private int SizeForLive()
    {
        var live = 0;
        foreach (ref var e in _entries.AsSpan())
        {
            if (e.Used && !e.Removed && IsAlive(ref e))
            {
                live++;
            }
        }

        var size = MinCapacity;
        while (size < (live + 1) * 2)
        {
            size *= 2;
        }

        return size;
    }

    private void Rehash()
    {
        // Charged before anything changes, as it may be refused. The budget may also sweep this very store, which only drops
        // entries: they keep their places in old, and size is still enough. If it had .NET collect and that wasn't enough,
        // fewer entries may be left than were counted.
        var size = SizeForLive();
        if (_sweeper.Memory is { } memory && !memory.TryCharge(Bytes(size), least: Bytes(MinCapacity)))
        {
            size = SizeForLive();
            memory.Charge(Bytes(size));
        }

        var old = _entries;
        var entries = new Entry[size];
        _sweeper.Work += old.Length + size;
        var mask = size - 1;
        _used = 0;
        foreach (ref var e in old.AsSpan())
        {
            if (!e.Used)
            {
                continue;
            }

            if (e.Removed || !IsAlive(ref e))
            {
                FreeEntry(ref e);
                continue;
            }

            var j = e.Hash & mask;
            while (entries[j].Used)
            {
                j = (j + 1) & mask;
            }

            entries[j] = e;
            _used++;
        }

        _entries = entries;
        GC.KeepAlive(this);
    }

    private struct Entry
    {
        public bool Used;
        public bool Removed;
        public bool WeakKey;
        public bool WeakValue;
        public int Hash;
        public LuaValue Key;
        public LuaValue Value;
        public WeakGCHandle<LuaObject> KeyHandle;
        public WeakGCHandle<LuaObject> ValueHandle;
    }
}
