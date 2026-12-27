namespace Looah;

/// <summary>
/// The limits and modes of a <see cref="LuaEngine"/>. Limits bound what a script can make the engine grow, so an
/// untrusted script fails with a Lua error instead of exhausting the host (engine R4, D-024). Scripts can't change them.
/// </summary>
public sealed record LuaEngineOptions
{
    /// <summary>The most Lua and .NET frames active on a thread at once; one more raises "stack overflow".</summary>
    public int MaxCallDepth { get; init; } = 200_000;

    /// <summary>The most value slots a thread's stack holds; one more raises "stack overflow".</summary>
    public int MaxStackSlots { get; init; } = 16 * 1024 * 1024;

    /// <summary>
    /// The deepest nesting of .NET-to-Lua re-entries (a .NET function calling Lua, a metamethod called from .NET);
    /// one more raises "C stack overflow". Lua-to-Lua calls don't count (engine R3).
    /// </summary>
    public int MaxNesting { get; init; } = 200;

    /// <summary>The longest string a script can make, in bytes; a longer one raises "string length overflow".</summary>
    public int MaxStringLength { get; init; } = StringCache.DefaultMaxLength;

    /// <summary>
    /// The most memory, in bytes, the engine's scripts can make it hold: tables, strings, functions, coroutines, loaded
    /// code and the libraries' buffers. An allocation that would pass it raises "not enough memory". At least 1 MB; 256
    /// MB by default. There is no way to turn it off, but a value of any size is accepted.
    /// </summary>
    /// <remarks>
    /// Only what scripts can still reach counts, so they may allocate and drop any amount. The engine can hold up to an
    /// eighth more before it notices, and what was dropped stays in the process until .NET collects it, on top of this:
    /// a host that needs a bound on the process sets the collector's heap limit as well (docs/embedding.md). What a weak
    /// table holds for a dead key counts until .NET has collected the key, and what scripts gave to the host's objects until
    /// it has collected that. So the engine makes it collect before a refusal that this could prevent, if
    /// <see cref="AllowCollect"/> is on.
    /// </remarks>
    public long MaxMemory { get; init; } = 256L << 20;

    /// <summary>
    /// Whether each entry into the engine checks that no other .NET thread is inside it, throwing
    /// <see cref="InvalidOperationException"/> if one is. Engines aren't thread-safe; this finds misuse in testing.
    /// </summary>
    public bool CheckedMode { get; init; }

    /// <summary>Where <c>print</c> writes. Null, the default, discards the text: nothing reaches the console unasked.</summary>
    public ILuaOutput? Output { get; init; }

    /// <summary>
    /// Whether <c>collectgarbage("collect")</c> and <c>("step")</c> run a full, blocking .NET collection. With false,
    /// they only clear dead stack slots, so a script can't stall the host with collections (add-base-library D5). Nor does
    /// the engine then make .NET collect before it refuses a script memory (<see cref="MaxMemory"/>).
    /// </summary>
    public bool AllowCollect { get; init; } = true;

    /// <summary>
    /// The most matching steps one call of <c>string.find</c>, <c>match</c> or <c>gsub</c>, or one step of a
    /// <c>gmatch</c> iterator, may take; one more raises "pattern too complex". A step is one pattern item tried at one
    /// position of the subject. Bounds a pattern that backtracks exponentially, which no hook could interrupt.
    /// </summary>
    public long MaxPatternSteps { get; init; } = 100_000_000;

    /// <summary>
    /// The most entries one conversion of a script's table to a .NET object or collection may read, with all that is nested
    /// in it; one more raises "table too large to convert". Long strings count as several. Bounds a small table that has
    /// its parts many times over, which would convert to an enormous object, and no hook could interrupt that.
    /// </summary>
    public long MaxConvertedEntries { get; init; } = 10_000_000;

    /// <summary>
    /// The seed of <see cref="LuaEngine.Random"/>, which <c>math.random</c> draws from until a script calls
    /// <c>math.randomseed</c>. The default, 0, gives the sequence LuaJIT 2.1 starts with, which is also that of
    /// <c>math.randomseed(0)</c>. The engine never seeds from a clock or entropy, so a run repeats for a given seed.
    /// </summary>
    /// <remarks>Must be finite.</remarks>
    public double RandomSeed { get; init; }

    /// <summary>
    /// Gets the Lua error of a function that .NET called through a delegate, such as a handler of an event; the delegate
    /// then returns the default of its type. With null, the default, the exception goes to the code that called the
    /// delegate, and an event's later handlers aren't called.
    /// </summary>
    /// <remarks>An error in a handler that another handler of the engine caused to be called is the outer one's error too.</remarks>
    public Action<LuaException>? HandlerError { get; init; }

    /// <summary>
    /// Compiles hot functions while they run, or null, the default, to interpret everything. The package
    /// <c>Looah.IlTier</c> has one, which needs dynamic code (docs/embedding.md). It changes how fast scripts run and
    /// nothing else. It works under an instruction budget too, but a thread whose hook has line, call or return events is
    /// interpreted.
    /// </summary>
    public LuaRuntimeCompiler? Compiler { get; init; }

    internal void Validate()
    {
        if (!double.IsFinite(RandomSeed))
        {
            throw new ArgumentOutOfRangeException(nameof(RandomSeed), RandomSeed, "The random seed must be a finite number.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MaxMemory, 1 << 20, nameof(MaxMemory));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPatternSteps, nameof(MaxPatternSteps));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConvertedEntries, nameof(MaxConvertedEntries));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxCallDepth, 16, nameof(MaxCallDepth));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxStackSlots, 1024, nameof(MaxStackSlots));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxNesting, 4, nameof(MaxNesting));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxStringLength, 64, nameof(MaxStringLength));

        // Upper bounds keep the growth arithmetic (doubling, the handler reserve) clear of int overflow.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxCallDepth, 1 << 24, nameof(MaxCallDepth));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxStackSlots, 1 << 28, nameof(MaxStackSlots));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxNesting, 1 << 16, nameof(MaxNesting));
    }
}
