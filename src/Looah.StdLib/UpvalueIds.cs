using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// The userdata <c>debug.upvalueid</c> gives for each variable, for as long as the variable lives. One per engine.
/// </summary>
/// <remarks>
/// Not a <c>ConditionalWeakTable</c>. A script can give an id a metatable that leads to the next
/// variable, and .NET's collector takes quadratic time over such a chain (D-081). Here an id is held strongly until its
/// variable is seen to be gone, at the next rehash or measurement of memory; a script that makes an id lead to its own variable keeps both, as a
/// weak table does in Lua 5.1. Open addressing with linear probing; nothing is removed between rehashes.
/// </remarks>
internal sealed class UpvalueIds(LuaEngine engine) : ILuaMemoryHolder
{
    // An entry with its weak handle, and an id: a userdata, and the slots an id can come to.
    private const int EntrySize = 24 + 16, IdSize = 40 + (3 * EntrySize);

    private Entry[] _entries = new Entry[8];
    private int _used;

    ~UpvalueIds()
    {
        foreach (ref var e in _entries.AsSpan())
        {
            e.Variable.Dispose();
        }
    }

    /// <summary>The entries there is room for (tests).</summary>
    internal int Capacity => _entries.Length;

    /// <summary>The most entries a lookup of an id can visit now (tests).</summary>
    internal int LongestProbe()
    {
        var mask = _entries.Length - 1;
        var longest = 0;
        for (var i = 0; i < _entries.Length; i++)
        {
            if (_entries[i].Id is not null)
            {
                longest = Math.Max(longest, ((i - _entries[i].Hash) & mask) + 1);
            }
        }

        return longest;
    }

    /// <summary>The id of <paramref name="variable"/>, made if it has none.</summary>
    public LuaUserdata Get(object variable)
    {
        // Keyed by .NET's per-process secret: identity hashes come from a simple generator, and ones that are only near
        // each other would make one long run here (D-082).
        var identity = RuntimeHelpers.GetHashCode(variable);
        var hash = string.GetHashCode(MemoryMarshal.Cast<int, char>(new ReadOnlySpan<int>(in identity)));
        var i = Slot(_entries, hash, variable);
        if (_entries[i].Id is null)
        {
            engine.ChargeMemory(IdSize);   // before anything changes; it may rehash (MeasureMemory)
            i = Slot(_entries, hash, variable);
            if ((_used + 1) * 4 > _entries.Length * 3)
            {
                Rehash();
                i = Slot(_entries, hash, variable);
            }

            _entries[i] = new Entry { Hash = hash, Id = new LuaUserdata(Content.Instance), Variable = new WeakGCHandle<object>(variable) };
            _used++;
        }

        var id = _entries[i].Id!;
        GC.KeepAlive(this);   // the finalizer frees the handles read above
        return id;
    }

    /// <summary>Reports the ids of variables that still live, and lets the others go.</summary>
    public void MeasureMemory(LuaMemoryMeter meter)
    {
        // Otherwise a dropped variable's id, and all its metatable leads to, would count until enough new ids are made.
        foreach (ref var e in _entries.AsSpan())
        {
            if (e.Id is not null && !e.Variable.TryGetTarget(out _))
            {
                Rehash();
                break;
            }
        }

        meter.AddBytes(24);
        foreach (ref var e in _entries.AsSpan())
        {
            meter.AddWeaklyHeld(e.Id is null ? LuaValue.Nil : e.Id, EntrySize);
        }

        GC.KeepAlive(this);
    }

    // The slot of the variable's entry, or the free one where it goes. No table is ever full.
    private static int Slot(Entry[] entries, int hash, object variable)
    {
        var mask = entries.Length - 1;
        var i = hash & mask;
        while (entries[i].Id is not null
            && !(entries[i].Hash == hash && entries[i].Variable.TryGetTarget(out var target) && ReferenceEquals(target, variable)))
        {
            i = (i + 1) & mask;
        }

        return i;
    }

    private void Rehash()
    {
        var live = 0;
        foreach (ref var e in _entries.AsSpan())
        {
            if (e.Id is not null && e.Variable.TryGetTarget(out _))
            {
                live++;
            }
        }

        // Half full at most, so the next rehash is at least a quarter of the size away.
        var size = 8;
        while (size < (live + 1) * 2)
        {
            size *= 2;
        }

        var entries = new Entry[size];
        _used = 0;
        foreach (ref var e in _entries.AsSpan())
        {
            if (e.Id is null)
            {
                continue;
            }

            if (!e.Variable.TryGetTarget(out _))
            {
                e.Variable.Dispose();
                continue;
            }

            var i = e.Hash & (size - 1);
            while (entries[i].Id is not null)
            {
                i = (i + 1) & (size - 1);
            }

            entries[i] = e;
            _used++;
        }

        _entries = entries;
    }

    private struct Entry
    {
        public int Hash;
        public LuaUserdata? Id;
        public WeakGCHandle<object> Variable;
    }

    // What every id holds: nothing, since only the userdata's own identity matters.
    private sealed class Content
    {
        public static readonly Content Instance = new();
    }
}
