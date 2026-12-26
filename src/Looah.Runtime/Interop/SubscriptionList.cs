using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// The delegates that scripts added to the host's events, for as long as .NET has them: they count against the memory limit,
/// and come off their events when the engine is disposed (D-093).
/// </summary>
/// <remarks>
/// Weak handles on the delegate and the object, so that neither lives longer for being here. One that the host takes off
/// stays until .NET has collected it. It has a finalizer, for the handles, and so must not lead to its engine.
/// </remarks>
internal sealed class SubscriptionList
{
    private const int MinCapacity = 8;
    private const int SlotSize = 32;

    // Twice the references that RemoveAll may have .NET copy: 16,384 delegates on one object.
    private const long MaxCopied = 1L << 28;

    // The delegate, its place in the event's own list, which has up to twice as many as it needs, and two handles.
    private const int EntrySize = LuaHandler.DelegateSize + 16 + (2 * WeakStore.HandleSize);

    private Entry[] _entries = [];
    private int _used;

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
            IsStatic = source is null,
            Remove = remove,
            Key = Key(handler),
        };
        GC.KeepAlive(this);
    }

    /// <summary>
    /// Forgets the last one added that equals <paramref name="handler"/> on this event, which is the one .NET takes off. The
    /// rest stay in order, for that to hold the next time.
    /// </summary>
    /// <returns>
    /// How many there were. The search looks at each, and .NET copies those of the event, so a script that removes one pays
    /// for as many.
    /// </returns>
    public int Remove(object? source, Delegate handler, Action<object?, Delegate> remove)
    {
        var count = _used;
        var key = Key(handler);
        for (var i = count - 1; i >= 0; i--)
        {
            ref var e = ref _entries[i];
            if (e.Key == key && e.TryGet(out var known, out var on) && ReferenceEquals(on, source) && known.Equals(handler) && e.Remove == remove)
            {
                e.Dispose();
                _entries.AsSpan(i + 1, count - i - 1).CopyTo(_entries.AsSpan(i));
                _entries[--_used] = default;
                break;
            }
        }

        GC.KeepAlive(this);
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
    /// Takes the delegates off their events. .NET copies an event's list to take one off, so n of them cost n² / 2, which a
    /// script could make hours of. An object with too many for <see cref="MaxCopied"/> keeps them.
    /// </summary>
    /// <returns>The first exception of a host's accessor, or null.</returns>
    public Exception? RemoveAll()
    {
        Exception? first = null;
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

        // The accessors may run anything, so this reads the list anew each time, from the end, as entries only move down.
        for (var i = _used - 1; i >= 0; i--)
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

        Free();
        _entries = [];
        GC.KeepAlive(this);
        return first;
    }

    // Tells most delegates apart without following a handle.
    private static int Key(Delegate handler) => RuntimeHelpers.GetHashCode(handler.Target);

    private static long Bytes(int size) => size == 0 ? 0 : MemoryBudget.ArrayHeader + ((long)size * SlotSize);

    // Drops those whose delegate or object .NET has collected.
    private void Sweep()
    {
        var live = 0;
        for (var i = 0; i < _used; i++)
        {
            ref var e = ref _entries[i];
            if (e.TryGet(out _, out _))
            {
                _entries[live++] = e;
            }
            else
            {
                e.Dispose();
            }
        }

        Array.Clear(_entries, live, _used - live);
        _used = live;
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
        public WeakGCHandle<object> Source;
        public Action<object?, Delegate> Remove;
        public int Key;
        public bool IsStatic;

        /// <summary>The delegate and its object (null if static), or false if .NET has collected either.</summary>
        public readonly bool TryGet([NotNullWhen(true)] out Delegate? handler, out object? source)
        {
            source = null;
            return Handler.TryGetTarget(out handler) && (IsStatic || Source.TryGetTarget(out source));
        }

        public void Dispose()
        {
            Handler.Dispose();
            if (!IsStatic)
            {
                Source.Dispose();
            }
        }
    }
}
