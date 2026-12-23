using System.Runtime;

namespace Looah;

/// <summary>
/// The contents of a weak table (<c>__mode</c> with <c>k</c>, <c>v</c> or both; design D5, D-024), on
/// <see cref="DependentHandle"/>:
/// <list type="bullet">
/// <item>a weak key is a handle whose primary is the key and whose dependent is the value, when the value is a strong
/// object: a value that refers back to its key then doesn't keep it alive (an ephemeron);</item>
/// <item>a weak value is a handle whose primary is the value.</item>
/// </list>
/// Only objects (tables, functions, threads, userdata) are held weakly. Strings, numbers and booleans are values and
/// stay (§2.10.2). A collected entry reads as absent at once; its slot is reclaimed at the next rehash.
/// </summary>
/// <remarks>
/// Open addressing with linear probing. A removed or collected entry keeps its place, so <c>next</c> can continue
/// from it. Handles are freed when their entry is dropped at a rehash, and by the finalizer when the table is dropped.
/// </remarks>
internal sealed class WeakStore
{
    private Entry[] _entries = new Entry[8];
    private int _used;

    // A dependent handle's cost: a slot in a native handle table and its secondary object.
    private const int HandleSize = 24;

    private readonly MemoryBudget? _memory;

    public WeakStore(bool weakKeys, bool weakValues, MemoryBudget? memory = null)
    {
        WeakKeys = weakKeys;
        WeakValues = weakValues;
        _memory = memory;
    }

    /// <summary>The entries there is room for.</summary>
    public int Capacity => _entries.Length;

    /// <summary>
    /// The store's size, after marking what it holds strongly. Objects held weakly aren't marked; the value of a weak
    /// key is an ephemeron, counted once its key is (<see cref="MarkEphemerons"/>).
    /// </summary>
    public long MeasureMemory(MemoryTrace trace)
    {
        var size = 64 + MemoryBudget.ArrayHeader + ((long)_entries.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<Entry>());
        var ephemerons = false;
        foreach (ref var e in _entries.AsSpan())
        {
            size += (e.WeakKey ? HandleSize : 0) + (e.WeakValue ? HandleSize : 0);
            trace.Mark(e.Key);
            trace.Mark(e.Value);
            ephemerons |= e.DependentValue;
        }

        if (ephemerons)
        {
            trace.AddEphemerons(this);
        }

        GC.KeepAlive(this);
        return size;
    }

    /// <summary>Marks the values whose keys are marked, or <paramref name="all"/>. Returns whether any was new.</summary>
    public bool MarkEphemerons(MemoryTrace trace, bool all)
    {
        var progress = false;
        foreach (ref var e in _entries.AsSpan())
        {
            if (e.DependentValue && e.KeyHandle.Target is LuaObject key && e.KeyHandle.Dependent is LuaObject value
                && (all || trace.IsMarked(key)) && !trace.IsMarked(value))
            {
                trace.Mark(new LuaValue(value));
                progress = true;
            }
        }

        GC.KeepAlive(this);
        return progress;
    }

    ~WeakStore() => FreeAll(_entries);

    /// <summary>Whether object keys are held weakly.</summary>
    public bool WeakKeys { get; }

    /// <summary>Whether object values are held weakly.</summary>
    public bool WeakValues { get; }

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
            entry.KeyHandle = Allocate(key.AsObject()!, null);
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
        (!e.WeakKey || e.KeyHandle.Target is not null) && (!e.WeakValue || e.ValueHandle.Target is not null);

    private static LuaValue KeyOf(ref Entry e) =>
        e.WeakKey ? new LuaValue(e.KeyHandle.Target as LuaObject) : e.Key;

    private static LuaValue ValueOf(ref Entry e)
    {
        if (e.Removed)
        {
            return default;
        }

        if (e.WeakValue)
        {
            return new LuaValue(e.ValueHandle.Target as LuaObject);
        }

        return e.DependentValue ? new LuaValue(e.KeyHandle.Dependent as LuaObject) : e.Value;
    }

    private static DependentHandle Allocate(object primary, object? dependent)
    {
#if DEBUG
        Interlocked.Increment(ref LiveHandles);
#endif
        return new DependentHandle(primary, dependent);
    }

    private static void Free(ref DependentHandle handle)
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
        if (e.DependentValue)
        {
            e.KeyHandle.Dependent = null;
            e.DependentValue = false;
        }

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

            if (e.Hash == hash && (e.WeakKey ? target is not null && ReferenceEquals(e.KeyHandle.Target, target) : LuaValue.RawEquals(e.Key, key)))
            {
                return i;
            }
        }
    }

    private void StoreValue(ref Entry e, LuaValue value)
    {
        e.Removed = false;
        if (!IsObject(value))
        {
            e.Value = value;   // strings and scalars are never weak
        }
        else if (WeakValues)
        {
            e.ValueHandle = Allocate(value.AsObject()!, null);
            e.WeakValue = true;
        }
        else if (e.WeakKey)
        {
            // An ephemeron: the value lives as long as the key, and doesn't keep the key alive.
            e.KeyHandle.Dependent = value.AsObject();
            e.DependentValue = true;
        }
        else
        {
            e.Value = value;
        }
    }

    private void Rehash()
    {
        var old = _entries;
        var live = 0;
        foreach (ref var e in old.AsSpan())
        {
            if (e.Used && !e.Removed && IsAlive(ref e))
            {
                live++;
            }
        }

        var size = 8;
        while (size * 3 < (live + 1) * 4)
        {
            size *= 2;
        }

        _memory?.Charge(MemoryBudget.ArrayHeader + ((long)size * (System.Runtime.CompilerServices.Unsafe.SizeOf<Entry>() + HandleSize)));
        var entries = new Entry[size];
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
        public bool DependentValue;
        public int Hash;
        public LuaValue Key;
        public LuaValue Value;
        public DependentHandle KeyHandle;
        public DependentHandle ValueHandle;
    }
}
