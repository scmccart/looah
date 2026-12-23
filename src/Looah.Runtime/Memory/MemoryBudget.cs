using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>How a budget learns that memory was released (spike of add-official-test-suite D5; only Trace ships).</summary>
internal enum MemoryStrategy
{
    /// <summary>Strategy 4: when the charges reach the limit, trace what the engine can reach and start again from that.</summary>
    Trace,

    /// <summary>Strategy 1: never, until the host calls <see cref="MemoryBudget.Reset"/>.</summary>
    Period,

    /// <summary>Strategy 2 as designed: after a collection, large objects that died are given back; small charges stay.</summary>
    Recount,

    /// <summary>Strategy 2, giving back every small charge made before the collection too.</summary>
    RecountForgettingSmall,
}

/// <summary>
/// An engine's memory budget: what its scripts allocate is charged here before it is allocated. When the charges reach
/// the limit, a <see cref="MemoryTrace"/> measures what the engine still reaches, and only if that is too much is the
/// allocation refused with "not enough memory".
/// </summary>
internal sealed class MemoryBudget
{
    // Sizes of what a script allocates, as CoreCLR on 64 bits lays them out (checked by the spike's probe).
    public const int TableSize = 80;
    public const int ClosureSize = 48;
    public const int UpvalueSize = 40;
    public const int ArrayHeader = 24;
    public const int ValueSize = 16;
    public const int StringSize = 32;
    public const int ThreadSize = 168;
    public const int MetaCacheSize = 32 + ArrayHeader + (ValueSize * MetaCache.Count);

    // A HostFunction, its delegate and a small closure object.
    public const int HostFunctionSize = 40 + 64 + 32;
    public const int UserdataSize = 40;

    private const int LargeObject = 4096;

    private readonly LuaEngine _engine;
    private readonly List<ILuaMemoryHolder> _holders = [];
    private MemoryTrace? _trace;

    public MemoryBudget(LuaEngine engine, long max, MemoryStrategy strategy)
    {
        _engine = engine;
        Max = max;
        Slack = max / 8;
        Remaining = engine.Options.MemoryProbeInterval is > 0 and var interval ? interval : max;
        Strategy = strategy;
    }

    /// <summary>What compiling may use: what is left, except when the spike measures by interval.</summary>
    public long CompileLimit => _engine.Options.MemoryProbeInterval > 0 ? long.MaxValue / 2 : Remaining;

    /// <summary>What may still be charged before the engine is measured again.</summary>
    public long Remaining;

    /// <summary>The limit.</summary>
    public long Max { get; }

    /// <summary>
    /// The least a measurement allows before the next one, so a script working near the limit isn't traced on every
    /// allocation. What the engine holds can pass the limit by this much before it is noticed.
    /// </summary>
    public long Slack { get; }

    public MemoryStrategy Strategy { get; }

    /// <summary>What .NET code in progress holds and no root shows, such as a syntax tree being built.</summary>
    public long InFlight;

    // Statistics, for the spike.
    public int Traces;
    public long LastLive;
    public long PeakLive;
    public long Visited;
    public int PeakSegments;

    /// <summary>Charges <paramref name="bytes"/>, about to be allocated.</summary>
    /// <exception cref="LuaException">"not enough memory".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Charge(long bytes)
    {
        if ((Remaining -= bytes) < 0)
        {
            Exhausted(bytes);
        }
    }

    /// <summary>The managed size of a string of <paramref name="length"/> bytes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long StringBytes(int length) => StringSize + ArrayHeader + (((long)length + 7) & ~7L);

    /// <summary>The managed size of an array of <paramref name="length"/> values; an empty one is shared.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long ValueArrayBytes(int length) => length == 0 ? 0 : ArrayHeader + ((long)length * ValueSize);

    public void AddHolder(ILuaMemoryHolder holder) => _holders.Add(holder);

    /// <summary>Measures what the engine holds now, and starts charging again from that.</summary>
    public long Measure()
    {
        var live = Trace() + InFlight;
        Traces++;
        LastLive = live;
        PeakLive = Math.Max(PeakLive, live);
        Remaining = live > Max ? 0 : Math.Max(Max - live, Slack);
        if (_engine.Options.MemoryProbeInterval is > 0 and var interval)
        {
            Remaining = Math.Min(Remaining, interval);
        }

        return live;
    }

    /// <summary>Measures if what is left may not cover <paramref name="need"/>, so a caller can use all there really is.</summary>
    public void MeasureIfShort(long need)
    {
        if (need > Remaining && Strategy == MemoryStrategy.Trace)
        {
            Measure();
        }
    }

    /// <summary>Strategy 1's reset.</summary>
    public void Reset() => Remaining = Max;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Exhausted(long bytes)
    {
        if (Strategy == MemoryStrategy.Trace)
        {
            var live = Measure();
            if (live + bytes > Max)
            {
                LuaThrow.NotEnoughMemory();
            }

            Remaining -= bytes;
            return;
        }

        Remaining += bytes;
        if (Strategy != MemoryStrategy.Period)
        {
            Recount();
        }

        if (Remaining < bytes)
        {
            LuaThrow.NotEnoughMemory();
        }

        Remaining -= bytes;
    }

    private long Trace()
    {
        var trace = _trace ??= new MemoryTrace();
        trace.Begin();
        _engine.MeasureRoots(trace);
        foreach (var holder in _holders)
        {
            holder.MeasureMemory(new LuaMemoryMeter(trace));
        }

        var total = trace.Finish() + _engine.MeasureIds(trace);
        Visited = trace.Visited;
        PeakSegments = Math.Max(PeakSegments, trace.PeakSegments);
        return total;
    }

    // ---- Strategy 2 ----

    private readonly List<(WeakReference Object, long Bytes)> _large = [];
    private long _largeCharged;
    private int _collections;

    /// <summary>Strategy 2: remembers a large object, so a recount can tell whether it died.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Track(object o, long bytes)
    {
        if (Strategy >= MemoryStrategy.Recount && bytes >= LargeObject)
        {
            _large.Add((new WeakReference(o), bytes));
            _largeCharged += bytes;
        }
    }

    private void Recount()
    {
        var collections = GC.CollectionCount(2);
        if (collections == _collections)
        {
            return;   // nothing was released that we could know of
        }

        _collections = collections;
        Traces++;
        var used = Max - Remaining;
        var small = used - _largeCharged;
        long live = 0;
        _large.RemoveAll(e => !e.Object.IsAlive);
        foreach (var (_, size) in _large)
        {
            live += size;
        }

        _largeCharged = live;
        Remaining = Max - live - (Strategy == MemoryStrategy.Recount ? small : 0);
    }
}
