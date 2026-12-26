using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// The delegates that scripts added to the host's events, for as long as .NET has them: they count against the memory limit,
/// and come off their events when the engine is disposed (D-093).
/// </summary>
/// <remarks>
/// <para>Weak handles on the delegate and the object, so that neither lives longer for being here. An entry goes only once .NET
/// has collected its delegate. Not when a script removes the function, as only the event knows which of several equal delegates
/// that takes off, if any; nor when the object is collected, as it may have passed the delegate on.</para>
/// <para>It has a finalizer, for the handles, and so must not lead to its engine.</para>
/// </remarks>
internal sealed class SubscriptionList
{
    private const int MinCapacity = 8;
    private const int SlotSize = 24;

    // Twice the references that RemoveAll may have .NET copy: 16,384 delegates on one object.
    private const long MaxCopied = 1L << 28;

    // What that allocates at most. .NET's lists can have twice the room they need.
    private const long MaxCopiedBytes = MaxCopied * 8;

    // The delegate, its place in the event's own list, which has up to twice as many as it needs, and two handles.
    private const int EntrySize = LuaHandler.DelegateSize + 16 + (2 * WeakStore.HandleSize);

    private Entry[] _entries = [];
    private int _used;

    // How many scripts removed since .NET last collected, which are likely still among the entries.
    private int _removed;
    private int _collections;

    ~SubscriptionList() => Free();

    /// <summary>The entries there is room for (tests).</summary>
    internal int Capacity => _entries.Length;

    public void Add(MemoryBudget memory, object? source, Delegate handler, Action<object?, Delegate> remove)
    {
        memory.Charge(EntrySize);
        if (_used == _entries.Length)
        {
            Sweep();
            if (_used * 2 >= _entries.Length)
            {
                // The charge may measure the engine, which sweeps too, or shrinks this.
                var size = Math.Max(MinCapacity, _entries.Length * 2);
                memory.Charge(Bytes(size) - Bytes(_entries.Length));
                Array.Resize(ref _entries, size);
            }
        }

        _entries[_used++] = new Entry
        {
            Handler = new WeakGCHandle<Delegate>(handler),
            Source = source is null ? default : new WeakGCHandle<object>(source),
            Remove = remove,
        };
        GC.KeepAlive(this);
    }

    /// <summary>
    /// Notes that a script removes a function, and gives the work that is: .NET searches and copies the event's list, which may
    /// have all there are.
    /// </summary>
    /// <remarks>
    /// Those removed since the last collection don't count, or a loop that adds and removes one would pay for its garbage. They
    /// may be on their events still, if the host didn't take them off, but not for long: each copy of a long list is garbage too.
    /// </remarks>
    public int CountRemoval()
    {
        var collections = GC.CollectionCount(0);
        if (collections != _collections)
        {
            _collections = collections;
            _removed = 0;
            Sweep();
        }

        var count = _used - _removed;
        if (count > 0)
        {
            _removed++;
        }

        return count;
    }

    /// <summary>Reports the delegates that .NET may still have. Their functions are <see cref="HandlerMap"/>'s to report.</summary>
    public void MeasureMemory(MemoryTrace trace)
    {
        trace.AddScan(_used);
        Sweep();
        var size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(_used * 2, MinCapacity));
        if (size <= _entries.Length / 4)
        {
            Array.Resize(ref _entries, size);
        }

        trace.AddWeaklyHeld(default, Bytes(_entries.Length) + ((long)_used * EntrySize));
    }

    /// <summary>
    /// Takes the delegates off their events, and forgets them. .NET copies an event's list to take one off, so n of them cost
    /// n² / 2, which a script could make hours of. An object with too many for <see cref="MaxCopied"/> keeps them. So do the
    /// rest if many objects turn out to share one long list, which only what .NET allocates tells.
    /// </summary>
    /// <returns>The first exception of a host's accessor, or null.</returns>
    public Exception? RemoveAll()
    {
        Exception? first = null;
        if (_used > 0)
        {
            var counts = CountBySource();
            var allocated = GC.GetAllocatedBytesForCurrentThread();

            // The accessors may run anything, so this reads the list anew each time.
            for (var i = _used - 1; i >= 0 && GC.GetAllocatedBytesForCurrentThread() - allocated <= MaxCopiedBytes; i--)
            {
                if (i >= _used || !_entries[i].TryGet(out var handler, out var source) || !counts.ContainsKey(source ?? _entries[i].Remove))
                {
                    continue;
                }

                try
                {
                    _entries[i].Remove(source, handler);
                }
                catch (Exception exception)
                {
                    first ??= exception;
                }
            }
        }

        Free();
        _entries = [];
        GC.SuppressFinalize(this);
        return first;
    }

    // How many each object has, or each static event, but for those with too many.
    private Dictionary<object, long> CountBySource()
    {
        var counts = new Dictionary<object, long>(ReferenceEqualityComparer.Instance);
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            if (e.TryGet(out _, out var source))
            {
                CollectionsMarshal.GetValueRefOrAddDefault(counts, source ?? e.Remove, out _)++;
            }
        }

        var left = MaxCopied;
        foreach (var (source, count) in counts)
        {
            if (count * count > left)
            {
                counts.Remove(source);
            }
            else
            {
                left -= count * count;
            }
        }

        return counts;
    }

    private static long Bytes(int size) => size == 0 ? 0 : MemoryBudget.ArrayHeader + ((long)size * SlotSize);

    // Drops those whose delegate .NET has collected.
    private void Sweep()
    {
        var live = 0;
        for (var i = 0; i < _used; i++)
        {
            ref var e = ref _entries[i];
            if (e.Handler.TryGetTarget(out _))
            {
                _entries[live++] = e;
            }
            else
            {
                e.Dispose();
            }
        }

        if (live < _used)
        {
            Array.Clear(_entries, live, _used - live);
            _used = live;
            _removed = 0;
        }

        GC.KeepAlive(this);
    }

    private void Free()
    {
        foreach (ref var e in _entries.AsSpan(0, _used))
        {
            e.Dispose();
        }

        _used = 0;
    }

    private struct Entry
    {
        public WeakGCHandle<Delegate> Handler;
        public WeakGCHandle<object> Source;   // not allocated for a static event
        public Action<object?, Delegate> Remove;

        /// <summary>The delegate and its object (null if static), or false if .NET has collected either.</summary>
        public readonly bool TryGet([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Delegate? handler, out object? source)
        {
            source = null;
            return Handler.TryGetTarget(out handler) && (!Source.IsAllocated || Source.TryGetTarget(out source));
        }

        public void Dispose()
        {
            Handler.Dispose();
            Source.Dispose();
        }
    }
}
