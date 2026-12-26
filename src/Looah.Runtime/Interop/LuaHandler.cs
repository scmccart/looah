using System.Diagnostics.CodeAnalysis;

namespace Looah;

/// <summary>
/// A Lua function that .NET can call through a delegate: a handler of an event, or a callback. The class for each type of
/// delegate is generated, and derives from <see cref="LuaHandler{TDelegate}"/>.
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

    private protected LuaHandler()
    {
    }

    /// <summary>The engine the function belongs to, or null once it is disposed.</summary>
    protected LuaEngine? Engine { get; private set; }

    internal LuaFunction? Function { get; private set; }

    internal void Attach(LuaEngine engine, LuaFunction function) => (Engine, Function) = (engine, function);

    internal void Detach() => (Engine, Function) = (null, null);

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
            engine.Call(new LuaValue(Function), arguments, []);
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
        if (Engine is not { } engine || Function is not { } function)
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

/// <summary>
/// A <see cref="LuaHandler"/> for one type of delegate. A generated class has a method of the delegate's signature, which
/// calls <see cref="LuaHandler.Run"/>.
/// </summary>
/// <typeparam name="TDelegate">The type of delegate.</typeparam>
public abstract class LuaHandler<TDelegate> : LuaHandler
    where TDelegate : Delegate
{
    /// <summary>Makes a new delegate of the handler's method, always of the same method.</summary>
    public abstract TDelegate CreateDelegate();
}

/// <summary>Converts a function to a delegate, through the handler generated for its type. There is no way back.</summary>
/// <typeparam name="TDelegate">The type of delegate.</typeparam>
/// <typeparam name="THandler">The handler generated for it.</typeparam>
public readonly struct LuaHandlerMarshaler<TDelegate, THandler> : ILuaMarshaler<TDelegate>
    where TDelegate : Delegate
    where THandler : LuaHandler<TDelegate>, new()
{
    /// <inheritdoc/>
    public static string Expected => "a function";

    /// <summary>Not supported.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public static LuaValue ToLua(LuaEngine engine, TDelegate value) => throw new NotSupportedException("A delegate can't be given to scripts.");

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TDelegate result)
    {
        if (!value.TryGetFunction(out var function))
        {
            result = null;
            return false;
        }

        result = reading.Engine.Handler<THandler>(function).CreateDelegate();
        reading.Engine.Keep(result, LuaHandler.DelegateSize);
        return true;
    }
}
