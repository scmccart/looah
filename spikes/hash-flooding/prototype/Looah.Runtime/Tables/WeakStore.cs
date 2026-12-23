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
/// <para>Entries in insertion order, chained from buckets. A removed or collected entry keeps its place, so <c>next</c>
/// can continue from it. Handles are freed when their entry is dropped, and by the finalizer when the table is dropped.
/// Not linear probing: keys whose hashes are only near each other, which a script can pick out by an ordinary table's
/// order, would make one long run. Once a chain is too long the store uses <see cref="KeyedHash"/> (D-082); the order
/// doesn't depend on the hash, so it stays the same in every process.</para>
/// </remarks>
internal sealed class WeakStore
{
    private const int MinCapacity = 4;

    private readonly WeakSweeper _sweeper;

    // The first _used entries are taken, in insertion order. A bucket holds one more than its first entry's index, or 0.
    private Entry[] _entries = new Entry[MinCapacity];
    private int[] _buckets = new int[MinCapacity];
    private int _used;
    private bool _registered;
    private bool _keyed;

    public WeakStore(bool weakKeys, bool weakValues, WeakSweeper sweeper)
    {
        _sweeper = sweeper;
        WeakKeys = weakKeys;
        WeakValues = weakValues;
    }

    ~WeakStore() => FreeAll(_entries);

    /// <summary>Whether object keys are held weakly.</summary>
    public bool WeakKeys { get; }

    /// <summary>Whether object values are held weakly.</summary>
    public bool WeakValues { get; }

    /// <summary>The slots there are, used or not.</summary>
    public int Capacity => _entries.Length;

    /// <summary>Whether the keys collided too often under the fixed hash (tests).</summary>
    public bool IsKeyed => _keyed;

    /// <summary>The longest walk a lookup can take now, in entries (tests).</summary>
    public int LongestWalk() => _buckets.Max(b => ChainLength(b - 1));

    private int HashOf(LuaValue key) => _keyed ? KeyedHash.Of(key) : LuaTable.Hash(key);

    private int ChainLength(int entry)
    {
        var length = 0;
        for (; entry >= 0; entry = _entries[entry].Next)
        {
            length++;
        }

        return length;
    }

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

        var i = Find(key, HashOf(key));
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
                e = new Entry { Used = true, Removed = true, Hash = e.Hash, Next = e.Next };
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

        Array.Clear(_buckets);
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
        var hash = HashOf(key);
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
            hash = HashOf(key);   // the rehash may have changed the hash
        }

        if (!_keyed && ChainLength(_buckets[hash & (_buckets.Length - 1)] - 1) == KeyedHash.MaxChain)
        {
            _keyed = true;
            Rehash();
            hash = KeyedHash.Of(key);
        }

        ref var bucket = ref _buckets[hash & (_buckets.Length - 1)];
        ref var entry = ref _entries[_used];
        entry = new Entry { Used = true, Hash = hash, Next = bucket - 1 };
        bucket = _used + 1;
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
            var at = Find(key, HashOf(key));
            if (at < 0)
            {
                LuaThrow.InvalidKeyToNext();
            }

            i = at + 1;
        }

        for (; i < _used; i++)
        {
            ref var e = ref _entries[i];
            if (e.Removed || !IsAlive(ref e))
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
        for (var i = _buckets[hash & (_buckets.Length - 1)] - 1; i >= 0;)
        {
            ref var e = ref _entries[i];
            if (e.Hash == hash && (e.WeakKey ? target is not null && ReferenceEquals(Target(e.KeyHandle), target) : LuaValue.RawEquals(e.Key, key)))
            {
                return i;
            }

            i = e.Next;
        }

        return -1;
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
            e.ValueHandle = Allocate(value.AsObject()!);
            e.WeakValue = true;
        }
        else
        {
            if (e.WeakKey && !_registered)
            {
                _registered = true;
                _sweeper.Register(this);
            }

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

        // At most half full, so the next rehash is at least a quarter of the size away. Any fuller, and a script that
        // adds and removes one key could make every other write a rehash.
        var size = MinCapacity;
        while (size < (live + 1) * 2)
        {
            size *= 2;
        }

        _sweeper.Work += old.Length + size;
        _entries = new Entry[size];
        _buckets = new int[size];
        _used = 0;
        foreach (ref var e in old.AsSpan())
        {
            if (!e.Used)
            {
                continue;
            }

            // Held while its hash is computed; nil if it was collected.
            var key = e.Removed || !IsAlive(ref e) ? default : KeyOf(ref e);
            if (key.IsNil)
            {
                FreeEntry(ref e);
                continue;
            }

            e.Hash = HashOf(key);
            ref var bucket = ref _buckets[e.Hash & (size - 1)];
            e.Next = bucket - 1;
            _entries[_used] = e;
            bucket = ++_used;
        }

        GC.KeepAlive(this);

        // A smaller size joins chains. The entries are all live here, so doing it again only recomputes hashes.
        if (!_keyed && _buckets.Any(b => ChainLength(b - 1) > KeyedHash.MaxChain))
        {
            _keyed = true;
            Rehash();
        }
    }

    private struct Entry
    {
        public bool Used;
        public bool Removed;
        public bool WeakKey;
        public bool WeakValue;
        public int Hash;

        // The next entry of the bucket, or -1.
        public int Next;
        public LuaValue Key;
        public LuaValue Value;
        public WeakGCHandle<LuaObject> KeyHandle;
        public WeakGCHandle<LuaObject> ValueHandle;
    }
}
