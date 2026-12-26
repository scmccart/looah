using System.Diagnostics.CodeAnalysis;

namespace Looah;

/// <summary>
/// A Lua function that .NET can call through a delegate: a handler of an event, or a callback. Generated for each delegate
/// type, with a method of its signature that calls <see cref="Run"/>. Get one with <see cref="LuaEngine.Handler{THandler}"/>.
/// </summary>
/// <remarks>
/// <para>.NET compares delegates by target and method, and an engine has one handler of a type for a function. So a delegate
/// made for the function again equals the first, and takes it off an event (D-093).</para>
/// <para>Once the engine is disposed, a handler does nothing.</para>
/// </remarks>
public abstract class LuaHandler
{
    /// <summary>The handler, and a delegate of its method.</summary>
    internal const int Size = 40, DelegateSize = 64;

    private LuaFunction? _function;

    /// <summary>The engine the function belongs to, or null once it is disposed.</summary>
    protected LuaEngine? Engine { get; private set; }

    internal LuaFunction? Function => _function;

    internal void Attach(LuaEngine engine, LuaFunction function) => (Engine, _function) = (engine, function);

    internal void Detach() => (Engine, _function) = (null, null);

    /// <summary>
    /// Counts a delegate of this handler that the host is about to get, for as long as it has it, and has the engine take it
    /// off its event when it is disposed. Call it before adding the delegate, as it may raise "not enough memory".
    /// </summary>
    /// <param name="source">The object whose event it is, or null for a static event. It is held weakly.</param>
    /// <param name="handler">The delegate.</param>
    /// <param name="remove">Takes the delegate off the event of the object. It must hold neither, and be the same each time.</param>
    public void Subscribe(object? source, Delegate handler, Action<object?, Delegate> remove)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(remove);
        if (!ReferenceEquals(handler.Target, this))
        {
            throw new ArgumentException("The delegate must be of this handler.", nameof(handler));
        }

        if (Engine is { } engine)
        {
            engine.Subscriptions.Add(engine.Memory, source, handler, remove);
        }
    }

    /// <summary>Counts a delegate of this handler that a method of the host's is about to get, for as long as it keeps it.</summary>
    /// <returns><paramref name="callback"/>.</returns>
    public TDelegate Keep<TDelegate>(TDelegate callback)
        where TDelegate : Delegate
    {
        ArgumentNullException.ThrowIfNull(callback);
        Engine?.Keep(callback, DelegateSize);
        return callback;
    }

    /// <summary>
    /// Calls the function and drops its results. An error goes to <see cref="LuaEngineOptions.HandlerError"/>, or to the
    /// caller without one.
    /// </summary>
    /// <exception cref="LuaException">The function raised an error, and the option isn't set.</exception>
    protected void Run(params ReadOnlySpan<LuaValue> arguments)
    {
        if (Engine is not { } engine)
        {
            return;
        }

        try
        {
            engine.Call(new LuaValue(_function), arguments, []);
        }
        catch (LuaException e) when (engine.Options.HandlerError is not null)
        {
            engine.Options.HandlerError(e);
        }
    }

    /// <summary>As <see cref="Run"/>, and converts the first result. After an error that the option took, the default.</summary>
    /// <exception cref="LuaException">The function raised an error or its result doesn't convert, and the option isn't set.</exception>
    [return: MaybeNull]
    protected T Run<T, TMarshaler>(params ReadOnlySpan<LuaValue> arguments)
        where TMarshaler : ILuaMarshaler<T>
    {
        // Held here, as the function may dispose the engine.
        if (Engine is not { } engine || _function is not { } function)
        {
            return default;
        }

        try
        {
            LuaValue value = default;
            engine.Call(new LuaValue(function), arguments, new Span<LuaValue>(ref value));
            return engine.HandlerResult<T, TMarshaler>(function, value);
        }
        catch (LuaException e) when (engine.Options.HandlerError is not null)
        {
            engine.Options.HandlerError(e);
            return default;
        }
    }
}
