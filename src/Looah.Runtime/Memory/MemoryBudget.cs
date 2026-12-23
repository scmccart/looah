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
/// instruction. Weak tables are the exception: how many of their entries are dead when they grow is the collector's
/// doing.</para>
/// <para>Only what a running script allocates is refused. What the host makes between calls counts, and brings the next
/// measurement nearer, but it always succeeds: a host can then clear a global after a script filled the budget.</para>
/// </remarks>
internal sealed class MemoryBudget
{
    // Sizes on 64-bit CoreCLR and NativeAOT. MemoryLayoutTests and the AOT harness compare them with what is allocated.
    public const int TableSize = 80;
    public const int ClosureSize = 48;
    public const int UpvalueSize = 40;
    public const int ArrayHeader = 24;
    public const int ValueSize = 16;
    public const int StringSize = 32;
    public const int ThreadSize = 176;
    public const int MetaCacheSize = 40;
    public const int UserdataSize = 40;

    /// <summary>A weak table's store as it is made, with its first 8 entries.</summary>
    public const int WeakStoreSize = 576;
    public const int ShapeSize = ShapeObjectSize + ShapeTransitionSize;
    public const int ShapeObjectSize = 72;

    // A dictionary entry and a weak reference in the shape's parent.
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
    private readonly long _slack;
    private MemoryTrace? _trace;

    /// <summary>Creates a budget of <paramref name="max"/> bytes.</summary>
    public MemoryBudget(LuaEngine engine, long max)
    {
        _engine = engine;
        Max = max;
        _slack = max / SlackDivisor;
        Remaining = max;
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
    public long InFlight { get; set; }

    /// <summary>Measurements made, for tests.</summary>
    public int Measurements { get; private set; }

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
    public bool TryCharge(long bytes) => (Remaining -= bytes) >= 0 || TryMakeRoom(bytes);

    /// <summary>Charges what is allocated whatever is left: bounded by something else, or garbage already.</summary>
    public void ChargeAlways(long bytes) => Remaining = Math.Max(0, Remaining - bytes);

    /// <summary>The managed size of a string of <paramref name="length"/> bytes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long StringBytes(int length) => StringSize + ArrayHeader + (((long)length + 7) & ~7L);

    /// <summary>The managed size of an array of <paramref name="length"/> values; an empty one is shared.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long ValueArrayBytes(int length) => length == 0 ? 0 : ArrayHeader + ((long)length * ValueSize);

    public void AddHolder(ILuaMemoryHolder holder) => _holders.Add(holder);

    /// <summary>
    /// Runs <paramref name="change"/> without charging, for a change its caller charged as a whole, which mustn't be
    /// refused half-way.
    /// </summary>
    public void Uncharged<T>(T state, Action<T> change)
    {
        var remaining = Remaining;
        Remaining = long.MaxValue;
        try
        {
            change(state);
        }
        finally
        {
            Remaining = remaining;
        }
    }

    /// <summary>Measures what the engine holds now, and starts charging again from that.</summary>
    public long Measure()
    {
        var trace = _trace ??= new MemoryTrace();
        trace.Begin();
        _engine.MeasureRoots(trace);
        foreach (var holder in _holders)
        {
            holder.MeasureMemory(new LuaMemoryMeter(trace));
        }

        var live = trace.Finish() + _engine.MeasureIds(trace) + InFlight;
        Measurements++;
        Remaining = live > Max ? 0 : Math.Max(Max - live, _slack);
        if (_engine.IsRunning)
        {
            // The script made this happen, so its instruction budget pays (LuaThread.CountSteps).
            _engine.Current.CountSteps(trace.Steps);
        }

        return live;
    }

    /// <summary>Measures if what is left may not cover <paramref name="need"/>, so a caller can use all there really is.</summary>
    public void MeasureIfShort(long need)
    {
        if (need > Remaining)
        {
            Measure();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Exhausted(long bytes)
    {
        if (!TryMakeRoom(bytes))
        {
            LuaThrow.NotEnoughMemory();
        }
    }

    // The charge of bytes has made Remaining negative.
    private bool TryMakeRoom(long bytes)
    {
        if (!_engine.IsRunning)
        {
            Remaining = 0;
            return true;
        }

        if (Measure() + bytes > Max)
        {
            return false;
        }

        Remaining -= bytes;
        return true;
    }
}
