using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// Notices that a userdata with a <c>__gc</c> is garbage (add-userdata-finalizers, D-097). The userdata refers to it and it
/// refers back, so .NET finds both dead in the same collection. Its finalizer then puts it in the engine's
/// <see cref="FinalizerQueue"/>, which brings the userdata back until the engine's thread has run the handler.
/// </summary>
/// <remarks>
/// A second finalization says that the userdata has died for good. Weak keys that are userdata have handles that still give
/// one that is dead, and by then what it leads to may be freed: a traversal must not give it to a script
/// (<see cref="WeakStore"/>).
/// </remarks>
[SuppressMessage("Design", "CA1063", Justification = "Nothing to dispose: the finalizer is the point.")]
internal sealed class LuaFinalizer(LuaUserdata userdata, FinalizerQueue queue, long order)
{
    private volatile bool _done, _gone;

    /// <summary>The userdata.</summary>
    public LuaUserdata Userdata { get; } = userdata;

    /// <summary>The place of the userdata in the order in which the engine's were made.</summary>
    public long Order { get; } = order;

    /// <summary>The one pushed before this. Written before the push, and only read after it.</summary>
    public LuaFinalizer? Next { get; set; }

    /// <summary>
    /// Whether the userdata has died for good: after its handler had its turn, or with none to run. (Something else that was
    /// brought back may still lead to one that had none. It then works, but a traversal of weak keys leaves it out.)
    /// </summary>
    public bool IsGone => _gone;

    /// <summary>The engine's thread is about to run the handler, or found none. Call it once.</summary>
    public void Finish(bool hasHandler)
    {
        if (!hasHandler)
        {
            _gone = true;
            return;
        }

        _done = true;
        GC.ReRegisterForFinalize(this);
    }

    ~LuaFinalizer()
    {
        if (_done)
        {
            _gone = true;
            queue.CountFinalized();
        }
        else
        {
            queue.Push(this);
        }
    }
}

/// <summary>
/// The userdata of an engine whose <c>__gc</c> is to run. .NET's finalizer thread pushes, and the engine's thread takes. It
/// doesn't lead to the engine, except through the userdata.
/// </summary>
internal sealed class FinalizerQueue
{
    // A list this long is given back once it is empty (engine R4).
    private const int KeptCapacity = 1024;

    private static readonly Comparer<LuaFinalizer> NewestFirst = Comparer<LuaFinalizer>.Create(static (a, b) => b.Order.CompareTo(a.Order));

    // The last one pushed, which leads to those before it.
    private volatile LuaFinalizer? _pushed;
    private volatile int _finalized;

    // What the engine's thread has taken and not yet run: from _next on.
    private readonly List<LuaFinalizer> _taken = [];
    private int _next;
    private long _uncounted = long.MaxValue;   // the bytes that don't count, once measured
    private long _order;

    /// <summary>
    /// Changes with each finalizer of a <see cref="LuaFinalizer"/> that has run, so a <see cref="WeakStore"/> can tell
    /// whether something may have brought it back.
    /// </summary>
    public int Finalized => _finalized;

    /// <summary>Whether any wait.</summary>
    public bool HasWaiting => _next < _taken.Count || _pushed is not null;

    /// <summary>Makes the sentinel of <paramref name="userdata"/>, which must hold it.</summary>
    public LuaFinalizer Add(LuaUserdata userdata) => new(userdata, this, ++_order);

    /// <summary>Counts a finalizer that has run. Only .NET's finalizer thread calls it, so there is one writer.</summary>
    public void CountFinalized() => _finalized++;

    /// <summary>Called by the finalizer of <paramref name="finalizer"/>.</summary>
    public void Push(LuaFinalizer finalizer)
    {
        CountFinalized();
        LuaFinalizer? last;
        do
        {
            last = _pushed;
            finalizer.Next = last;
        }
#pragma warning disable CS0420 // Interlocked is as strong as volatile
        while (Interlocked.CompareExchange(ref _pushed, finalizer, last) != last);
#pragma warning restore CS0420
    }

    /// <summary>
    /// Takes what has been pushed, to run after what was taken before, the newest first. Those pushed later wait for the
    /// next call, so handlers that make more can't keep a pass going.
    /// </summary>
    public void Take()
    {
        if (_next == _taken.Count)
        {
            // Not if an error left some: a script could add to those before each error.
            _uncounted = long.MaxValue;
        }

        if (_next * 2 >= _taken.Count)
        {
            _taken.RemoveRange(0, _next);
            _next = 0;
        }

#pragma warning disable CS0420
        var pushed = Interlocked.Exchange(ref _pushed, null);
#pragma warning restore CS0420
        var start = _taken.Count;
        while (pushed is not null)
        {
            _taken.Add(pushed);
            var next = pushed.Next;
            pushed.Next = null;
            pushed = next;
        }

        _taken.Sort(start, _taken.Count - start, NewestFirst);
    }

    /// <summary>The next one to run, or null at the end of what was taken.</summary>
    public LuaFinalizer? Next()
    {
        if (_next < _taken.Count)
        {
            var next = _taken[_next];
            _taken[_next++] = null!;
            return next;
        }

        _taken.Clear();
        _next = 0;
        _uncounted = long.MaxValue;
        if (_taken.Capacity > KeptCapacity)
        {
            _taken.Capacity = 0;
        }

        return null;
    }

    // What waits was garbage when .NET found it, and other garbage doesn't count: a script would be refused memory because
    // of it. But until its turn a script can add to it, in a handler, through weak keys, or through a metatable it has kept,
    // and could keep anything there. So what waits counts for its growth since the first measurement after the last pass, or
    // of this one. What is pushed during a pass counts in full, as nothing takes it before the end, and the handlers may
    // have made it.
    //
    // More garbage that .NET finds before the next pass looks like growth too. A measurement asks for a pass, so that takes a
    // script that makes no .NET call between two of them.

    /// <summary>Marks what was taken and has not run.</summary>
    public void MarkTaken(MemoryTrace trace)
    {
        foreach (var finalizer in CollectionsMarshal.AsSpan(_taken)[_next..])
        {
            trace.Mark(new LuaValue(finalizer.Userdata));
        }
    }

    /// <summary>What counts of the <paramref name="bytes"/> that only what waits, and wasn't pushed by a pass, leads to.</summary>
    public long CountGrowth(long bytes)
    {
        _uncounted = Math.Min(_uncounted, bytes);
        return bytes - _uncounted + (_taken.Capacity * 8L);
    }

    /// <summary>Marks what was pushed and not taken.</summary>
    public void MarkPushed(MemoryTrace trace)
    {
        for (var pushed = _pushed; pushed is not null; pushed = pushed.Next)
        {
            trace.Mark(new LuaValue(pushed.Userdata));
        }
    }
}
