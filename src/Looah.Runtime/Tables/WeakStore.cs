using System.Runtime.ConstrainedExecution;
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
/// can continue from it. Handles are freed when their entry is dropped, and by the finalizer when the table is
/// dropped.</para>
/// <para>Not linear probing: keys whose hashes are only near each other, which a script can pick out by an ordinary
/// table's order, would make one long run. Once a chain is too long the store uses <see cref="KeyedHash"/> (D-082).
/// Insertion order doesn't depend on the hash, so it stays the same in every process.</para>
/// <para>A dead userdata whose <c>__gc</c> is to run comes back with all it leads to, which can be a weak table that died
/// with it (D-097). .NET runs a critical finalizer after the ordinary ones of the same collection, so this one can tell
/// whether that may have happened, and then waits for the next collection that finds the store dead. It waits only once: a
/// script that goes on dropping such userdata would otherwise keep every dead store. Then the engine's thread frees the
/// handles, since only it can be using a store that did come back (<see cref="EndRelease"/>).</para>
/// </remarks>
internal sealed class WeakStore : CriticalFinalizerObject
{
    private const int MinCapacity = 4;

    /// <summary>
    /// The size of a slot with its bucket, and that of a weak handle: a slot in a native table, with what .NET keeps
    /// beside it.
    /// </summary>
    public const int EntrySize = 64 + 4, HandleSize = 16;

    private readonly WeakSweeper _sweeper;

    // The first _used entries are taken, in insertion order. A bucket holds one more than its first entry's index, or 0.
    private Entry[] _entries = new Entry[MinCapacity];
    private int[] _buckets = new int[MinCapacity];
    private int _used;
    private int _finalized;   // FinalizerQueue.Finalized when last looked at
    private bool _registered;
    private volatile State _state;

    private enum State : byte
    {
        /// <summary>In use, as far as anyone knows.</summary>
        Normal,

        /// <summary>Found dead once, while a userdata may have brought it back.</summary>
        Deferred,

        /// <summary>Emptied after it was found dead twice. It has no finalizer registered.</summary>
        Released,
    }

    public WeakStore(bool weakKeys, bool weakValues, WeakSweeper sweeper)
    {
        _sweeper = sweeper;
        sweeper.Prepare();
        _finalized = Finalized;
        WeakKeys = weakKeys;
        WeakValues = weakValues;
    }

    /// <summary>
    /// The store's size, after marking what it holds strongly, but for the values of weak keys: the trace counts those
    /// last (<see cref="MarkWeakKeysValues"/>). Objects held weakly aren't marked.
    /// </summary>
    public long MeasureMemory(MemoryTrace trace)
    {
        if (_state == State.Deferred)
        {
            Revive();   // something leads to it
        }

        // The slots go with dead entries too, at the next rehash.
        trace.AddWeaklyHeld(default, Math.Max(0L, _entries.Length - MinCapacity) * EntrySize);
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

    ~WeakStore()
    {
        var finalized = Finalized;
        if (finalized != _finalized)
        {
            _finalized = finalized;
            if (_state == State.Normal)
            {
                _state = State.Deferred;
                GC.ReRegisterForFinalize(this);
                return;
            }

            if (_sweeper.TryReleaseLater(this))
            {
                return;
            }
        }

        FreeHandles();
    }

    private int Finalized => _sweeper.Memory?.Finalizers.Finalized ?? 0;

    /// <summary>The one that was to be released before this, while it waits for <see cref="EndRelease"/>.</summary>
    public WeakStore? NextReleased { get; set; }

    /// <summary>Frees every handle, from a finalizer: nothing can use the store any more.</summary>
    public void FreeHandles() => FreeAll(_entries);

    /// <summary>
    /// Empties a store that was found dead twice, on the engine's thread. One that was used or measured in between has come
    /// back, and stays as it is.
    /// </summary>
    public void EndRelease()
    {
        if (_state != State.Deferred)
        {
            GC.ReRegisterForFinalize(this);
            return;
        }

        _sweeper.Work += _entries.Length;
        FreeAll(_entries);
        _entries = [];
        _buckets = [];
        _used = 0;
        _registered = false;
        IsKeyed = false;
        _state = State.Released;
    }

    // A script uses a store that was found dead, or could: a userdata has brought it back.
    private void Revive()
    {
        if (_state == State.Released)
        {
            _entries = new Entry[MinCapacity];
            _buckets = new int[MinCapacity];
            GC.ReRegisterForFinalize(this);
        }

        _state = State.Normal;
        if (_registered)
        {
            _sweeper.Register(this);   // whose handle on it went when it was found dead
        }
    }

    /// <summary>Whether object keys are held weakly.</summary>
    public bool WeakKeys { get; }

    /// <summary>Whether object values are held weakly.</summary>
    public bool WeakValues { get; }

    /// <summary>The slots there are, used or not.</summary>
    public int Capacity => _entries.Length;

    /// <summary>Whether the keys collided too often under the fixed hash, so that entries are found by <see cref="KeyedHash"/>.</summary>
    public bool IsKeyed { get; private set; }

    /// <summary>The most entries a lookup can visit now.</summary>
    public int LongestWalk()
    {
        var longest = 0;
        foreach (var bucket in _buckets)
        {
            longest = Math.Max(longest, ChainLength(bucket - 1));
        }

        return longest;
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

        if (_state != State.Normal)
        {
            Revive();
        }

        var i = Find(key, HashOf(key));
        if (i < 0)
        {
            return default;
        }

        var value = ValueOf(ref _entries[i]);   // nil if it was removed or collected; the caller holds the key

        // Every method that reads a handle keeps the store alive to its end, so the finalizer can't free the handle
        // while it is in use (the table may be dropped during the call).
        GC.KeepAlive(this);
        return value;
    }

    /// <summary>
    /// Drops the collected entries among <paramref name="count"/> slots from <paramref name="start"/>. They keep their
    /// places, and a key that is alive stays with its place, as after a removal. A rehash may have moved entries since
    /// the last call, which misses none that matter: it drops every collected one itself.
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
            if (e.Removed || IsAlive(ref e))
            {
                continue;   // or a free slot
            }

            if (e.WeakKey && Target(e.KeyHandle) is null)
            {
                FreeEntry(ref e);
                e = new Entry { Removed = true, Hash = e.Hash, Next = e.Next };
            }
            else
            {
                // Only the value died. As after a removal the key stays, since a traversal may stand on it.
                ReleaseValue(ref e);
                e.Removed = true;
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
            if (_state != State.Normal)
            {
                Revive();   // before a rehash measures memory, which could empty it
            }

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
            if (_state != State.Normal)
            {
                Revive();
            }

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
            hash = HashOf(key);   // it may have changed the hash
        }

        if (!IsKeyed && ChainLength(_buckets[hash & (_buckets.Length - 1)] - 1) >= KeyedHash.MaxChain)
        {
            BecomeKeyed();
            hash = HashOf(key);
        }

        ref var entry = ref _entries[_used];
        entry = new Entry { Hash = hash };
        Link(_used);
        if (WeakKeys && IsObject(key))
        {
            entry.KeyHandle = Allocate(key.AsObject()!, isKey: true);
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
            var v = ValueOf(ref e);
            var k = KeyOf(ref e);
            if (v.IsNil || k.IsNil || (e.WeakKey && k.AsObject() is LuaUserdata { Finalizer.IsGone: true }))
            {
                continue;   // removed or collected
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

    // A short handle: it gives nothing from the moment .NET finds the object dead. One that tracks resurrection would
    // still give a table that only another's finalizer keeps, after its own finalizer freed its handles, or while it does.
    //
    // But §2.10.2 keeps a userdata with a __gc in the tables it is a key of until that has run, so such a key has a handle
    // that tracks resurrection (D-097). Reading one is safe. When the userdata first dies, a store it leads to isn't freed
    // (the finalizer above). When it dies again, that store isn't freed before the userdata is marked as gone, after which
    // no traversal gives it out. All other uses of a handle's target only compare it, or have the key from a script.
    private static WeakGCHandle<LuaObject> Allocate(LuaObject target, bool isKey = false)
    {
#if DEBUG
        Interlocked.Increment(ref LiveHandles);
#endif
        return new WeakGCHandle<LuaObject>(target, trackResurrection: isKey && target is LuaUserdata { Finalizer: not null });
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

    private int HashOf(LuaValue key) => IsKeyed ?KeyedHash.Of(key) : LuaTable.Hash(key);

    // Puts an entry whose hash is set at the front of its bucket's chain.
    private void Link(int entry)
    {
        ref var e = ref _entries[entry];
        ref var bucket = ref _buckets[e.Hash & (_buckets.Length - 1)];
        e.Next = bucket - 1;
        bucket = entry + 1;
    }

    private int ChainLength(int entry)
    {
        var length = 0;
        for (; entry >= 0; entry = _entries[entry].Next)
        {
            length++;
        }

        return length;
    }

    // Finds the entries by the keyed hash from now on. They keep their places, so nothing is allocated and a traversal
    // under way goes on.
    private void BecomeKeyed()
    {
        IsKeyed = true;
        _sweeper.Work += _used;
        Array.Clear(_buckets);
        for (var i = 0; i < _used; i++)
        {
            ref var e = ref _entries[i];
            var key = KeyOf(ref e);   // held while it is hashed; a removed entry still has it
            if (key.IsNil)
            {
                e.Next = -1;   // collected: no lookup can want it, and the next rehash drops it
                continue;
            }

            e.Hash = KeyedHash.Of(key);
            Link(i);
        }
    }

    private void StoreValue(ref Entry e, LuaValue value)
    {
        e.Removed = false;
        if (WeakValues && IsObject(value))
        {
            e.ValueHandle = Allocate(value.AsObject()!);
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
        (2 * MemoryBudget.ArrayHeader) + ((long)size * (EntrySize + (WeakKeys ? HandleSize : 0) + (WeakValues ? HandleSize : 0)));

    // The slots for the live entries and one more: at most half full, so the next rehash is at least a quarter of the size
    // away. Any fuller, and a script that adds and removes one key could make every other write a rehash.
    private int SizeForLive()
    {
        var live = 0;
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            if (!e.Removed && IsAlive(ref e))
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
        var used = _used;
        _entries = new Entry[size];
        _buckets = new int[size];
        _sweeper.Work += old.Length + size;
        _used = 0;
        foreach (ref var e in old.AsSpan(0, used))
        {
            if (e.Removed || !IsAlive(ref e))
            {
                FreeEntry(ref e);
                continue;
            }

            _entries[_used] = e;
            Link(_used);
            _used++;
        }

        // Only a smaller size joins chains.
        if (!IsKeyed && size < old.Length && LongestWalk() > KeyedHash.MaxChain)
        {
            BecomeKeyed();
        }

        GC.KeepAlive(this);
    }

    private struct Entry
    {
        public bool Removed;
        public int Hash;

        // The next entry of the bucket, or -1.
        public int Next;
        public LuaValue Key;
        public LuaValue Value;
        public WeakGCHandle<LuaObject> KeyHandle;
        public WeakGCHandle<LuaObject> ValueHandle;

        /// <summary>Whether the key is held by its handle, not by <see cref="Key"/>.</summary>
        public readonly bool WeakKey => KeyHandle.IsAllocated;

        /// <summary>Whether the value is held by its handle, not by <see cref="Value"/>.</summary>
        public readonly bool WeakValue => ValueHandle.IsAllocated;
    }
}
