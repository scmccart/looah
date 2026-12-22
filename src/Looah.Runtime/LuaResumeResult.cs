namespace Looah;

/// <summary>A thread's status, as <c>coroutine.status</c> names it.</summary>
public enum LuaThreadStatus : byte
{
    /// <summary>Not started yet, or waiting in a yield: it can be resumed.</summary>
    Suspended,

    /// <summary>Running now.</summary>
    Running,

    /// <summary>Waiting for a coroutine it resumed to yield or end.</summary>
    Normal,

    /// <summary>Its function returned or raised an error; it can't be resumed again.</summary>
    Dead,
}

/// <summary>How a resume ended (<see cref="LuaResumeResult.Kind"/>).</summary>
public enum LuaResumeKind : byte
{
    /// <summary>Not a result: <c>default</c>, which no resume returns.</summary>
    None,

    /// <summary>The coroutine yielded, and can be resumed again.</summary>
    Yielded,

    /// <summary>The coroutine's function returned: it is dead.</summary>
    Completed,

    /// <summary>
    /// The resume failed: the coroutine raised an error, which killed it, or it couldn't be resumed (it wasn't
    /// suspended, or resumes nested too deeply), which leaves it as it was.
    /// </summary>
    Failed,
}

/// <summary>
/// What a resume gives (<see cref="LuaThread.Resume"/>, design D6): whether the coroutine yielded, returned or failed,
/// how many values it yielded or returned, and the error. A struct, so a resume allocates nothing.
/// </summary>
public readonly struct LuaResumeResult
{
    internal LuaResumeResult(LuaResumeKind kind, int count)
    {
        Kind = kind;
        Count = count;
    }

    internal LuaResumeResult(LuaValue error, LuaException? exception)
    {
        Kind = LuaResumeKind.Failed;
        Error = error;
        Exception = exception;
    }

    /// <summary>How the resume ended.</summary>
    public LuaResumeKind Kind { get; }

    /// <summary>Whether the coroutine yielded or returned, rather than failed.</summary>
    public bool Succeeded => Kind is LuaResumeKind.Yielded or LuaResumeKind.Completed;

    /// <summary>The number of values yielded or returned, which may be more than the buffer held; 0 on failure.</summary>
    public int Count { get; }

    /// <summary>The error object if the resume failed, otherwise nil.</summary>
    public LuaValue Error { get; }

    /// <summary>
    /// The exception the coroutine's error was raised as, with any .NET cause; null if it didn't fail, or if the resume
    /// was refused before the coroutine ran.
    /// </summary>
    public LuaException? Exception { get; }
}
