using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// A .NET function that Lua can call. It reads its arguments from <paramref name="context"/>,
/// pushes its results with <see cref="LuaCallContext.Return(LuaValue)"/> or <see cref="LuaCallContext.Push"/>, and
/// returns how many it pushed.
/// </summary>
/// <param name="context">The call: arguments, results and the engine.</param>
/// <returns>The number of results, which are the last values pushed.</returns>
// D-026.
public delegate int LuaHostFunction(ref LuaCallContext context);

/// <summary>
/// A call from Lua to a .NET function: its arguments, a place for its results, and the engine.
/// Valid only during the call.
/// </summary>
/// <remarks>
/// Arguments are numbered from 0, so <c>context[0]</c> is Lua's first argument; messages count from 1, as Lua's do.
/// The checking methods raise Lua errors worded as PUC-Rio's auxiliary library words them, such as
/// <c>bad argument #1 to 'spawn' (number expected, got string)</c>.
/// </remarks>
// D-026.
public ref partial struct LuaCallContext
{
    private readonly LuaThread _thread;
    private readonly int _args;
    private readonly HostFunction _function;

    internal LuaCallContext(LuaThread thread, int func, int argumentCount, HostFunction function)
    {
        _thread = thread;
        _args = func + 1;
        ArgumentCount = argumentCount;
        _function = function;
    }

    /// <summary>The engine running the call.</summary>
    public readonly LuaEngine Engine => _thread.Engine;

    /// <summary>The thread running the call: the main thread, or the coroutine that called this function.</summary>
    public readonly LuaThread Thread
    {
        get
        {
            // Now something outside the coroutine can hold it, so it isn't reused when it ends (design D4).
            _thread.Visible = true;
            return _thread;
        }
    }

    /// <summary>The thread running the call, for the runtime's own use, which doesn't make it visible.</summary>
    internal readonly LuaThread RunningThread => _thread;

    /// <summary>
    /// The environment of the thread running the call, as <see cref="LuaThread.Environment"/>: what a function that
    /// loads code for a script passes to <see cref="LuaEngine.Load(ReadOnlyMemory{byte}, string, LuaTable?)"/>.
    /// </summary>
    /// <remarks>Doesn't make the thread visible, as reading <see cref="Thread"/> would.</remarks>
    public readonly LuaTable ThreadEnvironment
    {
        get => _thread.Environment;
        set => _thread.Environment = value;
    }

    /// <summary>The number of arguments.</summary>
    public int ArgumentCount { get; }

    /// <summary>The name the function was created with, used in messages.</summary>
    public readonly string FunctionName => _function.Name;

    /// <summary>The arguments.</summary>
    public readonly ReadOnlySpan<LuaValue> Arguments => _thread.Stack.AsSpan(_args, ArgumentCount);

    /// <summary>Argument <paramref name="index"/> (from 0), or nil past the last.</summary>
    public readonly LuaValue this[int index] =>
        (uint)index < (uint)ArgumentCount ? _thread.Stack[_args + index] : default;

    /// <summary>Pushes a result.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Push(LuaValue value)
    {
        var thread = _thread;
        var top = thread.Top;
        thread.EnsureStack(top + 1);
        thread.Stack[top] = value;
        thread.Top = top + 1;
    }

    /// <summary>Pushes one result and returns 1, for <c>return context.Return(x);</c>.</summary>
    public readonly int Return(LuaValue value)
    {
        Push(value);
        return 1;
    }

    /// <summary>Pushes two results and returns 2.</summary>
    public readonly int Return(LuaValue first, LuaValue second)
    {
        Push(first);
        Push(second);
        return 2;
    }

    /// <summary>Pushes every value and returns their count.</summary>
    public readonly int Return(ReadOnlySpan<LuaValue> values)
    {
        var thread = _thread;
        var top = Reserve(thread, values.Length);
        values.CopyTo(thread.Stack.AsSpan(top));
        thread.Top = top + values.Length;
        return values.Length;
    }

    // Grows the stack for count values above its top, plus extra spare slots, or raises "stack overflow" past the
    // engine's limit. Returns the top.
    private static int Reserve(LuaThread thread, int count, int extra = 0)
    {
        var top = thread.Top;
        if ((long)top + count > thread.Engine.Options.MaxStackSlots)
        {
            LuaErrors.FromHost(thread, "stack overflow");
        }

        thread.EnsureStack(top + count + extra);
        return top;
    }

    /// <summary>
    /// Reserves <paramref name="count"/> result slots, all nil, and returns them to fill; return <paramref name="count"/>.
    /// </summary>
    /// <remarks>
    /// The span points into the thread's stack. Fill it before anything else that can grow the stack (<see cref="Push"/>,
    /// <see cref="Call"/>, another <c>ReturnSlots</c>): after that, writes through it would go to a stale array.
    /// </remarks>
    /// <exception cref="LuaException">"stack overflow": more than the engine's stack limit allows. Nothing is allocated.</exception>
    public readonly Span<LuaValue> ReturnSlots(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var thread = _thread;
        var top = Reserve(thread, count);
        var slots = thread.Stack.AsSpan(top, count);
        LuaThread.Clear(slots);
        thread.Top = top + count;
        return slots;
    }

    /// <summary>Argument <paramref name="index"/> as a number, converting numeric strings.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (number expected, got T)".</exception>
    public readonly double CheckNumber(int index)
    {
        var value = this[index];
        if (!LuaOps.ToNumber(value, out var number))
        {
            ThrowTypeError(index, "number");
        }

        return number;
    }

    /// <summary>Argument <paramref name="index"/> as a number, or <paramref name="default"/> if it is nil or absent.</summary>
    public readonly double OptionalNumber(int index, double @default) =>
        this[index].IsNil ? @default : CheckNumber(index);

    /// <summary>
    /// Argument <paramref name="index"/> as an integer, truncating as PUC-Rio's <c>luaL_checkinteger</c> does on x86-64:
    /// NaN, infinities and anything out of range become the smallest 64-bit value.
    /// </summary>
    public readonly long CheckInteger(int index)
    {
        var number = CheckNumber(index);
        return number is >= -9223372036854775808.0 and < 9223372036854775808.0 ? (long)number : long.MinValue;
    }

    /// <summary>
    /// The number at <paramref name="index"/> as a C <c>int</c>, as PUC-Rio's <c>luaL_checkint</c> on x86-64 gives
    /// it: truncated to 64 bits (NaN, infinities and anything out of range become the smallest 64-bit value), then
    /// to its low 32 bits. So <c>2^32 + 1</c> is 1 and <c>1/0</c> is 0, which the library's range checks then reject.
    /// </summary>
    public readonly int CheckInt(int index) => unchecked((int)CheckInteger(index));

    /// <summary>
    /// Argument <paramref name="index"/> as <see cref="CheckInt"/> gives it, or <paramref name="default"/> if it is nil
    /// or absent (<c>luaL_optint</c>).
    /// </summary>
    public readonly int OptionalInt(int index, int @default) => this[index].IsNil ? @default : CheckInt(index);

    /// <summary>Argument <paramref name="index"/> as a string, converting numbers.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (string expected, got T)".</exception>
    public readonly LuaString CheckString(int index)
    {
        if (!LuaOps.ToStringCoerce(Engine, this[index], out var text))
        {
            ThrowTypeError(index, "string");
        }

        return text;
    }

    /// <summary>Argument <paramref name="index"/> as a table.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (table expected, got T)".</exception>
    public readonly LuaTable CheckTable(int index)
    {
        if (!this[index].TryGetTable(out var table))
        {
            ThrowTypeError(index, "table");
        }

        return table;
    }

    /// <summary>Argument <paramref name="index"/> as a function.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (function expected, got T)".</exception>
    public readonly LuaFunction CheckFunction(int index)
    {
        if (!this[index].TryGetFunction(out var function))
        {
            ThrowTypeError(index, "function");
        }

        return function;
    }

    /// <summary>
    /// Argument <paramref name="index"/> converted to <typeparamref name="T"/> as <see cref="LuaConvert{T}"/> does. That is
    /// stricter than the <c>Check…</c> methods, which convert between numbers and strings as Lua's own functions do.
    /// </summary>
    /// <remarks>Nil and an absent argument convert to a nullable value type such as <c>int?</c>.</remarks>
    /// <exception cref="LuaException">"bad argument #n to 'name' (number expected, got T)".</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> has no conversion.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly T Argument<T>(int index)
    {
        var value = this[index];
        if (!LuaConvert<T>.TryFromLua(Engine, value, out var result))
        {
            ThrowConversionError<T>(index);
        }

        Engine.KeepConverted(value, result);
        return result;
    }

    /// <summary>
    /// Argument <paramref name="index"/> converted by a marshaler, for generated code. An error in a table names the place
    /// in it.
    /// </summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' ('items[3]' is a string: a number was expected)".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly T Argument<T, TMarshaler>(int index)
        where TMarshaler : ILuaMarshaler<T> => Argument<T, TMarshaler>(index, notes: false, out _);

    /// <summary>The same, with what the conversion made if <paramref name="notes"/> is true.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly T Argument<T, TMarshaler>(int index, bool notes, out Made made)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(Engine);
        if (notes)
        {
            reading.BeginMade(holds: !ViewElement<T>.IsLua);
        }

        if (!TMarshaler.TryFromLua(ref reading, this[index], out var result))
        {
            ThrowConversionError(index, reading.Failure, TMarshaler.Expected);
        }

        reading.KeepResult(result);
        made = notes ? reading.EndMade(default, apart: false) : default;
        return result;
    }

    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    private readonly void ThrowConversionError<T>(int index) =>
        ThrowConversionError(index, LuaConvert<T>.Explain(Engine, this[index]), LuaConvert<T>.Expected(Engine));

    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    internal readonly void ThrowConversionError(int index, ReadingFailure? failure, string expected)
    {
        if (failure is { IsInside: true })
        {
            ThrowArgumentError(index, failure.Describe(""));
        }

        ThrowConversionError(index, failure?.Expected ?? expected);
    }

    /// <summary>
    /// Throws the error of an argument that a conversion refused. It is <see cref="ThrowTypeError"/> with the conversion's
    /// own text, such as "a number", without its article, as Lua's messages have it.
    /// </summary>
    [DoesNotReturn]
    public readonly void ThrowConversionError(int index, string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ThrowTypeError(index, expected.StartsWith("a ", StringComparison.Ordinal) ? expected[2..] : expected);
    }

    /// <summary>Raises "value expected" if argument <paramref name="index"/> is absent (luaL_checkany).</summary>
    public readonly LuaValue CheckAny(int index)
    {
        if (index >= ArgumentCount)
        {
            ThrowArgumentError(index, "value expected");
        }

        return this[index];
    }

    /// <summary>Throws "bad argument #n to 'name' (expected expected, got T)" for argument <paramref name="index"/>.</summary>
    [DoesNotReturn]
    public readonly void ThrowTypeError(int index, string expected) =>
        ThrowArgumentError(index, $"{expected} expected, got {(index < ArgumentCount ? this[index].TypeName : "no value")}");

    /// <summary>Throws "bad argument #n to 'name' (message)" for argument <paramref name="index"/> (luaL_argerror).</summary>
    [DoesNotReturn]
    public readonly void ThrowArgumentError(int index, string message) =>
        LuaErrors.BadArgument(_thread, index, message);

    /// <summary>The stack slot of the first argument.</summary>
    internal readonly int ArgumentBase => _args;

    /// <summary>
    /// Throws a Lua error with <paramref name="message"/>, prefixed by the calling Lua function's position (luaL_error).
    /// <see cref="Raise(LuaString, int)"/> is much cheaper where Lua code catches the error.
    /// </summary>
    [DoesNotReturn]
    public readonly void ThrowError(string message) => LuaErrors.FromHost(_thread, message);

    /// <summary>
    /// Throws <paramref name="message"/> as a Lua error, prefixed by the position <paramref name="level"/> names, as
    /// <c>error(message, level)</c> does: 1 is the function that called this one, 0 adds nothing. The message keeps its
    /// bytes, UTF-8 or not.
    /// </summary>
    [DoesNotReturn]
    public readonly void ThrowError(LuaString message, int level = 1)
    {
        ArgumentNullException.ThrowIfNull(message);
        throw new LuaException(Positioned(message, level));
    }

    /// <summary>Calls a Lua value from this function, passing results and errors through both ways.</summary>
    /// <remarks>
    /// This runs a nested interpreter loop, which counts against <see cref="LuaEngineOptions.MaxNesting"/>.
    /// <see cref="CallThen"/> calls without one.
    /// </remarks>
    /// <returns>The number of results, copied into <paramref name="results"/> as far as it holds them.</returns>
    public readonly int Call(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results) =>
        Engine.Call(function, arguments, results);

    /// <summary>
    /// The error object for a function that catches <paramref name="error"/> and returns it as a result, as PUC-Rio's
    /// <c>lua_load</c> does: what the handler of the <c>xpcall</c> around this function made of it, or, if a <c>pcall</c>
    /// or nothing is around it, <see cref="LuaException.Value"/>.
    /// </summary>
    /// <remarks>
    /// The handler runs at most once per error. An error a nested <see cref="Call"/> raised in Lua code has already been
    /// through it, while the frames it came from were in place.
    /// </remarks>
    public readonly LuaValue CaughtValue(LuaException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Interpreter.RunOuterHandler(_thread, _thread.Depth, error.In(_thread.Engine));
    }

    /// <summary>
    /// What a function returns after asking for something with <see cref="CallThen"/>, <see cref="CallProtectedThen"/>,
    /// <see cref="Yield"/>, <see cref="CollectThen"/> or <see cref="Raise(LuaValue)"/>:
    /// <c>return context.CallThen(f, args, then);</c>. Not a result count.
    /// </summary>
    public const int Continue = int.MinValue;

    /// <summary>
    /// Asks for <paramref name="function"/> to be called with <paramref name="arguments"/> once this function returns
    /// <see cref="Continue"/>, and for <paramref name="then"/> to run in this function's place with the results. The
    /// interpreter makes the call in its own loop, so no .NET call nests and a Lua callee meets the ordinary depth
    /// limit. An error in the call passes through this function as usual.
    /// </summary>
    /// <remarks>
    /// Values pushed before this call stay where they are. When <paramref name="then"/> runs, the call's results are
    /// the last <c>count</c> values pushed, above them; it returns a result count, as a host function does, or asks for
    /// another call. Use a static lambda: a delegate that captures allocates.
    /// </remarks>
    /// <returns><see cref="Continue"/>, which this function must return.</returns>
    // engine R3.
    public readonly int CallThen(LuaValue function, ReadOnlySpan<LuaValue> arguments, LuaContinuation then) =>
        Request(function, arguments, then, protect: false, handler: default);

    /// <summary>
    /// As <see cref="CallThen"/>, but an error in the call stops there: <paramref name="then"/> runs with
    /// <c>succeeded</c> false and the error value as the one result. With <paramref name="handler"/>, the handler
    /// runs first, with the error and while the failed calls are still on the stack, and its result is the value, as
    /// <c>xpcall</c>'s.
    /// </summary>
    /// <returns><see cref="Continue"/>, which this function must return.</returns>
    public readonly int CallProtectedThen(LuaValue function, ReadOnlySpan<LuaValue> arguments, LuaContinuation then, LuaValue handler = default) =>
        Request(function, arguments, then, protect: true, handler);

    private readonly int Request(LuaValue function, ReadOnlySpan<LuaValue> arguments, LuaContinuation then, bool protect, LuaValue handler)
    {
        ArgumentNullException.ThrowIfNull(then);
        var thread = _thread;
        ThrowIfPending(thread);
        var hasHandler = !handler.IsNil;
        var top = Reserve(thread, (hasHandler ? 1 : 0) + 1 + arguments.Length, Interpreter.MinStack);
        var func = top + (hasHandler ? 1 : 0);
        var stack = thread.Stack;
        if (hasHandler)
        {
            stack[top] = handler;
        }

        stack[func] = function;
        arguments.CopyTo(stack.AsSpan(func + 1));
        thread.Top = func + 1 + arguments.Length;
        thread.PendingThen = then;
        thread.PendingFunc = func;
        thread.PendingArgs = arguments.Length;
        thread.PendingProtected = protect;
        thread.PendingHandler = hasHandler;
        thread.Pending = PendingKind.Call;
        return Continue;
    }

    /// <summary>
    /// Asks for a collection, as <see cref="LuaEngine.Collect"/> makes, once this function returns <see cref="Continue"/>, and
    /// for <paramref name="then"/> to run in this function's place after it, with no values. An error in a <c>__gc</c> that
    /// the collection runs goes to <see cref="LuaEngineOptions.HandlerError"/>. With none set, or if
    /// <paramref name="raiseErrors"/> is true, it passes through this function.
    /// </summary>
    /// <remarks>Values pushed before this call stay where they are.</remarks>
    /// <returns><see cref="Continue"/>, which this function must return.</returns>
    public readonly int CollectThen(LuaContinuation then, bool raiseErrors = false)
    {
        ArgumentNullException.ThrowIfNull(then);
        var thread = _thread;
        ThrowIfPending(thread);
        thread.PendingThen = then;
        thread.PendingRaise = raiseErrors;
        thread.Pending = PendingKind.Collect;
        return Continue;
    }

    /// <summary>
    /// Raises <paramref name="error"/>, any value, as it is, once this function returns <see cref="Continue"/>:
    /// <c>return context.Raise(value);</c>. A script sees the same as when the function throws a
    /// <see cref="LuaException"/>, but a <c>pcall</c>, <c>xpcall</c> or <see cref="CallProtectedThen"/> in the same run of
    /// Lua code catches it without a .NET exception, which is many times cheaper and allocates nothing. Where nothing
    /// there catches it, it is thrown.
    /// </summary>
    /// <remarks>
    /// The function must not call Lua between this and its return, for example in a <c>finally</c> block: the request is
    /// still pending then. Throw instead.
    /// </remarks>
    /// <returns><see cref="Continue"/>, which this function must return.</returns>
    public readonly int Raise(LuaValue error)
    {
        var thread = _thread;
        ThrowIfPending(thread);
        thread.Pending = PendingKind.Error;
        thread.RaisedError = error;
        return Continue;
    }

    /// <summary>
    /// As <see cref="Raise(LuaValue)"/>, with <paramref name="message"/> prefixed by the position
    /// <paramref name="level"/> names, as <see cref="ThrowError(LuaString, int)"/> does.
    /// </summary>
    /// <returns><see cref="Continue"/>, which this function must return.</returns>
    public readonly int Raise(LuaString message, int level)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Raise(Positioned(message, level));
    }

    private readonly LuaValue Positioned(LuaString message, int level) =>
        level > 0 ? LuaErrors.AtLevel(_thread, level, message) : message;

    private static void ThrowIfPending(LuaThread thread)
    {
        if (thread.Pending != PendingKind.None)
        {
            throw new InvalidOperationException("A call, a yield or an error is already pending: return LuaCallContext.Continue.");
        }
    }

    /// <summary>
    /// Yields <paramref name="values"/> from the coroutine that called this function, and names
    /// <paramref name="then"/> to run in this function's place when it is resumed, with the resume's values as the last
    /// <c>count</c> values pushed. Values pushed before this call stay where they are, so they can carry the
    /// function's state to <paramref name="then"/>, which returns a result count, or yields or calls again.
    /// </summary>
    /// <remarks>
    /// Outside a coroutine, or while .NET code on this coroutine waits for a Lua call to return, the yield raises
    /// "attempt to yield across a .NET call boundary" once this function returns, which a script can catch.
    /// <c>succeeded</c> is always true for a resume. Use a static lambda: a delegate that captures allocates.
    /// </remarks>
    /// <returns><see cref="Continue"/>, which this function must return.</returns>
    public readonly int Yield(ReadOnlySpan<LuaValue> values, LuaContinuation then)
    {
        ArgumentNullException.ThrowIfNull(then);
        var thread = _thread;
        ThrowIfPending(thread);
        var top = Reserve(thread, values.Length, Interpreter.MinStack);
        values.CopyTo(thread.Stack.AsSpan(top));
        thread.Top = top + values.Length;
        thread.PendingThen = then;
        thread.PendingFunc = top;
        thread.PendingArgs = values.Length;
        thread.PendingProtected = false;
        thread.PendingHandler = false;
        thread.Pending = PendingKind.Yield;
        return Continue;
    }

    /// <summary>
    /// Resumes <paramref name="coroutine"/> with <paramref name="arguments"/>, as <c>coroutine.resume</c> does, and
    /// pushes the values it yields or returns; <see cref="LuaResumeResult.Count"/> says how many. A failure pushes
    /// nothing: its error is in the result.
    /// </summary>
    /// <remarks>The resume is a nested call, which counts against <see cref="LuaEngineOptions.MaxNesting"/>.</remarks>
    public readonly LuaResumeResult Resume(LuaThread coroutine, ReadOnlySpan<LuaValue> arguments)
    {
        ArgumentNullException.ThrowIfNull(coroutine);
        if (coroutine.IsMain || coroutine.Engine != _thread.Engine)
        {
            throw new ArgumentException("Not a coroutine of this engine.", nameof(coroutine));
        }

        var kind = Coroutines.Resume(coroutine, arguments, out var error, out var exception);
        var count = coroutine.ResultCount;
        TakeResults(_thread, coroutine, count);
        return new LuaResumeResult(kind, count, error, exception);
    }

    // Pushes the count values a resumed coroutine left, and releases them there even if the stack can't grow. Apart from
    // Resume, so that Resume has no try and can be inlined: its result is then written only once (D-083).
    private static void TakeResults(LuaThread thread, LuaThread coroutine, int count)
    {
        try
        {
            if (count > 0)
            {
                var top = Reserve(thread, count, Interpreter.MinStack);
                coroutine.Stack.AsSpan(coroutine.ResultBase, count).CopyTo(thread.Stack.AsSpan(top));
                thread.Top = top + count;
            }
        }
        finally
        {
            Coroutines.ReleaseResults(coroutine);
        }
    }

    /// <summary>
    /// <c><paramref name="value"/>[<paramref name="key"/>]</c> as a script's indexing gives it, through <c>__index</c>
    /// (luaV_gettable). A function metamethod runs as a nested call, counted against
    /// <see cref="LuaEngineOptions.MaxNesting"/>.
    /// </summary>
    /// <exception cref="LuaException">"attempt to index a T value", "loop in gettable", or the metamethod's error.</exception>
    public readonly LuaValue Index(LuaValue value, LuaValue key)
    {
        LuaOps.Index(_thread, value, key, register: -1, frames: false, out var result);
        return result;
    }

    /// <summary>
    /// <c><paramref name="a"/> &lt; <paramref name="b"/></c> as a script's comparison gives it (luaV_lessthan): numbers,
    /// strings by their bytes, or a shared <c>__lt</c>. A function metamethod runs as a nested call, counted against
    /// <see cref="LuaEngineOptions.MaxNesting"/>.
    /// </summary>
    /// <exception cref="LuaException">"attempt to compare T1 with T2", or the metamethod's error.</exception>
    public readonly bool LessThan(LuaValue a, LuaValue b)
    {
        LuaOps.LessThan(_thread, a, b, frames: false, out var result);
        return result;
    }

    /// <summary>Argument <paramref name="index"/> as a thread.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (coroutine expected, got T)".</exception>
    public readonly LuaThread CheckThread(int index)
    {
        if (!this[index].TryGetThread(out var thread))
        {
            ThrowTypeError(index, "coroutine");
        }

        return thread;
    }

    /// <summary>
    /// Whether <see cref="Yield"/> called here would suspend rather than raise "attempt to yield across a .NET call
    /// boundary": this thread is a coroutine, and no .NET code on it waits for a Lua call to return. LuaJIT's
    /// <c>coroutine.isyieldable</c>.
    /// </summary>
    // D-069.
    public readonly bool IsYieldable => _thread.CanYield;

    /// <summary>How many values this function has pushed (above its arguments).</summary>
    public readonly int PushedCount => _thread.Top - _args - ArgumentCount;

    /// <summary>Removes the last <paramref name="count"/> values pushed.</summary>
    public readonly void Pop(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, PushedCount);
        var top = _thread.Top - count;
        _thread.ClearSlots(top, _thread.Top);
        _thread.Top = top;
    }

    /// <summary>
    /// The function running at <paramref name="level"/> of this thread's calls: level 0 is this function, 1 its caller
    /// (lua_getstack). Levels count tail calls, and the <c>pcall</c> below each protected call, as Lua 5.1's do.
    /// </summary>
    /// <remarks>As <see cref="LuaThread.GetLevel"/> on this thread, without making the thread visible.</remarks>
    public readonly LuaCallLevel GetLevel(int level) => LuaCallLevel.At(_thread, level);

    /// <summary>Sets the hook of the thread running this call, as <see cref="LuaThread.SetHook"/> does.</summary>
    /// <remarks>Doesn't make the thread visible, as reading <see cref="Thread"/> would.</remarks>
    public readonly void SetHook(LuaValue function, LuaHookMask mask, int count = 0, bool inherited = true) =>
        _thread.SetHook(function, mask, count, inherited);

    /// <summary>The hook of the thread running this call, as <see cref="LuaThread.GetHook"/> reports it.</summary>
    public readonly LuaHook GetHook() => _thread.GetHook();

    /// <summary>
    /// The traceback of the thread running this call, as <see cref="LuaEngine.Traceback"/> gives it: level 0 is this
    /// function. Unlike reading <see cref="Thread"/>, it doesn't make the thread visible, so a coroutine that asks can
    /// still be reused.
    /// </summary>
    public readonly string Traceback(string? message = null, int level = 0)
    {
        var text = LuaErrors.Traceback(_thread, level);
        return message is null ? text : message + "\n" + text;
    }

    /// <summary>The last <paramref name="count"/> values pushed: in a continuation, the results of the call.</summary>
    public readonly ReadOnlySpan<LuaValue> Pushed(int count)
    {
        var top = _thread.Top;
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, top - _args);
        return _thread.Stack.AsSpan(top - count, count);
    }
}

/// <summary>
/// The rest of a .NET function, after a call it asked for with <see cref="LuaCallContext.CallThen"/>.
/// </summary>
/// <param name="context">The same call as before: its arguments, and the values pushed so far.</param>
/// <param name="succeeded">False only for a protected call that failed.</param>
/// <param name="count">How many results the call left, as the last values pushed: the error value alone, if it failed.</param>
/// <returns>The number of results, which are the last values pushed, or <see cref="LuaCallContext.Continue"/>.</returns>
public delegate int LuaContinuation(ref LuaCallContext context, bool succeeded, int count);

/// <summary>A <see cref="LuaHostFunction"/> as a Lua value, with the name it reports in messages.</summary>
internal class HostFunction : LuaFunction
{
    public HostFunction(string name, LuaHostFunction body, HostFunctionKind kind = HostFunctionKind.Plain)
    {
        Name = name;
        Body = body;
        Kind = kind;
    }

    /// <summary>The name in messages: <c>bad argument #1 to 'name'</c>.</summary>
    public string Name { get; }

    /// <summary>The .NET code.</summary>
    public LuaHostFunction Body { get; }

    /// <summary>Whether the interpreter treats a call to it specially, as a protected call.</summary>
    public HostFunctionKind Kind { get; }

    /// <summary>The last trace that visited this function (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;
}

/// <summary>What a .NET function asked for before returning <see cref="LuaCallContext.Continue"/>.</summary>
internal enum PendingKind : byte
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>A call: <see cref="LuaCallContext.CallThen"/> or <see cref="LuaCallContext.CallProtectedThen"/>.</summary>
    Call,

    /// <summary><see cref="LuaCallContext.Yield"/>.</summary>
    Yield,

    /// <summary><see cref="LuaCallContext.Raise(LuaValue)"/>.</summary>
    Error,

    /// <summary><see cref="LuaCallContext.CollectThen"/>.</summary>
    Collect,
}

/// <summary>Why a loop leaves with every frame in place (<see cref="LuaThread.Leaving"/>).</summary>
internal enum LeaveReason : byte
{
    /// <summary>It doesn't.</summary>
    None,

    /// <summary>
    /// A yield, from the moment it is made until the next resume. The frame on top is the .NET function that yielded, its
    /// <see cref="CallInfo.Pc"/> the slot where the resume's values go, and every loop up to the resume leaves.
    /// </summary>
    Yield,

    /// <summary>
    /// An error a .NET function raised (<see cref="LuaCallContext.Raise(LuaValue)"/>), whose value is
    /// <see cref="LuaThread.RaisedError"/>. The function's frame is on top, and a protected frame that catches the error
    /// is in the same loop, which unwinds to it.
    /// </summary>
    Error,

    /// <summary>
    /// A collection that the .NET function on top waits for (<see cref="LuaCallContext.CollectThen"/>). The loop runs it, and
    /// goes on with the function.
    /// </summary>
    Collect,
}

/// <summary>.NET functions the interpreter runs as frames rather than as calls (design D3).</summary>
internal enum HostFunctionKind : byte
{
    /// <summary>An ordinary call.</summary>
    Plain,

    /// <summary><c>pcall(f, ...)</c>: <c>f</c> runs in a protected frame.</summary>
    ProtectedCall,

    /// <summary><c>xpcall(f, handler)</c>: <c>f</c> runs in a protected frame with an error handler.</summary>
    ProtectedCallWithHandler,
}
