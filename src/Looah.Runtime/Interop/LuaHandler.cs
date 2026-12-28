using System.Diagnostics.CodeAnalysis;

namespace Looah.Interop;

/// <summary>
/// A Lua function that .NET can call through a delegate: a handler of an event, or a callback. The class for each type of
/// delegate is generated, and derives from <see cref="LuaHandler{TDelegate}"/>.
/// </summary>
/// <remarks>
/// <para>.NET compares delegates by target and method, and an engine has one handler of a type for a function. So a delegate
/// made for the function again equals the first, and takes it off an event.</para>
/// <para>Once the engine is disposed, a handler does nothing.</para>
/// </remarks>
// D-093.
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
    /// Calls the function and drops its results. The generated method gives an error to <see cref="Report"/>, as it does one
    /// of converting the arguments.
    /// </summary>
    /// <exception cref="LuaException">The function raised an error.</exception>
    protected void Run(params ReadOnlySpan<LuaValue> arguments)
    {
        if (Engine is { } engine)
        {
            Call(engine, new LuaValue(Function), arguments, []);
        }
    }

    /// <summary>
    /// Whether an error of a call that starts now goes to <see cref="Report"/>. It doesn't inside another handler of the
    /// engine, or if the host has no <see cref="LuaEngineOptions.HandlerError"/>.
    /// </summary>
    /// <remarks>
    /// The generated method asks before the call, for the filter of its <c>catch</c>. To catch an error and throw it again
    /// would nest .NET's own work for it at each level, which overflows the stack.
    /// </remarks>
    // D-025.
    protected bool Reports => Engine is { ReportsHandlerErrors: true };

    /// <summary>Gives an error to <see cref="LuaEngineOptions.HandlerError"/>.</summary>
    /// <param name="engine">The engine, which the function may have disposed since.</param>
    /// <param name="error">The error.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Generated code calls it as base.Report.")]
    protected void Report(LuaEngine engine, LuaException error)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(error);
        engine.Options.HandlerError?.Invoke(error);
    }

    // Counts as an instruction, as a call that Lua makes does: one of a script's may raise an event with many handlers.
    private static void Call(LuaEngine engine, LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results)
    {
        engine.Current.CountSteps(1);
        engine.HandlerCalls++;
        try
        {
            engine.Call(function, arguments, results);
        }
        catch (LuaException e) when (engine.TraceHandlerError(e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            engine.HandlerCalls--;
        }
    }

    /// <summary>As <see cref="Run"/>, and converts the first result.</summary>
    /// <exception cref="LuaException">The function raised an error, or its result doesn't convert.</exception>
    [return: MaybeNull]
    protected T Run<T, TMarshaler>(params ReadOnlySpan<LuaValue> arguments)
        where TMarshaler : ILuaMarshaler<T>
    {
        // Held here, as the function may dispose the engine.
        if (Engine is not { } engine || Function is not { } function)
        {
            return default;
        }

        LuaValue value = default;
        Call(engine, new LuaValue(function), arguments, new Span<LuaValue>(ref value));
        return engine.CalledResult<T, TMarshaler>(new LuaValue(function), value);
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
