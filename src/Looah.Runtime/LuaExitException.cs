namespace Looah;

/// <summary>
/// A script asked to end with <see cref="Code"/>, through a process port that left the decision to the host:
/// <c>os.exit</c> throws it when the port's <c>Exit</c> returns. Or the host stopped the script: its own functions and
/// hooks may throw one, and a <see cref="LuaTimeLimitException"/> is one.
/// </summary>
/// <remarks>
/// Not a <see cref="LuaException"/>: no <c>pcall</c>, <c>xpcall</c>, <see cref="LuaEngine.TryCall"/> or coroutine
/// catches it, so a script can't ignore its own exit. It unwinds to the host's call, as an out-of-memory fault does,
/// and the engine stays usable.
/// </remarks>
// D-061.
public class LuaExitException : Exception
{
    private protected LuaExitException(string message)
        : base(message)
    {
        Code = 1;
    }

    /// <summary>An exit with <paramref name="code"/>, asking the host to close the engine if <paramref name="close"/>.</summary>
    public LuaExitException(int code, bool close = false)
        : base($"The script exited with code {code}.")
    {
        Code = code;
        Close = close;
    }

    /// <summary>The code the script passed to <c>os.exit</c>, or 1 for a <see cref="LuaTimeLimitException"/>.</summary>
    public int Code { get; }

    /// <summary>
    /// Whether the script asked for the state to be closed (LuaJIT 2.1's <c>os.exit(code, true)</c>).
    /// The library never disposes the engine itself: a host that honours it disposes
    /// the <see cref="LuaEngine"/> once the exception reaches it.
    /// </summary>
    public bool Close { get; }
}
