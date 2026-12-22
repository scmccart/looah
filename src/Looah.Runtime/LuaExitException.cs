namespace Looah;

/// <summary>
/// A script asked to end with <see cref="Code"/>, through a process port that left the decision to the host
/// (add-host-libraries D7): <c>os.exit</c> throws it when the port's <c>Exit</c> returns.
/// </summary>
/// <remarks>
/// Not a <see cref="LuaException"/>: no <c>pcall</c>, <c>xpcall</c>, <see cref="LuaEngine.TryCall"/> or coroutine
/// catches it, so a script can't ignore its own exit. It unwinds to the host's call, as an out-of-memory fault does
/// (D-061), and the engine stays usable.
/// </remarks>
public sealed class LuaExitException : Exception
{
    /// <summary>An exit with <paramref name="code"/>.</summary>
    public LuaExitException(int code)
        : base($"The script exited with code {code}.") => Code = code;

    /// <summary>The code the script passed to <c>os.exit</c>.</summary>
    public int Code { get; }
}
