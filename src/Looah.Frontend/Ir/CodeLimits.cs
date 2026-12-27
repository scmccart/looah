namespace Looah.Frontend.Ir;

/// <summary>What bounds the code that a back end makes for one function, whichever it is.</summary>
internal static class CodeLimits
{
    /// <summary>
    /// How many instructions of a function have the fast path for a field or a global. The JIT keeps the first 1,024 locals
    /// in registers, its own among them, and every fast path adds some. With all 700 globals that fit in a function, its
    /// frame took 13 KB, which it clears at each call.
    /// </summary>
    public const int MaxInlineSites = 128;

    // The JIT makes unoptimized code of a method over one of its DEFAULT_MIN_OPTS_* limits (compiler.h). These are less by a
    // little, and tests of each back end check that what passes is optimized.

    /// <summary>The most bytes of IL.</summary>
    public const int MaxSize = 59_000;

    /// <summary>The most instructions of IL.</summary>
    public const int MaxInstructions = 19_500;

    /// <summary>The most basic blocks.</summary>
    public const int MaxBlocks = 1_950;

    /// <summary>The most uses of locals and arguments.</summary>
    public const int MaxReferences = 7_900;
}
