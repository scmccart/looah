using System.Runtime.CompilerServices;

namespace Looah.Frontend;

/// <summary>
/// Whether the thread has stack left for another level of the parser's or code generator's recursion. Nesting is
/// capped at PUC-Rio's syntax level, but the stack a level takes depends on the JIT tier and the host's thread, so a
/// small thread can run out first. The front end then rejects the chunk instead of crashing the host (D-067).
/// </summary>
internal static class StackGuard
{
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
