namespace Looah;

/// <summary>
/// What a protected call from .NET gives (<see cref="LuaEngine.TryCall"/>): the number of results, or the error. A
/// struct, so a call that succeeds allocates nothing.
/// </summary>
public readonly struct LuaCallResult
{
    private readonly LuaException? _error;
    private readonly bool _succeeded;

    internal LuaCallResult(int count)
    {
        Count = count;
        _succeeded = true;
    }

    internal LuaCallResult(LuaException error, LuaValue value)
    {
        _error = error;
        Error = value;
    }

    /// <summary>Whether the call completed. False for <c>default</c>, which no call returns.</summary>
    public bool Succeeded => _succeeded;

    /// <summary>The number of results, which may be more than the buffer held; 0 if the call failed.</summary>
    public int Count { get; }

    /// <summary>The error object, after the handler if one was given; nil if the call completed.</summary>
    public LuaValue Error { get; }

    /// <summary>The exception the error was raised as, with its traceback and any .NET cause; null if the call completed.</summary>
    public LuaException? Exception => _error;
}
