namespace Looah;

// Lua functions as .NET delegates (add-events, D-093).
public sealed partial class LuaEngine
{
    internal HandlerMap Handlers { get; } = new();

    internal SubscriptionList Subscriptions { get; } = new();

    /// <summary>
    /// The handler that .NET calls <paramref name="function"/> through: the same one each time while .NET has a delegate of it.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    internal THandler Handler<THandler>(LuaFunction function)
        where THandler : LuaHandler, new()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Handlers.Find<THandler>(function) is { } known)
        {
            return known;
        }

        var handler = new THandler();
        handler.Attach(this, function);
        Handlers.Add(Memory, handler);
        return handler;
    }

    /// <summary>What a handler returned, for .NET.</summary>
    internal T HandlerResult<T, TMarshaler>(LuaFunction function, LuaValue value)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(this);
        if (!TMarshaler.TryFromLua(ref reading, value, out var result))
        {
            // Without looking for a global that holds it: a script can have many, and give wrong results in a loop.
            throw ResultError(DefinedName(new LuaValue(function)), 0, value, reading.Failure, TMarshaler.Expected);
        }

        reading.KeepResult(result);
        return result;
    }

    /// <summary>
    /// An exception filter, false always: gives an error that leaves a handler its traceback, while the frames it passed are in
    /// place, if the host gets it (<see cref="LuaEngineOptions.HandlerError"/>).
    /// </summary>
    /// <remarks>Finding the frames to print counts as instructions, as a script chooses how many there are.</remarks>
    internal bool TraceHandlerError(LuaException error)
    {
        if (Options.HandlerError is not null && error.LuaTraceback is null)
        {
            Current.CountSteps(Current.Depth + 1L);
            AttachTraceback(Current, depth: -1, error);
        }

        return false;
    }

    /// <summary>The handler calls of this engine that are active.</summary>
    internal int HandlerCalls { get; set; }

    /// <summary>
    /// Gives an error of a handler to the host's option, or returns false if it must go on to the code that called the delegate.
    /// </summary>
    /// <remarks>
    /// It goes on if that code was called by another handler of this engine, which then fails. Host functions can be handlers,
    /// and raise events: with two handlers at each level, stopping an error there would let 2^n calls run at n levels, without
    /// an instruction for a count hook to count (engine R4).
    /// </remarks>
    internal bool ReportHandlerError(LuaException error)
    {
        if (Options.HandlerError is not { } report || HandlerCalls > 0)
        {
            return false;
        }

        report(error);
        return true;
    }
}
