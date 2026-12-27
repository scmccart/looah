namespace Looah;

/// <summary>When a <see cref="LuaIlCompiler"/> compiles, and how much.</summary>
public sealed record LuaIlCompilerOptions
{
    /// <summary>
    /// About how many calls it takes until a function is compiled, 1,000 by default; 0 or 1 is at the first. A function
    /// longer than 100 instructions needs more, in proportion. Its loops count too: a call counts as
    /// <see cref="LoopThreshold"/> / <see cref="CallThreshold"/> iterations, rounded down and at least one. So more than
    /// <see cref="LoopThreshold"/> has no effect. Returning to the function from one it called can count as an iteration.
    /// </summary>
    public int CallThreshold { get; init; } = 1_000;

    /// <summary>
    /// The iterations of a function's loops, over all its calls, after which it is compiled, 10,000 by default. A loop that
    /// is running goes on in the compiled code. 0 compiles every function when it first runs.
    /// </summary>
    public int LoopThreshold { get; init; } = 10_000;

    /// <summary>
    /// Whether functions are compiled on the thread pool, one at a time per engine, while the interpreter goes on with
    /// them: the default. With false the engine's thread compiles, and waits up to some milliseconds for each function.
    /// </summary>
    public bool Background { get; init; } = true;

    /// <summary>
    /// The most compiled code one engine holds, in bytes, as looah estimates it: 32 MB by default, which is about 120,000
    /// instructions. Functions past it are interpreted, until the script has dropped enough compiled ones and .NET has
    /// collected them. <see cref="LuaEngineOptions.MaxMemory"/> doesn't count compiled code.
    /// </summary>
    public long MaxCodeSize { get; init; } = 32L << 20;

    /// <summary>
    /// For tests: whether an exception from compiling a function, a bug in looah, is thrown rather than kept in
    /// <see cref="LuaIlCompiler.Failure"/>. Not for <see cref="Background"/>, where it would end the process.
    /// </summary>
    internal bool ThrowOnFailure { get; init; }

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegative(CallThreshold, nameof(CallThreshold));
        ArgumentOutOfRangeException.ThrowIfNegative(LoopThreshold, nameof(LoopThreshold));
        ArgumentOutOfRangeException.ThrowIfNegative(MaxCodeSize, nameof(MaxCodeSize));
    }
}
