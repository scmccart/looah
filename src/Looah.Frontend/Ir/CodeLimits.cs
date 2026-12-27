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
}
