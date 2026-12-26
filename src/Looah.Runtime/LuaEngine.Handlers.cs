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
            throw ResultError(new LuaValue(function), 0, value, reading.Failure, TMarshaler.Expected);
        }

        reading.KeepResult(result);
        return result;
    }
}
