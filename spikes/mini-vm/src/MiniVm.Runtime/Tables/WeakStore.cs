using System.Runtime;
using System.Runtime.CompilerServices;

namespace MiniVm;

/// <summary>
/// The contents of a weak table (<c>__mode</c> <c>k</c>, <c>v</c> or <c>kv</c>; design D4), built on
/// <see cref="DependentHandle"/>:
/// <list type="bullet">
/// <item>weak key: a handle whose primary is the key and whose dependent is the value when the value is strong,
/// so a value that refers back to its key does not keep the key alive (an ephemeron, like
/// <see cref="ConditionalWeakTable{TKey,TValue}"/>);</item>
/// <item>weak value: a handle whose primary is the value.</item>
/// </list>
/// Only collectable values (tables, functions, host objects) are held weakly; numbers, booleans and strings are
/// values and stay. A collected entry reads as absent at once and its slot is reclaimed at the next rehash.
/// Open addressing keyed by identity hash; a removed entry keeps its key so <c>next</c> can resume after it.
/// </summary>
public sealed class WeakStore
{
    private struct Entry
    {
        public bool Used;
        public bool Removed;
        public bool ValCollectable;
        public int Hash;
        public ulong KeyBits;
        public ulong ValBits;
        public object? KeyStrong;
        public object? ValStrong;
        /// <summary>Weak key: primary = key, dependent = value (when the value is held through the key).</summary>
        public DependentHandle KeyHandle;
        /// <summary>Weak value: primary = value.</summary>
        public DependentHandle ValHandle;
    }

    private readonly bool _weakK;
    private readonly bool _weakV;
    private Entry[] _e = new Entry[8];
    private int _used;

    public WeakStore(bool weakKeys, bool weakValues)
    {
        _weakK = weakKeys;
        _weakV = weakValues;
    }

    ~WeakStore() => Free(_e);

    private static void Free(Entry[] entries)
    {
        foreach (ref var e in entries.AsSpan())
        {
            if (e.KeyHandle.IsAllocated) e.KeyHandle.Dispose();
            if (e.ValHandle.IsAllocated) e.ValHandle.Dispose();
        }
    }

    private static int HashOf(in Value key) =>
        key.IsCollectable ? Value.Mix((ulong)(uint)RuntimeHelpers.GetHashCode(key.Ref!)) : key.GetHashCode();

    private static bool Alive(ref Entry e) =>
        (!e.KeyHandle.IsAllocated || e.KeyHandle.Target is not null) && (!e.ValHandle.IsAllocated || e.ValHandle.Target is not null);

    private static Value KeyOf(ref Entry e) => Value.FromRaw(e.KeyBits, e.KeyStrong ?? e.KeyHandle.Target);

    private static Value ValOf(ref Entry e)
    {
        if (e.Removed) return default;
        if (!e.ValCollectable) return Value.FromRaw(e.ValBits, e.ValStrong);
        var r = e.ValStrong ?? (e.ValHandle.IsAllocated ? e.ValHandle.Target : e.KeyHandle.Dependent);
        return r is null ? default : Value.FromRaw(e.ValBits, r);
    }

    private int Find(in Value key, int hash)
    {
        var mask = _e.Length - 1;
        var i = hash & mask;
        while (true)
        {
            ref var e = ref _e[i];
            if (!e.Used) return -1;
            if (e.Hash == hash && Alive(ref e) && KeyOf(ref e).Equals(key)) return i;
            i = (i + 1) & mask;
        }
    }

    public Value Get(in Value key)
    {
        if (key.IsNil) return default;
        var i = Find(key, HashOf(key));
        if (i < 0) return default;
        ref var e = ref _e[i];
        return Alive(ref e) ? ValOf(ref e) : default;
    }

    public void Set(in Value key, in Value value)
    {
        if (key.IsNil) throw LuaTable.NilIndex();
        if (key.IsNumber && double.IsNaN(key.Number)) throw LuaTable.NaNIndex();
        var hash = HashOf(key);
        var i = Find(key, hash);
        if (i >= 0)
        {
            ref var e = ref _e[i];
            ReleaseValue(ref e);
            if (value.IsNil) e.Removed = true;
            else StoreValue(ref e, key, value);
            return;
        }

        if (value.IsNil) return;
        if ((_used + 1) * 4 > _e.Length * 3) Rehash();
        var mask = _e.Length - 1;
        var j = hash & mask;
        while (_e[j].Used) j = (j + 1) & mask;
        ref var n = ref _e[j];
        n = new Entry { Used = true, Hash = hash, KeyBits = key.RawBits };
        if (_weakK && key.IsCollectable) n.KeyHandle = new DependentHandle(key.Ref, null);
        else n.KeyStrong = key.Ref;
        StoreValue(ref n, key, value);
        _used++;
    }

    private void StoreValue(ref Entry e, in Value key, in Value value)
    {
        e.Removed = false;
        e.ValBits = value.RawBits;
        e.ValCollectable = value.IsCollectable;
        if (!value.IsCollectable)
        {
            e.ValStrong = value.Ref; // strings and scalars are values: never weak
        }
        else if (_weakV)
        {
            e.ValHandle = new DependentHandle(value.Ref, null);
        }
        else if (e.KeyHandle.IsAllocated)
        {
            // Ephemeron: the value lives as long as the key.
            e.KeyHandle.Dependent = value.Ref;
        }
        else
        {
            e.ValStrong = value.Ref;
        }
    }

    private static void ReleaseValue(ref Entry e)
    {
        if (e.ValHandle.IsAllocated) e.ValHandle.Dispose();
        e.ValHandle = default;
        e.ValStrong = null;
        if (e.KeyHandle.IsAllocated) e.KeyHandle.Dependent = null;
        e.ValBits = 0;
    }

    private void Rehash()
    {
        var old = _e;
        var live = 0;
        foreach (ref var e in old.AsSpan())
            if (e.Used && !e.Removed && Alive(ref e)) live++;
        var size = 8;
        while (size * 3 < (live + 1) * 4) size *= 2;
        _e = new Entry[size];
        _used = 0;
        var mask = size - 1;
        foreach (ref var e in old.AsSpan())
        {
            if (!e.Used) continue;
            if (e.Removed || !Alive(ref e))
            {
                if (e.KeyHandle.IsAllocated) e.KeyHandle.Dispose();
                if (e.ValHandle.IsAllocated) e.ValHandle.Dispose();
                continue;
            }

            var j = e.Hash & mask;
            while (_e[j].Used) j = (j + 1) & mask;
            _e[j] = e;
            _used++;
        }
    }

    /// <summary>Lua's <c>next</c> over the live entries.</summary>
    public bool Next(ref Value key, out Value value)
    {
        var i = 0;
        if (!key.IsNil)
        {
            var at = Find(key, HashOf(key));
            if (at < 0) throw LuaTable.InvalidNext();
            i = at + 1;
        }

        for (; i < _e.Length; i++)
        {
            ref var e = ref _e[i];
            if (!e.Used || e.Removed || !Alive(ref e)) continue;
            var v = ValOf(ref e);
            if (v.IsNil) continue;
            key = KeyOf(ref e);
            value = v;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Live entries (tests).</summary>
    public int Count
    {
        get
        {
            var n = 0;
            foreach (ref var e in _e.AsSpan())
                if (e.Used && !e.Removed && Alive(ref e) && !ValOf(ref e).IsNil) n++;
            return n;
        }
    }

    /// <summary>A border, by probing like <c>unbound_search</c>.</summary>
    public int Length
    {
        get
        {
            var n = 0;
            while (!Get(n + 1).IsNil) n++;
            return n;
        }
    }
}
