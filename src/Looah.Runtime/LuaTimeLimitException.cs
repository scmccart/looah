using System.Globalization;

namespace Looah;

/// <summary>A script was stopped because it ran for longer than <see cref="LuaEngineOptions.TimeLimit"/>.</summary>
/// <remarks>
/// Like the <see cref="LuaExitException"/> it is, no script can catch it. It unwinds to the host's call, and the engine
/// stays usable.
/// </remarks>
public sealed class LuaTimeLimitException : LuaExitException
{
    /// <summary>The error of a script that ran for longer than <paramref name="limit"/>.</summary>
    public LuaTimeLimitException(TimeSpan limit)
        : base(string.Create(CultureInfo.InvariantCulture, $"The script ran for longer than its time limit of {limit.TotalMilliseconds} ms."))
    {
        Limit = limit;
    }

    /// <summary>The time limit.</summary>
    public TimeSpan Limit { get; }
}

/// <summary>
/// Stops scripts that run for longer than <see cref="LuaEngineOptions.TimeLimit"/>, with a count hook that every thread of
/// the engine has: the main thread is given it, and the others inherit it.
/// </summary>
// D-106. A count hook, because the interpreter and compiled code both have one already, and it costs nothing when unused.
internal sealed class TimeLimiter(TimeSpan limit, TimeProvider clock)
{
    /// <summary>Instructions between two looks at the clock.</summary>
    private const int Period = 1_000;

    private long _start;

    public void Watch(LuaEngine engine) =>
        engine.MainThread.SetHook(engine.CreateFunction("time limit", Look), LuaHookMask.Count, Period);

    /// <summary>The host calls into the engine: scripts have all of the time again.</summary>
    public void Renew() => _start = clock.GetTimestamp();

    private int Look(ref LuaCallContext c) =>
        clock.GetElapsedTime(_start) < limit ? 0 : throw new LuaTimeLimitException(limit);
}
