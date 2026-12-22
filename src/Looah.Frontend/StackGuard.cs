using System.Runtime.CompilerServices;

namespace Looah.Frontend;

/// <summary>
/// Whether the thread has stack left for another level of the parser's or code generator's recursion. Nesting is
/// capped at PUC-Rio's syntax level, but the stack a level takes depends on the JIT tier and the host's thread, so a
/// small thread can run out first. The front end then rejects the chunk instead of crashing the host (D-067).
/// </summary>
internal static class StackGuard
{
    /// <summary>
    /// Levels taken without asking. .NET answers "no room" while 128 KB of stack remains on 64-bit, so asking at every
    /// level would reject even <c>return 1</c> on a thread that small. A few levels fit easily in that reserve.
    /// </summary>
    public const int UncheckedLevels = 16;

    public static bool HasRoom()
    {
#if NET
        return RuntimeHelpers.TryEnsureSufficientExecutionStack();
#else
        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            return true;
        }
        catch (InsufficientExecutionStackException)
        {
            return false;
        }
#endif
    }
}
