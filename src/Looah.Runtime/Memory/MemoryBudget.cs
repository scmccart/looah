using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// An engine's memory budget (engine R4, D-080): what its scripts allocate is charged here before it is allocated. .NET
/// doesn't say when an object is freed, so when the charges reach the limit a <see cref="MemoryTrace"/> measures what
/// the engine still reaches, and the charges start again from that. Only if that is too much is the allocation refused,
/// with "not enough memory".
/// </summary>
/// <remarks>
/// <para>A refusal depends on what the engine's scripts did and never on .NET's collector, so a replay fails at the same
/// instruction. Weak tables are the exception. How many of their entries are dead when they grow is the collector's doing,
/// and a weak key's value is held, and counted, until the key has been collected (D-081). So before a refusal that such
/// values could prevent, the budget has .NET collect (<see cref="TryCollect"/>). So are bound objects, whose
/// <see cref="IdentityMap"/> has dead entries in the same way, and what scripts gave to the host (<see cref="HostGrowth"/>,
/// <see cref="HostKept"/>).</para>
/// <para>Only what a running script allocates is refused. What the host makes between calls counts, and brings the next
/// measurement nearer, but it always succeeds: a host can then clear a global after a script filled the budget.</para>
/// </remarks>
internal sealed class MemoryBudget
{
    // Sizes on 64-bit CoreCLR and NativeAOT. MemoryLayoutTests and the AOT harness compare them with what is allocated.
    public const int TableSize = 80;
    public const int ClosureSize = 40;
    public const int UpvalueSize = 48;
    public const int ArrayHeader = 24;
    public const int ValueSize = 16;
    public const int StringSize = 32;
    public const int ThreadSize = 192;
    public const int MetaCacheSize = 48;
    public const int UserdataSize = 48;

    /// <summary>A <see cref="LuaFinalizer"/>, and its place in .NET's list of objects with a finalizer.</summary>
    public const int FinalizerSize = FinalizerObjectSize + 8;

    public const int FinalizerObjectSize = 56;

    /// <summary>A weak table's store as it is made, with its first 4 slots.</summary>
    public const int WeakStoreSize = 384;
    public const int ShapeSize = ShapeObjectSize + ShapeTransitionSize;
    public const int ShapeObjectSize = 72;

    // An entry and a weak reference in the parent's TransitionMap.
    private const int ShapeTransitionSize = 100;

    /// <summary>
    /// A .NET function: its object, its delegate (64 bytes under the JIT, 48 under NativeAOT), and 32 bytes for what the
    /// delegate captured.
    /// </summary>
    public const int HostFunctionSize = HostFunctionObjectSize + 64 + 32;

    public const int HostFunctionObjectSize = 40;

    /// <summary>What a .NET exception a script caught is taken to be, with its stack trace.</summary>
    public const int HostErrorSize = 1024;

    private readonly LuaEngine _engine;
    private readonly List<ILuaMemoryHolder> _holders = [];
    // Refusals that count as much as the charges after which .NET may be made to collect everything again.
    private const int RefusalsBetweenCollections = 16;

    private readonly long _slack;
    private readonly long _betweenCollections;   // what is charged at least between two full collections
    private MemoryTrace? _trace;
    private long _granted;             // Remaining after the last measurement
    private long _sinceCollection;     // charged since the last full collection, up to the last measurement
    private long _sinceLook;           // the same since the last look at what waits (ShouldLook)
    private int _lookedAt;             // the full collections there had been then

    /// <summary>Creates a budget of <paramref name="max"/> bytes.</summary>
    public MemoryBudget(LuaEngine engine, long max)
    {
        _engine = engine;
        Max = max;
        _slack = max / SlackDivisor;
        Remaining = _granted = max;
        _sinceCollection = _betweenCollections = _slack / 2;
        WeakSweeper = new WeakSweeper { Memory = this };
    }

    /// <summary>The sweeper of the engine's weak tables; here because every table of an engine has its budget.</summary>
    public WeakSweeper WeakSweeper { get; }

    /// <summary>The engine's userdata whose <c>__gc</c> is to run; here as <see cref="WeakSweeper"/> is.</summary>
    public FinalizerQueue Finalizers { get; } = new();

    /// <summary>
    /// Has the <c>__gc</c> of <paramref name="userdata"/>, which has no <see cref="LuaUserdata.Finalizer"/>, run once it is
    /// garbage. If others wait already, theirs run soon: so a script that makes many doesn't let the queue grow.
    /// </summary>
    /// <exception cref="LuaException">"not enough memory".</exception>
    public void AddFinalizer(LuaUserdata userdata)
    {
        Charge(FinalizerSize);
        userdata.Finalizer = Finalizers.Add(userdata);
        _engine.RequestFinalizers();
    }

    /// <summary>
    /// After a measurement at least 1/8 of the limit may be charged before the next, so that a script working near the
    /// limit isn't traced at every allocation: a trace costs in proportion to the limit at most, and so does what is
    /// allocated between two. The engine can pass its limit by as much before that is noticed. (A quarter would halve
    /// the tracing near the limit and double the excess: the limit is what a host asked for.)
    /// </summary>
    public const int SlackDivisor = 8;

    /// <summary>The limit, in bytes.</summary>
    public long Max { get; }

    /// <summary>What may still be charged before the engine is measured again.</summary>
    public long Remaining { get; private set; }

    /// <summary>What .NET code in progress holds that no root shows, such as a syntax tree being built.</summary>
    public long InFlight { get; private set; }

    /// <summary>
    /// The table a change of <c>__mode</c> is copying another's entries to, or null. No root shows it yet. One at a time,
    /// since the copy runs no Lua.
    /// </summary>
    public LuaTable? Building { get; set; }

    /// <summary>Measurements made, for tests.</summary>
    public int Measurements { get; private set; }

    /// <summary>Full collections forced, for tests.</summary>
    public int Collections { get; private set; }

    /// <summary>Charges <paramref name="bytes"/>, about to be allocated. Call it before changing anything: it may throw.</summary>
    /// <exception cref="LuaException">"not enough memory".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Charge(long bytes)
    {
        if ((Remaining -= bytes) < 0)
        {
            Exhausted(bytes);
        }
    }

    /// <summary>As <see cref="Charge"/>, returning false rather than raising.</summary>
    public bool TryCharge(long bytes) => TryCharge(bytes, bytes);

    /// <summary>
    /// As <see cref="TryCharge(long)"/>, for a caller that would need only <paramref name="least"/> if .NET collected
    /// something first: so it is worth collecting even if <paramref name="bytes"/> can't fit.
    /// </summary>
    public bool TryCharge(long bytes, long least) => (Remaining -= bytes) >= 0 || TryMakeRoom(bytes, least);

    /// <summary>Charges what is allocated whatever is left: bounded by something else, or garbage already.</summary>
    public void ChargeAlways(long bytes) => Remaining = Math.Max(0, Remaining - bytes);

    /// <summary>
    /// Charges what .NET code in progress is about to hold and counts it in <see cref="InFlight"/>, until
    /// <see cref="Release"/>. Returns false, having done neither, if it doesn't fit.
    /// </summary>
    public bool TryHold(long bytes)
    {
        if (!TryCharge(bytes))
        {
            return false;
        }

        Show(bytes);
        return true;
    }

    /// <summary>As <see cref="TryHold"/>, for what someone else has allocated: it isn't charged.</summary>
    public void Show(long bytes) => InFlight += bytes;

    /// <summary>Takes back what <see cref="TryHold"/> or <see cref="Show"/> added.</summary>
    public void Release(long bytes) => InFlight -= bytes;

    /// <summary>The managed size of a .NET string of <paramref name="length"/> characters, about.</summary>
    public static long TextBytes(int length) => ArrayHeader + (2L * length);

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
        _sinceCollection += _granted - Remaining;
        _sinceLook += _granted - Remaining;
        WeakSweeper.SweepAll();   // or the values of keys already collected would count
        var released = WeakSweeper.TakeReleased();   // before the trace, which must see all that may lead to one of them
        var trace = _trace ??= new MemoryTrace();
        trace.Begin();
        _engine.MeasureRoots(trace);
        trace.Mark(Building);
        foreach (var holder in _holders)
        {
            holder.MeasureMemory(new LuaMemoryMeter(trace));
        }

        var live = trace.Finish(Finalizers) + _engine.MeasureIds(trace) + InFlight;
        WeakSweeper.EndRelease(released);
        _engine.RequestFinalizers();   // so what doesn't count goes soon, before a script can add to it
        Measurements++;
        Remaining = _granted = live > Max ? 0 : Math.Max(Max - live, _slack);
        if (_engine.IsRunning)
        {
            // The script made this happen, so its instruction budget pays (LuaThread.CountSteps).
            _engine.Current.CountSteps(trace.Steps);
        }

        return live;
    }

    // A handler can move what its userdata leads to on to another and drop that, or a script can, through weak keys. The
    // data then lives for ever, but is garbage or waits at each measurement. It takes a full collection to find what has
    // been moved, and an allocation to add to it. So there is a look at it before the first pass after both a full
    // collection and charges of half the limit: LuaEngine.RunFinalizers has .NET find all garbage, and measures what waits.
    // If that is much, it does the same after the pass. What waits then was there to be moved, as other garbage has gone.

    /// <summary>Whether it is time to look for data that is moved from one dead userdata to the next.</summary>
    public bool ShouldLook => _sinceLook + _granted - Remaining >= Max / 2 && GC.CollectionCount(2) != _lookedAt;

    /// <summary>The first look, once .NET has found all garbage. Returns whether what waits is much.</summary>
    public bool LookAtWaiting()
    {
        Finalizers.Recount();
        Measure();
        Looked();
        return Finalizers.Waiting > _slack;
    }

    /// <summary>The second look, after a pass and another collection. Returns whether what waits must go.</summary>
    public bool WaitingIsTooMuch()
    {
        Finalizers.CountAll();
        var live = Measure();
        Looked();
        var tooMuch = live > Max && Finalizers.Waiting > _slack;
        Finalizers.StartCount();   // or garbage that .NET finds before the next pass would count
        return tooMuch;
    }

    private void Looked()
    {
        _sinceLook = 0;
        _lookedAt = GC.CollectionCount(2);
    }

    /// <summary>Measures if what is left may not cover <paramref name="need"/>, so a caller can use all there really is.</summary>
    public void MeasureIfShort(long need)
    {
        if (need > Remaining && Measure() + need > Max)
        {
            if (!_engine.IsRunning)
            {
                AllowFullCollection();   // the host asks, not a script
            }

            TryCollect(need, need);
        }
    }

    /// <summary>Lets the next refusal have .NET collect everything, however little was charged since it last did.</summary>
    public void AllowFullCollection() => _sinceCollection = Math.Max(_sinceCollection, _betweenCollections);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Exhausted(long bytes)
    {
        if (!TryMakeRoom(bytes, bytes))
        {
            LuaThrow.NotEnoughMemory();
        }
    }

    // The charge of bytes has made Remaining negative.
    private bool TryMakeRoom(long bytes, long least)
    {
        if (!_engine.IsRunning)
        {
            Remaining = 0;
            return true;
        }

        Remaining += bytes;   // not charged unless it fits
        if (Measure() + bytes > Max && !TryCollect(bytes, least))
        {
            // A script that goes on after a refusal may have made garbage since, but charges nothing if all is refused.
            _sinceCollection += _betweenCollections / RefusalsBetweenCollections;
            return false;
        }

        Remaining -= bytes;
        return true;
    }

    // Has .NET collect, if that could make room for least: only what is weakly held can go, since the measurement just made
    // counts nothing else that is garbage. Returns whether bytes fits then. None if the host lets scripts cause none.
    //
    // A quick collection of what is young comes first: a script that passes a new table to the host at each call leaves
    // little else (D-090). There is one for each measurement at most, which the script's instruction budget pays for. A
    // full one takes in the whole process, so there is at most one per half a slack charged, or per 16 refusals. Not per
    // slack: that much is granted at least after each measurement, but what is left of it when a charge doesn't fit
    // isn't charged.
    //
    // Safe wherever a charge is, as any allocation there could make .NET collect: nothing is cleared to help it, so
    // a value held only by a local variable or a dead stack slot stays. Finalizers aren't waited for: they may be a host's.
    //
    // But they are if what waits for its __gc has grown, before this or by a collection made here. That may be garbage which
    // .NET found only now, so once in a pass, and once until the next, it is measured afresh with all garbage found. What it
    // grows by from then on was the script's. Whatever was charged since the last collection: a script could ask for as many
    // with collectgarbage.
    private bool TryCollect(long bytes, long least)
    {
        if (!_engine.Options.AllowCollect)
        {
            return false;
        }

        if (!Finalizers.MayRecount)
        {
            if (_trace!.WithoutWeakKeys + InFlight + least > Max)
            {
                return false;
            }

            GC.Collect(1);
            if (Measure() + bytes <= Max)
            {
                return true;
            }
        }

        if (!Finalizers.MayRecount)
        {
            if (_sinceCollection < _betweenCollections)
            {
                return false;
            }

            CountCollection();
            GC.Collect();
            if (Measure() + bytes <= Max)
            {
                return true;
            }

            if (!Finalizers.MayRecount)
            {
                return false;
            }
        }

        CountCollection();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Finalizers.Recount();
        return Measure() + bytes <= Max;
    }

    // As two more measurements: what the engine holds, and not how long the process's heap took.
    private void CountCollection()
    {
        _sinceCollection = 0;
        Collections++;
        if (_engine.IsRunning)
        {
            _engine.Current.CountSteps(2 * _trace!.Steps);
        }
    }
}
