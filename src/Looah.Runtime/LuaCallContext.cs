using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// A .NET function that Lua can call (design D5, D-026). It reads its arguments from <paramref name="context"/>,
/// pushes its results with <see cref="LuaCallContext.Return(LuaValue)"/> or <see cref="LuaCallContext.Push"/>, and
/// returns how many it pushed.
/// </summary>
/// <param name="context">The call: arguments, results and the engine.</param>
/// <returns>The number of results, which are the last values pushed.</returns>
public delegate int LuaHostFunction(ref LuaCallContext context);

/// <summary>
/// A call from Lua to a .NET function: its arguments, a place for its results, and the engine (design D5, D-026).
/// Valid only during the call.
/// </summary>
/// <remarks>
/// Arguments are numbered from 0, so <c>context[0]</c> is Lua's first argument; messages count from 1, as Lua's do.
/// The checking methods raise Lua errors worded as PUC-Rio's auxiliary library words them, such as
/// <c>bad argument #1 to 'spawn' (number expected, got string)</c>.
/// </remarks>
public ref struct LuaCallContext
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

    /// <summary>The thread running the call.</summary>
    public readonly LuaThread Thread => _thread;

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
        var top = thread.Top;
        if ((long)top + values.Length > thread.Engine.Options.MaxStackSlots)
        {
            LuaErrors.FromHost(thread, "stack overflow");
        }

        thread.EnsureStack(top + values.Length);
        values.CopyTo(thread.Stack.AsSpan(top));
        thread.Top = top + values.Length;
        return values.Length;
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
        var top = thread.Top;
        if ((long)top + count > thread.Engine.Options.MaxStackSlots)
        {
            LuaErrors.FromHost(thread, "stack overflow");
        }

        thread.EnsureStack(top + count);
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
            TypeError(index, "number");
        }

        return number;
    }

    /// <summary>Argument <paramref name="index"/> as a number, or <paramref name="default"/> if it is nil or absent.</summary>
    public readonly double OptionalNumber(int index, double @default) =>
        this[index].IsNil ? @default : CheckNumber(index);

    /// <summary>Argument <paramref name="index"/> as an integer, truncating as Lua 5.1's <c>luaL_checkinteger</c> does.</summary>
    public readonly long CheckInteger(int index)
    {
        var number = CheckNumber(index);
        return double.IsNaN(number) ? 0 : (long)number;
    }

    /// <summary>Argument <paramref name="index"/> as a string, converting numbers.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (string expected, got T)".</exception>
    public readonly LuaString CheckString(int index)
    {
        if (!LuaOps.ToStringCoerce(Engine, this[index], out var text))
        {
            TypeError(index, "string");
        }

        return text;
    }

    /// <summary>Argument <paramref name="index"/> as a table.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (table expected, got T)".</exception>
    public readonly LuaTable CheckTable(int index)
    {
        if (!this[index].TryGetTable(out var table))
        {
            TypeError(index, "table");
        }

        return table;
    }

    /// <summary>Argument <paramref name="index"/> as a function.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (function expected, got T)".</exception>
    public readonly LuaFunction CheckFunction(int index)
    {
        if (!this[index].TryGetFunction(out var function))
        {
            TypeError(index, "function");
        }

        return function;
    }

    /// <summary>Raises "value expected" if argument <paramref name="index"/> is absent (luaL_checkany).</summary>
    public readonly LuaValue CheckAny(int index)
    {
        if (index >= ArgumentCount)
        {
            ArgumentError(index, "value expected");
        }

        return this[index];
    }

    /// <summary>Raises "bad argument #n to 'name' (expected expected, got T)" for argument <paramref name="index"/>.</summary>
    [DoesNotReturn]
    public readonly void TypeError(int index, string expected) =>
        ArgumentError(index, $"{expected} expected, got {(index < ArgumentCount ? this[index].TypeName : "no value")}");

    /// <summary>Raises "bad argument #n to 'name' (message)" for argument <paramref name="index"/> (luaL_argerror).</summary>
    [DoesNotReturn]
    public readonly void ArgumentError(int index, string message) =>
        LuaErrors.FromHost(_thread, LuaErrors.BadArgument(_thread, index, message));

    /// <summary>The stack slot of the first argument.</summary>
    internal readonly int ArgumentBase => _args;

    /// <summary>Raises a Lua error with <paramref name="message"/>, prefixed by the calling Lua function's position (luaL_error).</summary>
    [DoesNotReturn]
    public readonly void Error(string message) => LuaErrors.FromHost(_thread, message);

    /// <summary>Calls a Lua value from this function, passing results and errors through both ways.</summary>
    /// <returns>The number of results, copied into <paramref name="results"/> as far as it holds them.</returns>
    public readonly int Call(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results) =>
        Engine.Call(function, arguments, results);
}

/// <summary>A <see cref="LuaHostFunction"/> as a Lua value, with the name it reports in messages.</summary>
internal sealed class HostFunction : LuaFunction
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
