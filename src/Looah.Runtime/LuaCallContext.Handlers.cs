namespace Looah;

// What the functions generated for an event call (add-events, D-093).
public ref partial struct LuaCallContext
{
    /// <summary>
    /// A delegate of the function that is argument <paramref name="index"/>, to add to an event. It counts against the memory
    /// limit for as long as .NET has it, and disposing the engine takes it off the event.
    /// </summary>
    /// <param name="index">The argument.</param>
    /// <param name="source">The object whose event it is, or null for a static event. It is held weakly.</param>
    /// <param name="remove">Takes a delegate off the event of the object. It must hold neither, and be the same each time.</param>
    /// <exception cref="LuaException">"bad argument #n to 'name' (function expected, got T)", or "not enough memory".</exception>
    public readonly TDelegate Subscribe<TDelegate, THandler>(int index, object? source, Action<object?, Delegate> remove)
        where TDelegate : Delegate
        where THandler : LuaHandler<TDelegate>, new()
    {
        ArgumentNullException.ThrowIfNull(remove);
        var handler = Engine.Handler<THandler>(CheckFunction(index)).CreateDelegate();
        Engine.Subscriptions.Add(Engine.Memory, source, handler, remove);
        return handler;
    }

    /// <summary>
    /// A delegate equal to those that <see cref="Subscribe"/> gave for the function that is argument <paramref name="index"/>,
    /// to remove from an event, or null if .NET has none.
    /// </summary>
    /// <remarks>
    /// .NET copies an event's list to take one off. A host's instruction budget couldn't see that work, so it counts as
    /// instructions.
    /// </remarks>
    /// <param name="index">The argument.</param>
    /// <param name="source">The object, as <see cref="Subscribe"/> was given it.</param>
    /// <param name="remove">What <see cref="Subscribe"/> was given for the event.</param>
    /// <exception cref="LuaException">"bad argument #n to 'name' (function expected, got T)".</exception>
    public readonly TDelegate? Unsubscribe<TDelegate, THandler>(int index, object? source, Action<object?, Delegate> remove)
        where TDelegate : Delegate
        where THandler : LuaHandler<TDelegate>, new()
    {
        ArgumentNullException.ThrowIfNull(remove);
        if (Engine.Handlers.Find<THandler>(CheckFunction(index))?.CreateDelegate() is not { } handler)
        {
            return null;
        }

        Engine.Current.CountSteps(Engine.Subscriptions.Remove(source, handler, remove));
        return handler;
    }
}
