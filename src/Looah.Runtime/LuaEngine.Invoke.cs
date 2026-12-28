using System.Runtime.CompilerServices;
using System.Text;

namespace Looah;

// Typed calls (add-coroutines-and-host-calls D5, D7; D-027, D-068) and the registry of hosts' conversions.
public sealed partial class LuaEngine
{
    // Converters by LuaConverterSlot<T>.Index. Only Register<T> writes slot Index of T, with a LuaConverter<T>, so the
    // Unsafe.As in Converter<T> is sound.
    private object?[] _converters = [];

    private void Register<T>(LuaConverter<T> converter)
    {
        if (LuaConvert<T>.IsBuiltIn)
        {
            throw new ArgumentException($"{typeof(T).Name} converts without registration; its conversion can't be replaced.");
        }

        SetSlot(ref _converters, LuaConverterSlot<T>.Index, converter);
    }

    /// <summary>Stores what an engine has for a type at the type's index, making room for it.</summary>
    private static void SetSlot<T>(ref T[] slots, int index, T value)
    {
        if (index >= slots.Length)
        {
            Array.Resize(ref slots, Math.Max(index + 1, slots.Length * 2));
        }

        slots[index] = value;
    }

    /// <summary>
    /// Makes <typeparamref name="T"/> convert with <typeparamref name="TMarshaler"/> in typed calls and
    /// <see cref="LuaConvert{T}"/>: the <c>LuaShape</c> generated for a type marked <see cref="LuaTableAttribute"/>, a
    /// marshaler of a collection such as <see cref="LuaListMarshaler{T, TMarshaler}"/>, or a host's own. Replaces an earlier
    /// registration for the type.
    /// </summary>
    /// <remarks>A nullable struct is a type of its own: register <c>Point?</c> as well as <c>Point</c> to use both.</remarks>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is built in (<see cref="LuaConvert{T}"/> lists them).</exception>
    public void RegisterMarshaler<T, TMarshaler>()
        where TMarshaler : ILuaMarshaler<T> => Register(new MarshalerConverter<T, TMarshaler>());

    /// <summary>
    /// The converter registered for <typeparamref name="T"/>, or that of a class whose objects know their binding, or null.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal LuaConverter<T>? Converter<T>()
    {
        var index = LuaConverterSlot<T>.Index;
        var converters = _converters;
        return (uint)index < (uint)converters.Length && converters[index] is { } converter
            ? Unsafe.As<LuaConverter<T>>(converter)
            : OwnBinding<T>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuaConverter<T>? OwnBinding<T>()
    {
        if (typeof(T).IsValueType || !typeof(ILuaObject).IsAssignableFrom(typeof(T)))
        {
            return null;
        }

        var converter = new OwnBindingConverter<T>();
        SetSlot(ref _converters, LuaConverterSlot<T>.Index, converter);
        return converter;
    }

    /// <summary>Calls a Lua value for its side effects, discarding its results.</summary>
    /// <param name="function">The function, or a value with a <c>__call</c> metamethod.</param>
    /// <exception cref="InvalidOperationException">
    /// An argument's type has no conversion (<see cref="RegisterMarshaler"/>); thrown before any Lua code runs.
    /// </exception>
    /// <exception cref="LuaException">The call raised a Lua error.</exception>
    /// <remarks>
    /// Typed calls run like <see cref="Call(LuaValue, ReadOnlySpan{LuaValue}, Span{LuaValue})"/>, on the thread running
    /// now. Arguments convert through <see cref="LuaConvert{T}"/> straight into the thread's stack, and results convert
    /// from it, so a call whose types need no allocation (numbers, booleans, looah's own values) allocates nothing.
    /// </remarks>
    public void Invoke(LuaValue function) => InvokeVoid(function, default(NoArguments));

    /// <summary>Calls a Lua value and converts its first result.</summary>
    /// <param name="function">The function, or a value with a <c>__call</c> metamethod.</param>
    /// <returns>The first result, converted; nil, converted, if there is none.</returns>
    /// <exception cref="InvalidOperationException">
    /// A type has no conversion (<see cref="RegisterMarshaler"/>); thrown before any Lua code runs.
    /// </exception>
    /// <exception cref="LuaException">
    /// The call raised a Lua error, or a result doesn't convert: "result #1 of 'f' is a table where a number was
    /// expected".
    /// </exception>
    /// <inheritdoc cref="Invoke(LuaValue)" path="/remarks"/>
    public TResult Invoke<TResult>(LuaValue function) => InvokeOne<NoArguments, TResult>(function, default);

    /// <summary>Calls a Lua value and converts its first two results.</summary>
    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<TResult1, TResult2>(LuaValue function) =>
        InvokeTwo<NoArguments, TResult1, TResult2>(function, default);

    /// <summary>Calls a Lua value and converts its first three results.</summary>
    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<TResult1, TResult2, TResult3>(LuaValue function) =>
        InvokeThree<NoArguments, TResult1, TResult2, TResult3>(function, default);

    // One argument.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1>(LuaValue function, T1 arg1) => InvokeVoid(function, new Arguments<T1>(arg1));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, TResult>(LuaValue function, T1 arg1) =>
        InvokeOne<Arguments<T1>, TResult>(function, new(arg1));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, TResult1, TResult2>(LuaValue function, T1 arg1) =>
        InvokeTwo<Arguments<T1>, TResult1, TResult2>(function, new(arg1));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1) =>
        InvokeThree<Arguments<T1>, TResult1, TResult2, TResult3>(function, new(arg1));

    // Two arguments.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1, T2>(LuaValue function, T1 arg1, T2 arg2) =>
        InvokeVoid(function, new Arguments<T1, T2>(arg1, arg2));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, T2, TResult>(LuaValue function, T1 arg1, T2 arg2) =>
        InvokeOne<Arguments<T1, T2>, TResult>(function, new(arg1, arg2));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, T2, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2) =>
        InvokeTwo<Arguments<T1, T2>, TResult1, TResult2>(function, new(arg1, arg2));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2) =>
        InvokeThree<Arguments<T1, T2>, TResult1, TResult2, TResult3>(function, new(arg1, arg2));

    // Three arguments.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1, T2, T3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3) =>
        InvokeVoid(function, new Arguments<T1, T2, T3>(arg1, arg2, arg3));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, T2, T3, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3) =>
        InvokeOne<Arguments<T1, T2, T3>, TResult>(function, new(arg1, arg2, arg3));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, T2, T3, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3) =>
        InvokeTwo<Arguments<T1, T2, T3>, TResult1, TResult2>(function, new(arg1, arg2, arg3));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3) =>
        InvokeThree<Arguments<T1, T2, T3>, TResult1, TResult2, TResult3>(function, new(arg1, arg2, arg3));

    // Four arguments.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1, T2, T3, T4>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4) =>
        InvokeVoid(function, new Arguments<T1, T2, T3, T4>(arg1, arg2, arg3, arg4));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, T2, T3, T4, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4) =>
        InvokeOne<Arguments<T1, T2, T3, T4>, TResult>(function, new(arg1, arg2, arg3, arg4));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4) =>
        InvokeTwo<Arguments<T1, T2, T3, T4>, TResult1, TResult2>(function, new(arg1, arg2, arg3, arg4));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4) =>
        InvokeThree<Arguments<T1, T2, T3, T4>, TResult1, TResult2, TResult3>(function, new(arg1, arg2, arg3, arg4));

    // Five arguments.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1, T2, T3, T4, T5>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) =>
        InvokeVoid(function, new Arguments<T1, T2, T3, T4, T5>(arg1, arg2, arg3, arg4, arg5));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, T2, T3, T4, T5, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) =>
        InvokeOne<Arguments<T1, T2, T3, T4, T5>, TResult>(function, new(arg1, arg2, arg3, arg4, arg5));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) =>
        InvokeTwo<Arguments<T1, T2, T3, T4, T5>, TResult1, TResult2>(function, new(arg1, arg2, arg3, arg4, arg5));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) =>
        InvokeThree<Arguments<T1, T2, T3, T4, T5>, TResult1, TResult2, TResult3>(function, new(arg1, arg2, arg3, arg4, arg5));

    // Six arguments.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1, T2, T3, T4, T5, T6>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6) =>
        InvokeVoid(function, new Arguments<T1, T2, T3, T4, T5, T6>(arg1, arg2, arg3, arg4, arg5, arg6));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, T2, T3, T4, T5, T6, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6) =>
        InvokeOne<Arguments<T1, T2, T3, T4, T5, T6>, TResult>(function, new(arg1, arg2, arg3, arg4, arg5, arg6));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, T6, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6) =>
        InvokeTwo<Arguments<T1, T2, T3, T4, T5, T6>, TResult1, TResult2>(function, new(arg1, arg2, arg3, arg4, arg5, arg6));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, T6, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6) =>
        InvokeThree<Arguments<T1, T2, T3, T4, T5, T6>, TResult1, TResult2, TResult3>(function, new(arg1, arg2, arg3, arg4, arg5, arg6));

    // Seven arguments.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1, T2, T3, T4, T5, T6, T7>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7) =>
        InvokeVoid(function, new Arguments<T1, T2, T3, T4, T5, T6, T7>(arg1, arg2, arg3, arg4, arg5, arg6, arg7));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, T2, T3, T4, T5, T6, T7, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7) =>
        InvokeOne<Arguments<T1, T2, T3, T4, T5, T6, T7>, TResult>(function, new(arg1, arg2, arg3, arg4, arg5, arg6, arg7));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, T6, T7, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7) =>
        InvokeTwo<Arguments<T1, T2, T3, T4, T5, T6, T7>, TResult1, TResult2>(function, new(arg1, arg2, arg3, arg4, arg5, arg6, arg7));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, T6, T7, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7) =>
        InvokeThree<Arguments<T1, T2, T3, T4, T5, T6, T7>, TResult1, TResult2, TResult3>(function, new(arg1, arg2, arg3, arg4, arg5, arg6, arg7));

    // Eight arguments.

    /// <inheritdoc cref="Invoke(LuaValue)"/>
    public void Invoke<T1, T2, T3, T4, T5, T6, T7, T8>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8) =>
        InvokeVoid(function, new Arguments<T1, T2, T3, T4, T5, T6, T7, T8>(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8));

    /// <inheritdoc cref="Invoke{TResult}(LuaValue)"/>
    public TResult Invoke<T1, T2, T3, T4, T5, T6, T7, T8, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8) =>
        InvokeOne<Arguments<T1, T2, T3, T4, T5, T6, T7, T8>, TResult>(function, new(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8));

    /// <inheritdoc cref="Invoke{TResult1, TResult2}(LuaValue)"/>
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, T6, T7, T8, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8) =>
        InvokeTwo<Arguments<T1, T2, T3, T4, T5, T6, T7, T8>, TResult1, TResult2>(function, new(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8));

    /// <inheritdoc cref="Invoke{TResult1, TResult2, TResult3}(LuaValue)"/>
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, T6, T7, T8, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8) =>
        InvokeThree<Arguments<T1, T2, T3, T4, T5, T6, T7, T8>, TResult1, TResult2, TResult3>(function, new(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8));

    // The four shapes of result. Each checks every type before entering, so a missing conversion throws before Lua runs.

    private void InvokeVoid<TArguments>(LuaValue function, TArguments arguments)
        where TArguments : struct, IInvokeArguments
    {
        arguments.Require(this);
        var call = BeginInvoke();
        try
        {
            arguments.Push(this, ref call, function);
            Run(ref call, arguments.Count, 0);
        }
        catch (LuaException e) when (AttachTraceback(call.Thread, call.Depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            EndInvoke(ref call);
        }
    }

    private TResult InvokeOne<TArguments, TResult>(LuaValue function, TArguments arguments)
        where TArguments : struct, IInvokeArguments
    {
        arguments.Require(this);
        LuaConvert<TResult>.Require(this);
        var call = BeginInvoke();
        try
        {
            arguments.Push(this, ref call, function);
            Run(ref call, arguments.Count, -1);
            return Result<TResult>(ref call, 0, function);
        }
        catch (LuaException e) when (AttachTraceback(call.Thread, call.Depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            EndInvoke(ref call);
        }
    }

    private (TResult1, TResult2) InvokeTwo<TArguments, TResult1, TResult2>(LuaValue function, TArguments arguments)
        where TArguments : struct, IInvokeArguments
    {
        arguments.Require(this);
        LuaConvert<TResult1>.Require(this);
        LuaConvert<TResult2>.Require(this);
        var call = BeginInvoke();
        try
        {
            arguments.Push(this, ref call, function);
            Run(ref call, arguments.Count, -1);
            return (Result<TResult1>(ref call, 0, function), Result<TResult2>(ref call, 1, function));
        }
        catch (LuaException e) when (AttachTraceback(call.Thread, call.Depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            EndInvoke(ref call);
        }
    }

    private (TResult1, TResult2, TResult3) InvokeThree<TArguments, TResult1, TResult2, TResult3>(LuaValue function, TArguments arguments)
        where TArguments : struct, IInvokeArguments
    {
        arguments.Require(this);
        LuaConvert<TResult1>.Require(this);
        LuaConvert<TResult2>.Require(this);
        LuaConvert<TResult3>.Require(this);
        var call = BeginInvoke();
        try
        {
            arguments.Push(this, ref call, function);
            Run(ref call, arguments.Count, -1);
            return (Result<TResult1>(ref call, 0, function), Result<TResult2>(ref call, 1, function), Result<TResult3>(ref call, 2, function));
        }
        catch (LuaException e) when (AttachTraceback(call.Thread, call.Depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            EndInvoke(ref call);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Invocation BeginInvoke()
    {
        EnterChecked();
        var thread = Current;
        return new Invocation { Thread = thread, Depth = thread.Depth, Top = thread.Top, Func = Interpreter.ScratchSlot(thread) };
    }

    /// <summary>
    /// Puts the function at the call's slot and returns the slots for its <paramref name="count"/> arguments, above it.
    /// The arguments must be converted first: a host's converter may call Lua, which may move the stack.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Span<LuaValue> ArgumentSlots(ref Invocation call, LuaValue function, int count)
    {
        var thread = call.Thread;
        thread.EnsureStack(call.Func + 1 + count + Interpreter.MinStack);
        var stack = thread.Stack;
        stack[call.Func] = function;
        thread.Top = call.Func + 1 + count;
        return stack.AsSpan(call.Func + 1, count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Run(ref Invocation call, int count, int results)
    {
        Interpreter.CallAt(call.Thread, call.Func, count, results);
        call.Count = call.Thread.Top - call.Func;
    }

    // Result index (from 0), converted; a missing result is nil.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private T Result<T>(ref Invocation call, int index, LuaValue function)
    {
        var value = index < call.Count ? call.Thread.Stack[call.Func + index] : default;
        return ConvertResult<T>(function, index, value);
    }

    /// <summary>What a function returned as its result <paramref name="index"/>, for .NET.</summary>
    /// <exception cref="LuaException">It doesn't convert.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal T ConvertResult<T>(LuaValue function, int index, LuaValue value)
    {
        if (!LuaConvert<T>.TryFromLua(this, value, out var result))
        {
            throw ResultError<T>(function, index, value);
        }

        this.KeepConverted(value, result);
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EndInvoke(ref Invocation call)
    {
        Reset(call.Thread, call.Depth, call.Top, call.Func);
        ExitChecked();
    }

    // The script returned the wrong thing, so this is a Lua error (design D7).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuaException ResultError<T>(LuaValue function, int index, LuaValue value) =>
        ResultError(FunctionName(function), index, value, LuaConvert<T>.Explain(this, value), LuaConvert<T>.Expected(this));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LuaException ResultError(string function, int index, LuaValue value, ReadingFailure? failure, string expected) =>
        ConversionError($"result #{index + 1} of {function}", value, failure, expected);

    // What a script made, a result or a global, doesn't convert to what the host asked for.
    private static LuaException ConversionError(string subject, LuaValue value, ReadingFailure? failure, string expected) =>
        failure is { IsInside: true }
            ? new($"{subject}: {failure.Describe("")}")
            : new($"{subject} is {LuaConversion.Describe(value)} where {failure?.Expected ?? expected} was expected");

    /// <summary>
    /// How a message names a function called from .NET, which no call instruction names: a global that holds it, as
    /// <c>'add'</c>; else a .NET function's own name; else where a Lua function was defined, as
    /// <c>function &lt;chunk:3&gt;</c>.
    /// </summary>
    internal string FunctionName(LuaValue function)
    {
        // Raw, and a cold path: only a failed call gets here.
        LuaValue key = default;
        while (Globals.Next(ref key, out var value))
        {
            if (key.IsString && LuaValue.RawEquals(value, function))
            {
                return "'" + key + "'";
            }
        }

        return DefinedName(function);
    }

    private static string DefinedName(LuaValue function) => function.AsObject() switch
    {
        HostFunction host => "'" + host.Name + "'",
        LuaClosure { Proto: var p } when p.IsMain => "main chunk " + LuaString.Utf8.GetString(p.ChunkId),
        LuaClosure { Proto: var p } => $"function <{LuaString.Utf8.GetString(p.ChunkId)}:{p.LineDefined}>",
        _ => "a " + function.TypeName + " value",
    };
}

/// <summary>The state of a typed call: what <c>Reset</c> restores, and where the function and its results are.</summary>
internal struct Invocation
{
    public LuaThread Thread;
    public int Depth;
    public int Top;
    public int Func;
    public int Count;
}

/// <summary>
/// A typed call's arguments, as a struct so that each signature gets its own code: the conversions inline and nothing
/// is boxed.
/// </summary>
internal interface IInvokeArguments
{
    int Count { get; }

    /// <summary>Throws <see cref="InvalidOperationException"/> if a type has no conversion.</summary>
    void Require(LuaEngine engine);

    /// <summary>Converts the arguments, then writes them and the function into the call's slots.</summary>
    void Push(LuaEngine engine, ref Invocation call, LuaValue function);
}

internal readonly struct NoArguments : IInvokeArguments
{
    public int Count => 0;

    public void Require(LuaEngine engine)
    {
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function) => LuaEngine.ArgumentSlots(ref call, function, 0);
}

internal readonly struct Arguments<T1>(T1 a1) : IInvokeArguments
{
    public int Count => 1;

    public void Require(LuaEngine engine) => LuaConvert<T1>.Require(engine);

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 1);
        slots[0] = v1;
    }
}

internal readonly struct Arguments<T1, T2>(T1 a1, T2 a2) : IInvokeArguments
{
    public int Count => 2;

    public void Require(LuaEngine engine)
    {
        LuaConvert<T1>.Require(engine);
        LuaConvert<T2>.Require(engine);
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var v2 = LuaConvert<T2>.ToLua(engine, a2);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 2);
        slots[0] = v1;
        slots[1] = v2;
    }
}

internal readonly struct Arguments<T1, T2, T3>(T1 a1, T2 a2, T3 a3) : IInvokeArguments
{
    public int Count => 3;

    public void Require(LuaEngine engine)
    {
        LuaConvert<T1>.Require(engine);
        LuaConvert<T2>.Require(engine);
        LuaConvert<T3>.Require(engine);
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var v2 = LuaConvert<T2>.ToLua(engine, a2);
        var v3 = LuaConvert<T3>.ToLua(engine, a3);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 3);
        slots[0] = v1;
        slots[1] = v2;
        slots[2] = v3;
    }
}

internal readonly struct Arguments<T1, T2, T3, T4>(T1 a1, T2 a2, T3 a3, T4 a4) : IInvokeArguments
{
    public int Count => 4;

    public void Require(LuaEngine engine)
    {
        LuaConvert<T1>.Require(engine);
        LuaConvert<T2>.Require(engine);
        LuaConvert<T3>.Require(engine);
        LuaConvert<T4>.Require(engine);
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var v2 = LuaConvert<T2>.ToLua(engine, a2);
        var v3 = LuaConvert<T3>.ToLua(engine, a3);
        var v4 = LuaConvert<T4>.ToLua(engine, a4);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 4);
        slots[0] = v1;
        slots[1] = v2;
        slots[2] = v3;
        slots[3] = v4;
    }
}

internal readonly struct Arguments<T1, T2, T3, T4, T5>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5) : IInvokeArguments
{
    public int Count => 5;

    public void Require(LuaEngine engine)
    {
        LuaConvert<T1>.Require(engine);
        LuaConvert<T2>.Require(engine);
        LuaConvert<T3>.Require(engine);
        LuaConvert<T4>.Require(engine);
        LuaConvert<T5>.Require(engine);
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var v2 = LuaConvert<T2>.ToLua(engine, a2);
        var v3 = LuaConvert<T3>.ToLua(engine, a3);
        var v4 = LuaConvert<T4>.ToLua(engine, a4);
        var v5 = LuaConvert<T5>.ToLua(engine, a5);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 5);
        slots[0] = v1;
        slots[1] = v2;
        slots[2] = v3;
        slots[3] = v4;
        slots[4] = v5;
    }
}

internal readonly struct Arguments<T1, T2, T3, T4, T5, T6>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6) : IInvokeArguments
{
    public int Count => 6;

    public void Require(LuaEngine engine)
    {
        LuaConvert<T1>.Require(engine);
        LuaConvert<T2>.Require(engine);
        LuaConvert<T3>.Require(engine);
        LuaConvert<T4>.Require(engine);
        LuaConvert<T5>.Require(engine);
        LuaConvert<T6>.Require(engine);
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var v2 = LuaConvert<T2>.ToLua(engine, a2);
        var v3 = LuaConvert<T3>.ToLua(engine, a3);
        var v4 = LuaConvert<T4>.ToLua(engine, a4);
        var v5 = LuaConvert<T5>.ToLua(engine, a5);
        var v6 = LuaConvert<T6>.ToLua(engine, a6);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 6);
        slots[0] = v1;
        slots[1] = v2;
        slots[2] = v3;
        slots[3] = v4;
        slots[4] = v5;
        slots[5] = v6;
    }
}

internal readonly struct Arguments<T1, T2, T3, T4, T5, T6, T7>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7) : IInvokeArguments
{
    public int Count => 7;

    public void Require(LuaEngine engine)
    {
        LuaConvert<T1>.Require(engine);
        LuaConvert<T2>.Require(engine);
        LuaConvert<T3>.Require(engine);
        LuaConvert<T4>.Require(engine);
        LuaConvert<T5>.Require(engine);
        LuaConvert<T6>.Require(engine);
        LuaConvert<T7>.Require(engine);
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var v2 = LuaConvert<T2>.ToLua(engine, a2);
        var v3 = LuaConvert<T3>.ToLua(engine, a3);
        var v4 = LuaConvert<T4>.ToLua(engine, a4);
        var v5 = LuaConvert<T5>.ToLua(engine, a5);
        var v6 = LuaConvert<T6>.ToLua(engine, a6);
        var v7 = LuaConvert<T7>.ToLua(engine, a7);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 7);
        slots[0] = v1;
        slots[1] = v2;
        slots[2] = v3;
        slots[3] = v4;
        slots[4] = v5;
        slots[5] = v6;
        slots[6] = v7;
    }
}

internal readonly struct Arguments<T1, T2, T3, T4, T5, T6, T7, T8>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8) : IInvokeArguments
{
    public int Count => 8;

    public void Require(LuaEngine engine)
    {
        LuaConvert<T1>.Require(engine);
        LuaConvert<T2>.Require(engine);
        LuaConvert<T3>.Require(engine);
        LuaConvert<T4>.Require(engine);
        LuaConvert<T5>.Require(engine);
        LuaConvert<T6>.Require(engine);
        LuaConvert<T7>.Require(engine);
        LuaConvert<T8>.Require(engine);
    }

    public void Push(LuaEngine engine, ref Invocation call, LuaValue function)
    {
        var v1 = LuaConvert<T1>.ToLua(engine, a1);
        var v2 = LuaConvert<T2>.ToLua(engine, a2);
        var v3 = LuaConvert<T3>.ToLua(engine, a3);
        var v4 = LuaConvert<T4>.ToLua(engine, a4);
        var v5 = LuaConvert<T5>.ToLua(engine, a5);
        var v6 = LuaConvert<T6>.ToLua(engine, a6);
        var v7 = LuaConvert<T7>.ToLua(engine, a7);
        var v8 = LuaConvert<T8>.ToLua(engine, a8);
        var slots = LuaEngine.ArgumentSlots(ref call, function, 8);
        slots[0] = v1;
        slots[1] = v2;
        slots[2] = v3;
        slots[3] = v4;
        slots[4] = v5;
        slots[5] = v6;
        slots[6] = v7;
        slots[7] = v8;
    }
}

/// <summary>
/// An index per type, into each engine's converters. A type gets one when first looked up, so the count is bounded by
/// the program's types, which scripts can't add to (engine R4).
/// </summary>
internal static class LuaConverterSlots
{
    internal static int Count;
}

internal static class LuaConverterSlot<T>
{
    public static readonly int Index = Interlocked.Increment(ref LuaConverterSlots.Count) - 1;
}
