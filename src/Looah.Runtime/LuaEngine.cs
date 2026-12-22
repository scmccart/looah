using System.Text;
using Looah.Frontend;

namespace Looah;

/// <summary>
/// A Lua state: globals, metatables, strings and limits of its own, shared with no other engine (design D5). Not
/// thread-safe: one .NET thread at a time may use it; <see cref="LuaEngineOptions.CheckedMode"/> detects misuse.
/// </summary>
/// <remarks>
/// A new engine is empty: no standard library, and nothing that reaches outside it (safe by default). The base library
/// and the other libraries are opted into by the host.
/// </remarks>
public sealed class LuaEngine
{
    /// <summary>Frames an error handler may use beyond <see cref="LuaEngineOptions.MaxCallDepth"/>, so it can run after a stack overflow.</summary>
    internal const int HandlerReserve = 256;

    private readonly LuaTable?[] _typeMetatables = new LuaTable?[8];
    private int _nesting;
    private int _owner;
    private int _entries;

    /// <summary>Creates an engine with <paramref name="options"/>, or the defaults.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A limit is too small to run anything.</exception>
    public LuaEngine(LuaEngineOptions? options = null)
    {
        Options = options ?? new LuaEngineOptions();
        Options.Validate();
        Strings = new StringCache(maxLength: Options.MaxStringLength);
        Shapes = new ShapeTree();
        NameN = Strings.Pin("n"u8, owner: null);
        Globals = new LuaTable(Shapes);
        MainThread = new LuaThread(this);
    }

    /// <summary>The engine's limits and modes.</summary>
    public LuaEngineOptions Options { get; }

    /// <summary>The global table: the environment of chunks loaded without one.</summary>
    public LuaTable Globals { get; }

    internal StringCache Strings { get; }

    internal ShapeTree Shapes { get; }

    internal LuaThread MainThread { get; }

    /// <summary>The string "n", the count field of <c>arg</c> tables.</summary>
    internal LuaString NameN { get; }

    /// <summary>Loads Lua source text, encoded as UTF-8.</summary>
    /// <inheritdoc cref="Load(ReadOnlyMemory{byte}, string, LuaTable?)"/>
    public LuaLoadResult Load(string source, string chunkName, LuaTable? environment = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Load(Encoding.UTF8.GetBytes(source), chunkName, environment);
    }

    /// <summary>Compiles a chunk into a function, without running it.</summary>
    /// <param name="source">The source bytes. Precompiled code (starting with byte 1B) is refused.</param>
    /// <param name="chunkName">The name messages use: <c>@file.lua</c> for a file, <c>=name</c> as written, or source text.</param>
    /// <param name="environment">The table the chunk's globals live in; the engine's <see cref="Globals"/> if null.</param>
    /// <returns>The function, or why the chunk was rejected. Bad source never throws.</returns>
    public LuaLoadResult Load(ReadOnlyMemory<byte> source, string chunkName, LuaTable? environment = null)
    {
        ArgumentNullException.ThrowIfNull(chunkName);
        EnterChecked();
        try
        {
            if (!source.IsEmpty && source.Span[0] == 0x1B)
            {
                var id = Encoding.UTF8.GetString(Frontend.Diagnostics.LuaDiagnostic.ChunkId(chunkName, 60));
                return new LuaLoadResult.Rejected(id + ": attempt to load a binary chunk", chunkName, 0);
            }

            switch (LuaCompiler.Compile(source, chunkName))
            {
                case CompileResult.Compiled compiled:
                    var proto = LuaProto.Load(compiled.Main, Strings, new object());
                    return new LuaLoadResult.Loaded(new LuaClosure(proto, environment ?? Globals, []));
                case CompileResult.Rejected rejected:
                    return new LuaLoadResult.Rejected(rejected.Error.Message, chunkName, rejected.Error.Line);
                default:
                    throw new System.Diagnostics.UnreachableException();
            }
        }
        finally
        {
            ExitChecked();
        }
    }

    /// <summary>Makes a .NET function callable from Lua.</summary>
    /// <param name="name">The name its error messages use, as in <c>bad argument #1 to 'name'</c>.</param>
    /// <param name="body">The function.</param>
    public LuaFunction CreateFunction(string name, LuaHostFunction body)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(body);
        return new HostFunction(name, body);
    }

    /// <summary>Makes an empty table.</summary>
    public LuaTable CreateTable(int arrayCount = 0, int recordCount = 0) => new(Shapes, arrayCount, recordCount);

    /// <summary>Makes a string, shared with equal strings the engine already has.</summary>
    public LuaString CreateString(string text) => Strings.Get(text);

    /// <summary>Makes a string from bytes, shared with equal strings the engine already has.</summary>
    public LuaString CreateString(ReadOnlySpan<byte> bytes) => Strings.Get(bytes);

    /// <summary>The metatable all values of <paramref name="type"/> share (all but tables and userdata), or null.</summary>
    public LuaTable? GetTypeMetatable(LuaType type) => type is LuaType.Table or LuaType.Userdata ? null : _typeMetatables[(int)type];

    /// <summary>Sets the metatable all values of <paramref name="type"/> share, such as strings' (§2.8).</summary>
    /// <exception cref="ArgumentException"><paramref name="type"/> is table or userdata, whose values have their own.</exception>
    public void SetTypeMetatable(LuaType type, LuaTable? metatable)
    {
        if (type is LuaType.Table or LuaType.Userdata)
        {
            throw new ArgumentException("Tables and userdata have metatables of their own.", nameof(type));
        }

        _typeMetatables[(int)type] = metatable;
    }

    /// <summary>The shared metatable of a type, for values without one of their own.</summary>
    internal LuaTable? TypeMetatable(LuaType type) => _typeMetatables[(int)type];

    /// <summary>Calls a Lua value and returns its first result, or nil.</summary>
    /// <exception cref="LuaException">The call raised a Lua error; <see cref="LuaException.LuaTraceback"/> says where.</exception>
    public LuaValue Call(LuaValue function, params ReadOnlySpan<LuaValue> arguments)
    {
        LuaValue result = default;
        Call(function, arguments, new Span<LuaValue>(ref result));
        return result;
    }

    /// <summary>Calls a Lua value, copying as many results as fit into <paramref name="results"/>.</summary>
    /// <returns>How many results there were, which may be more than <paramref name="results"/> holds.</returns>
    /// <exception cref="LuaException">The call raised a Lua error; <see cref="LuaException.LuaTraceback"/> says where.</exception>
    public int Call(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results)
    {
        EnterChecked();
        var thread = MainThread;
        var depth = thread.Depth;
        var top = thread.Top;
        var func = Interpreter.ScratchSlot(thread);
        try
        {
            var count = CallCore(thread, func, function, arguments);
            thread.Stack.AsSpan(func, Math.Min(count, results.Length)).CopyTo(results);
            return count;
        }
        catch (LuaException e) when (AttachTraceback(thread, depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            Reset(thread, depth, top, func);
            ExitChecked();
        }
    }

    /// <summary>
    /// Calls a Lua value in protected mode, as <c>pcall</c> (or <c>xpcall</c>, with a handler) does: a Lua error is
    /// returned, not thrown. Errors that aren't Lua errors, which are looah bugs, still throw (types-and-errors R6).
    /// </summary>
    /// <param name="function">The value to call.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="results">Where its results go, as far as it holds them.</param>
    /// <param name="handler">
    /// Called with the error object, before the stack unwinds, if not nil; what it returns becomes the error.
    /// </param>
    public LuaCallResult TryCall(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results, LuaValue handler = default)
    {
        EnterChecked();
        var thread = MainThread;
        var depth = thread.Depth;
        var top = thread.Top;
        var func = Interpreter.ScratchSlot(thread);
        try
        {
            LuaException? error;
            try
            {
                var count = CallCore(thread, func, function, arguments);
                thread.Stack.AsSpan(func, Math.Min(count, results.Length)).CopyTo(results);
                return new LuaCallResult(count);
            }
            catch (LuaException e) when (!AttachTraceback(thread, depth, e))
            {
                error = e;
            }

            // This call's frames are still in place, so the handler sees where the error happened. (Frames of a nested
            // call from .NET inside it are gone by now; an xpcall inside Lua sees those too.)
            var value = Interpreter.HandledValue(thread, error, handler, func);
            return new LuaCallResult(error, value);
        }
        finally
        {
            Reset(thread, depth, top, func);
            ExitChecked();
        }
    }

    // Puts the function and arguments at func, calls it for all results, and returns their count; they start at func.
    private static int CallCore(LuaThread thread, int func, LuaValue function, ReadOnlySpan<LuaValue> arguments)
    {
        thread.EnsureStack(func + 1 + arguments.Length + Interpreter.MinStack);
        var stack = thread.Stack;
        stack[func] = function;
        arguments.CopyTo(stack.AsSpan(func + 1));
        thread.Top = func + 1 + arguments.Length;
        Interpreter.CallAt(thread, func, arguments.Length, -1);
        return thread.Top - func;
    }

    // An exception filter, so it runs before anything unwinds, while every frame the error passed is in place. Only the
    // outermost entry makes the traceback: an error caught inside the engine never pays for one (design D3).
    private static bool AttachTraceback(LuaThread thread, int depth, LuaException e)
    {
        if (depth < 0)
        {
            e.LuaTraceback ??= LuaErrors.Traceback(thread);
        }

        return false;
    }

    // A stack this large is given back when the outermost call returns (engine R4): one deep recursion shouldn't keep
    // its peak for the engine's life.
    private const int ShrinkAbove = 64 * 1024;

    // Drops what a call from .NET left above its entry: frames an error abandoned, open upvalues, and dead values.
    private static void Reset(LuaThread thread, int depth, int top, int func)
    {
        var end = thread.Top;
        for (var d = depth + 1; d <= thread.Depth; d++)
        {
            end = Math.Max(end, thread.Frames[d].Top);
        }

        thread.CloseUpvalues(func);
        thread.Depth = depth;
        thread.ClearSlots(func, Math.Max(end, func + 1));
        thread.Top = top;
        thread.TrimFrames();
        if (depth < 0)
        {
            thread.Fault = null;
            if (thread.Stack.Length > ShrinkAbove && thread.OpenUpvalues is null)
            {
                thread.ShrinkStack(top);
            }
        }
    }

    /// <summary>
    /// Counts a .NET-to-Lua re-entry against <see cref="LuaEngineOptions.MaxNesting"/> and the .NET stack, raising
    /// "C stack overflow" past either (engine R3).
    /// </summary>
    internal void EnterNested(LuaThread thread)
    {
        if (_nesting >= Options.MaxNesting + (thread.HandlerDepth > 0 ? 8 : 0)
            || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            if (thread.HandlerDepth > 0)
            {
                LuaErrors.ErrorInErrorHandling();
            }

            LuaErrors.CStackOverflow(thread);
        }

        _nesting++;
    }

    internal void LeaveNested() => _nesting--;

    /// <summary>Makes <c>pcall</c> or <c>xpcall</c>, which the interpreter runs as protected frames rather than .NET calls.</summary>
    internal LuaFunction CreateProtectedCall(bool withHandler) =>
        withHandler
            ? new HostFunction("xpcall", static (ref c) => Interpreter.ProtectedCallBody(ref c, withHandler: true), HostFunctionKind.ProtectedCallWithHandler)
            : new HostFunction("pcall", static (ref c) => Interpreter.ProtectedCallBody(ref c, withHandler: false), HostFunctionKind.ProtectedCall);

    private void EnterChecked()
    {
        if (!Options.CheckedMode)
        {
            return;
        }

        var id = Environment.CurrentManagedThreadId;
        var owner = Interlocked.CompareExchange(ref _owner, id, 0);
        if (owner != 0 && owner != id)
        {
            throw new InvalidOperationException("The Lua engine is in use on another thread. Engines are not thread-safe.");
        }

        _entries++;
    }

    private void ExitChecked()
    {
        if (Options.CheckedMode && --_entries == 0)
        {
            Volatile.Write(ref _owner, 0);
        }
    }
}
