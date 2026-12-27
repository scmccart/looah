using System.Text;
using Looah.Frontend;
using Looah.Frontend.Ir;

namespace Looah;

/// <summary>
/// A Lua state: globals, metatables, strings and limits of its own, shared with no other engine (design D5). Not
/// thread-safe: one .NET thread at a time may use it; <see cref="LuaEngineOptions.CheckedMode"/> detects misuse.
/// </summary>
/// <remarks>
/// A new engine is empty: no standard library, and nothing that reaches outside it (safe by default). The base library
/// and the other libraries are opted into by the host.
/// </remarks>
public sealed partial class LuaEngine : IDisposable
{
    /// <summary>Frames an error handler may use beyond <see cref="LuaEngineOptions.MaxCallDepth"/>, so it can run after a stack overflow.</summary>
    internal const int HandlerReserve = 256;

    /// <summary>
    /// Nesting levels, frames and stack slots a running hook may use beyond <see cref="LuaEngineOptions.MaxNesting"/>,
    /// <see cref="LuaEngineOptions.MaxCallDepth"/> and <see cref="LuaEngineOptions.MaxStackSlots"/>, so a script can't
    /// refuse a host's hook (an instruction budget) by running at a limit (D-075). Bounded: a hook never runs inside
    /// itself (<see cref="LuaThread.InHook"/>). The slots cover the hook call's own (the limit's slack of 16, the call
    /// and its arguments, <see cref="Interpreter.MinStack"/>) and a Lua hook's registers.
    /// </summary>
    internal const int HookNestingReserve = 4, HookFrameReserve = 8, HookStackReserve = 320;

    private readonly LuaTable?[] _typeMetatables = new LuaTable?[8];
    private readonly List<IDisposable> _owned = [];
    private bool _disposed;
    private int _nesting;
    private int _owner;
    private int _entries;

    /// <summary>Creates an engine with <paramref name="options"/>, or the defaults.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A limit is too small to run anything.</exception>
    public LuaEngine(LuaEngineOptions? options = null)
    {
        Options = options ?? new LuaEngineOptions();
        Options.Validate();
        Memory = new MemoryBudget(this, Options.MaxMemory);
        Strings = new StringCache(maxLength: Options.MaxStringLength) { Memory = Memory };
        Shapes = new ShapeTree { Memory = Memory };
        Growth = new HostGrowth(this);
        if (Options.Compiler is { } compiler)
        {
            RunsCompiled = true;
            CallHeat = compiler.CallHeat;
            CompiledRoom = new CompiledRoom(compiler.CodeLimit);
        }

        NameN = Strings.Pin("n"u8, owner: null);
        Globals = new LuaTable(Shapes);
        MainThread = new LuaThread(this);
        Current = MainThread;
        Random = new LuaRandom(Options.RandomSeed);
    }

    // The roots of a measurement; library state is added through AddMemoryHolder.
    internal void MeasureRoots(MemoryTrace trace)
    {
        trace.Mark(Globals);
        foreach (var metatable in _typeMetatables)
        {
            trace.Mark(metatable);
        }

        trace.Mark(MainThread);
        trace.Mark(Current);   // and, through Resumer, every thread waiting on it
        trace.Mark(NameN);
        foreach (var spare in _spareThreads)
        {
            trace.Mark(spare);
        }

        foreach (var binding in _bindings)
        {
            binding?.MeasureMemory(trace);
        }

        Growth.MeasureMemory(trace);
        Kept.MeasureMemory(trace, Memory.Max);
        Handlers.MeasureMemory(trace);
        Subscriptions.MeasureMemory(trace);
    }

    // An id tostring gave: about two slots of the store and a weak handle. Charged by the id, not as the store grows, and
    // counted for objects still reached, since when .NET drops the others isn't the script's doing.
    private const int ObjectIdSize = (2 * WeakStore.EntrySize) + WeakStore.HandleSize;

    /// <summary>The size of the ids of what <paramref name="trace"/> has reached. Call it once everything is marked.</summary>
    internal long MeasureIds(MemoryTrace trace) => _ids is { } ids ? (long)ids.CountKeys(trace) * ObjectIdSize : 0;

    /// <summary>
    /// Whether a script is running, or a .NET function one called: then an allocation can be refused (R4). Calls made
    /// from a host's own code, with no call into Lua around them, aren't a script's.
    /// </summary>
    internal bool IsRunning => Current.Depth >= 0 || !Current.IsMain;

    /// <summary>
    /// Counts <paramref name="bytes"/> a library or host function is about to allocate for a script against
    /// <see cref="LuaEngineOptions.MaxMemory"/>. What it then keeps must be reachable through an
    /// <see cref="ILuaMemoryHolder"/>, or the next measurement forgets it.
    /// </summary>
    /// <exception cref="LuaException">"not enough memory", only while a script runs.</exception>
    public void ChargeMemory(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        Memory.Charge(bytes);
    }

    /// <summary>Adds an object that holds Lua values or script-made buffers for as long as the engine lives.</summary>
    public void AddMemoryHolder(ILuaMemoryHolder holder)
    {
        ArgumentNullException.ThrowIfNull(holder);
        Memory.AddHolder(holder);
    }

    /// <summary>
    /// Measures the memory the engine's scripts hold, in bytes, by visiting everything they can reach. A host can call
    /// it at a quiet moment, such as a loading screen: the next measurement the engine makes by itself is then a whole
    /// budget's worth of allocations away. After the host has let go of much that scripts gave it, a call also lets the
    /// engine have .NET collect that as soon as a script needs the room.
    /// </summary>
    public long MeasureMemory()
    {
        if (!IsRunning)
        {
            Memory.AllowFullCollection();
        }

        return Memory.Measure();
    }

    /// <summary>
    /// Gives <paramref name="resource"/> to the engine, which disposes it in <see cref="Dispose"/> (add-host-libraries
    /// D6). A library registers what outlives a call, such as the io library's open files, since disposing runs no
    /// <c>__gc</c>.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    public void Own(IDisposable resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _owned.Add(resource);
    }

    /// <summary>
    /// Takes the scripts' functions off the host's events, after which a delegate of one does nothing. Then disposes
    /// everything given to <see cref="Own"/>, once each, the last given first. Disposing again does nothing.
    /// </summary>
    /// <remarks>If several throw, the first exception is rethrown after all of that is done.</remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CompiledRoom?.Close();
        Handlers.DetachAll();  // first, as the accessors that take them off may raise events
        var first = Subscriptions.RemoveAll();
        for (var i = _owned.Count - 1; i >= 0; i--)
        {
            try
            {
                _owned[i].Dispose();
            }
            catch (Exception e)
            {
                first ??= e;
            }
        }

        _owned.Clear();
        if (first is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
        }
    }

    /// <summary>
    /// The engine's random generator, seeded with <see cref="LuaEngineOptions.RandomSeed"/>. <c>math.random</c> and
    /// <c>math.randomseed</c> use it, and so can the host's own functions, so that a replay draws everything from one
    /// stream; <see cref="LuaRandom.SaveState"/> saves it with a game.
    /// </summary>
    public LuaRandom Random { get; }

    /// <summary>The thread running now: the main thread, or the coroutine resumed last.</summary>
    internal LuaThread Current;

    /// <summary>
    /// Makes a coroutine that runs <paramref name="function"/> when first resumed (<see cref="LuaThread.Resume"/>), as
    /// <c>coroutine.create</c> does. A .NET function may be one too (design D2).
    /// </summary>
    public LuaThread CreateThread(LuaFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);
        Memory.Charge(LuaThread.NewCoroutineBytes);
        return new LuaThread(this, function, Current);
    }

    /// <summary>
    /// Makes the function <c>coroutine.wrap</c> returns: each call resumes a coroutine running
    /// <paramref name="function"/> with the call's arguments and returns what it yields or returns, and an error in the
    /// coroutine is raised in the caller. The coroutine's thread is reused once it ends, unless the coroutine made it a
    /// Lua value (design D4).
    /// </summary>
    public LuaFunction CreateCoroutineFunction(LuaFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);
        Memory.Charge(MemoryBudget.HostFunctionSize);
        var wrapped = new WrappedCoroutine(RentThread(function));
        return new HostFunction("wrap", wrapped.Call);
    }

    // Finished threads kept for reuse (design D4). Bounded, so a script can't grow it (engine R4).
    private const int SpareThreadLimit = 64;
    private readonly Stack<LuaThread> _spareThreads = new();

    /// <summary>A coroutine that is reused once it ends (<see cref="ReturnThread"/>), unless it became visible.</summary>
    internal LuaThread RentThread(LuaFunction function)
    {
        if (_spareThreads.TryPop(out var thread))
        {
            thread.Restart(function, Current);
            return thread;
        }

        Memory.Charge(LuaThread.NewCoroutineBytes);
        return new LuaThread(this, function, Current);
    }

    /// <summary>Keeps a dead coroutine's thread for reuse, if nothing outside its wrap function or job can hold it.</summary>
    internal void ReturnThread(LuaThread thread)
    {
        if (thread.Visible || thread.State != LuaThreadStatus.Dead || _spareThreads.Count >= SpareThreadLimit || !thread.Recycle())
        {
            return;
        }

        _spareThreads.Push(thread);
    }

    /// <summary>The engine's limits and modes.</summary>
    public LuaEngineOptions Options { get; }

    /// <summary>The global table: the environment of chunks loaded without one.</summary>
    public LuaTable Globals { get; }

    internal StringCache Strings { get; }

    internal ShapeTree Shapes { get; }

    /// <summary>What scripts have put into the host's collections.</summary>
    internal HostGrowth Growth { get; }

    /// <summary>What conversions of scripts' values gave to the host.</summary>
    internal HostKept Kept { get; } = new();

    /// <summary>The engine's main thread, which runs calls from .NET (for <see cref="LuaThread.SetHook"/>).</summary>
    public LuaThread MainThread { get; }

    /// <summary>The string "n", the count field of <c>arg</c> tables.</summary>
    internal LuaString NameN { get; }

    /// <summary>Installs each library, in order (add-base-library D1).</summary>
    /// <exception cref="ArgumentNullException">A library is null.</exception>
    public void Open(params ReadOnlySpan<LuaLibrary> libraries)
    {
        foreach (var library in libraries)
        {
            ArgumentNullException.ThrowIfNull(library, nameof(libraries));
        }

        foreach (var library in libraries)
        {
            library.Install(this);
        }
    }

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
        return Load(source, chunkName, environment, script: null);
    }

    /// <summary>
    /// Makes a function of a script that is part of an assembly, without running it. It behaves as the same source would,
    /// but runs the C# generated from it, if there is any.
    /// </summary>
    /// <param name="script">The script, from a class marked <see cref="LuaScriptsAttribute"/>.</param>
    /// <param name="environment">The table the chunk's globals live in; the engine's <see cref="Globals"/> if null.</param>
    /// <returns>The function, or why the script was rejected, such as for want of memory.</returns>
    /// <remarks>
    /// C# that was generated by a looah whose compiler gave other instructions isn't used: the script is then
    /// interpreted, until the assembly is built again with this one.
    /// </remarks>
    public LuaLoadResult Load(LuaScript script, LuaTable? environment = null)
    {
        ArgumentNullException.ThrowIfNull(script);
        return Load(script.Source.ToArray(), script.ChunkName, environment, script.Code);
    }

    private LuaLoadResult Load(ReadOnlyMemory<byte> source, string chunkName, LuaTable? environment, CompiledScript? script)
    {
        EnterChecked();
        try
        {
            if (!source.IsEmpty && source.Span[0] == 0x1B)
            {
                return RefuseBinary(chunkName);
            }

            // When the worst this source can cost doesn't fit what is left, find out what really is. The caller holds
            // the source, and no root shows it.
            Memory.Show(source.Length);
            var meter = new CompileMeter();
            try
            {
                Memory.MeasureIfShort(source.Length * CompileMeter.TokenWeight);
                meter.Limit = Memory.Remaining;
            }
            finally
            {
                Memory.Release(source.Length);
            }

            return Link(LuaCompiler.Compile(source, chunkName, meter), chunkName, environment, uncharged: meter.Held, script);
        }
        finally
        {
            ExitChecked();
        }
    }

    /// <summary>
    /// Compiles a chunk whose source <paramref name="reader"/> gives in pieces, without running it, as Lua's <c>load</c>
    /// does: the source is compiled as it is read, and after the first syntax error no more is asked for.
    /// </summary>
    /// <param name="reader">
    /// Gives the pieces. It may call Lua on this engine. What it throws passes through this method. Nothing limits how
    /// much it gives, so a reader of untrusted input must stop by itself.
    /// </param>
    /// <param name="chunkName">The name messages use: <c>@file.lua</c> for a file, <c>=name</c> as written, or source text.</param>
    /// <param name="environment">The table the chunk's globals live in; the engine's <see cref="Globals"/> if null.</param>
    /// <returns>The function, or why the chunk was rejected. Bad source never throws.</returns>
    /// <remarks>
    /// A source whose first piece starts with byte 1B is precompiled code, and refused. A UTF-8 byte-order mark is skipped
    /// if the first piece holds all of it.
    /// </remarks>
    public LuaLoadResult Load(LuaSourceReader reader, string chunkName, LuaTable? environment = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(chunkName);
        EnterChecked();
        var meter = new CompileMeter();
        long charged = 0;
        bool first = true, binary = false;
        try
        {
            CompileResult result;
            ReadOnlySpan<byte> Next()
            {
                // The reader may run Lua, which charges and may measure, so the tree built so far is charged and shown
                // as in flight before each piece. The front end stops a single piece at what was left when it was given.
                var more = meter.Held - charged;
                if (!Memory.TryHold(more))
                {
                    meter.Limit = 0;   // refuses the next token, if only the end of the source
                    return default;
                }

                charged += more;
                var piece = reader();
                Memory.MeasureIfShort(piece.Length * (CompileMeter.TokenWeight + 1));
                meter.Limit = meter.Held + Memory.Remaining;
                if (first)
                {
                    first = false;
                    binary = !piece.IsEmpty && piece[0] == 0x1B;
                }

                return binary ? default : piece;   // the front end never sees precompiled code
            }

            try
            {
                result = LuaCompiler.CompilePieces(Next, chunkName, meter);
            }
            finally
            {
                Memory.Release(charged);
            }

            return binary ? RefuseBinary(chunkName) : Link(result, chunkName, environment, meter.Held - charged);
        }
        finally
        {
            ExitChecked();
        }
    }

    /// <summary>
    /// Whether the first line of <paramref name="source"/> is a line directive, such as <c># 12 "file.lua"</c>, which a
    /// chunk may start with. A loader that skips a file's first line if it starts with <c>#</c>, as Lua does for
    /// <c>#!</c> lines, should keep this one.
    /// </summary>
    /// <param name="source">The source, perhaps after a UTF-8 byte-order mark.</param>
    public static bool StartsWithLineDirective(ReadOnlyMemory<byte> source) => LuaCompiler.StartsWithLineDirective(source);

    private static LuaLoadResult.Rejected RefuseBinary(string chunkName)
    {
        var id = Encoding.UTF8.GetString(Frontend.Diagnostics.LuaDiagnostic.ChunkId(chunkName, 60));
        return new LuaLoadResult.Rejected(id + ": attempt to load a binary chunk", chunkName, 0);
    }

    // uncharged is what compiling took that the budget hasn't seen. script has the functions generated from this source, if
    // there are any.
    private LuaLoadResult Link(
        CompileResult result, string chunkName, LuaTable? environment, long uncharged, CompiledScript? script = null)
    {
        // The tree is garbage now, but it was allocated: charging it keeps a loop of loads measured as often as any
        // other allocation.
        Memory.ChargeAlways(uncharged);
        switch (result)
        {
            case CompileResult.Compiled compiled:
                // Charged after the fact: it is smaller than the tree, which the meter had room for.
                var proto = LuaProto.Load(compiled.Main, chunkName, Strings, Options.Compiler);
                if (!Memory.TryCharge(proto.MeasureSize() + proto.Chunk.Size + MemoryBudget.ClosureSize))
                {
                    return new LuaLoadResult.Rejected("not enough memory", chunkName, 0);
                }

                if (script is { Fingerprint: not 0 } && script.Fingerprint == ProtoFingerprint.Of(compiled.Main))
                {
                    var functions = new CompiledFunctions(proto);
                    script.Bind(functions);
                    if (functions.TryBind(_boundRoom))
                    {
                        RunCompiled();
                    }
                }

                return new LuaLoadResult.Loaded(new LuaClosure(proto, environment ?? Globals, LuaClosure.NoUpvalues));
            case CompileResult.Rejected rejected:
                return new LuaLoadResult.Rejected(rejected.Error.Message, chunkName, rejected.Error.Line);
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    // From now on there is compiled code to run, though no compiler may ever make any.
    private void RunCompiled()
    {
        if (RunsCompiled)
        {
            return;
        }

        RunsCompiled = true;
        LoopChanged();
    }

    /// <summary>
    /// The form of the loop to run has changed, for a thread or for all. Loops running now chose theirs when they were
    /// entered: makes them leave and choose again (<see cref="Interpreter.Run"/>).
    /// </summary>
    internal void LoopChanged()
    {
        HookEpoch++;
        if (Interpreting > 0)
        {
            Interrupted = true;
        }
    }

    /// <summary>Makes a .NET function callable from Lua.</summary>
    /// <param name="name">The name its error messages use, as in <c>bad argument #1 to 'name'</c>.</param>
    /// <param name="body">The function.</param>
    public LuaFunction CreateFunction(string name, LuaHostFunction body)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(body);
        Memory.Charge(MemoryBudget.HostFunctionSize);
        return new HostFunction(name, body);
    }

    /// <summary>Makes an empty table.</summary>
    public LuaTable CreateTable(int arrayCount = 0, int recordCount = 0) => new(Shapes, arrayCount, recordCount);

    /// <summary>Makes a string, shared with equal strings the engine already has.</summary>
    public LuaString CreateString(string text) => Strings.Get(text);

    /// <summary>
    /// Makes the string for a name the engine gave the host, such as <see cref="LuaCallLevel.Name"/> or what
    /// <see cref="LuaCallLevel.GetLocal"/> and <see cref="LuaFunction.GetUpvalue"/> return, or for a traceback, which
    /// has names in it: the bytes the name has in the source.
    /// </summary>
    /// <remarks>
    /// A name in Lua source is any bytes. As a .NET string it is their UTF-8 decoding, with each byte that isn't part of
    /// valid UTF-8 as the lone surrogate U+DC80 to U+DCFF. <see cref="CreateString(string)"/> makes U+FFFD of those; this
    /// method gives the bytes back. For any other text the two are the same.
    /// </remarks>
    public LuaString CreateNameString(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.AsSpan().ContainsAnyInRange('\uDC80', '\uDCFF') ? Strings.Get(ByteText.NameBytes(name)) : Strings.Get(name);
    }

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
    /// <remarks>The call runs on the thread running now: inside a coroutine, it is part of that coroutine.</remarks>
    public int Call(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results)
    {
        EnterChecked();
        var thread = Current;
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
        var thread = Current;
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
    internal static bool AttachTraceback(LuaThread thread, int depth, LuaException e)
    {
        e.Left ??= thread.Engine;
        if (depth < 0)
        {
            e.LuaTraceback ??= LuaErrors.Traceback(thread, level: 0, offset: 1);
        }

        return false;
    }

    // A stack this large is given back when the outermost call returns (engine R4): one deep recursion shouldn't keep
    // its peak for the engine's life.
    private const int ShrinkAbove = 64 * 1024;

    // Drops what a call from .NET left above its entry: frames an error abandoned, open upvalues, and dead values.
    private static void Reset(LuaThread thread, int depth, int top, int func)
    {
        thread.DropFrames(depth, func);
        thread.Top = top;
        if (depth < 0)
        {
            thread.Fault = null;
            if (thread.Stack.Length > ShrinkAbove && !thread.HasOpenUpvalues)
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
        if (!TryEnterNested((thread.HandlerDepth > 0 ? 8 : 0) + (thread.InHook ? HookNestingReserve : 0)))
        {
            if (thread.HandlerDepth > 0)
            {
                LuaErrors.ErrorInErrorHandling();
            }

            LuaErrors.CStackOverflow(thread);
        }
    }

    /// <summary>
    /// As <see cref="EnterNested"/>, returning false rather than raising (a resume reports "C stack overflow" as its
    /// result). <paramref name="allowance"/> is the extra depth an error handler gets.
    /// </summary>
    internal bool TryEnterNested(int allowance = 0)
    {
        if (!CanNest(1 - allowance))
        {
            return false;
        }

        _nesting++;
        return true;
    }

    /// <summary>Whether <paramref name="levels"/> more nested calls fit.</summary>
    private bool CanNest(int levels) =>
        _nesting + levels <= Options.MaxNesting && System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack();

    internal void LeaveNested() => _nesting--;

    /// <summary>
    /// Makes Lua's <c>pcall</c>, or <c>xpcall</c> with <paramref name="withHandler"/>. A Lua call to it runs its
    /// argument as a protected frame of the same loop, with no .NET call (D-057, D-064). From anywhere else (.NET, a
    /// host metamethod, a continuation, <c>pcall(pcall, f)</c>) it runs as a host function with a nested loop of its
    /// own, which counts against <see cref="LuaEngineOptions.MaxNesting"/>; a host wrapper that must not nest calls
    /// <see cref="LuaCallContext.CallProtectedThen"/> instead.
    /// </summary>
    public LuaFunction CreateProtectedCall(bool withHandler) =>
        withHandler
            ? new HostFunction("xpcall", static (ref c) => Interpreter.ProtectedCallBody(ref c, withHandler: true), HostFunctionKind.ProtectedCallWithHandler)
            : new HostFunction("pcall", static (ref c) => Interpreter.ProtectedCallBody(ref c, withHandler: false), HostFunctionKind.ProtectedCall);

    /// <summary>
    /// The metatable of <paramref name="value"/>: a table's or userdata's own, or the one shared by its type (strings,
    /// numbers and so on). Raw: <c>__metatable</c> isn't consulted.
    /// </summary>
    public LuaTable? GetMetatable(LuaValue value) => LuaOps.GetMetatable(this, value);

    /// <summary>The most bytes <see cref="FormatNumber"/> writes.</summary>
    public const int MaxNumberLength = NumberFormatter.MaxLength;

    /// <summary>
    /// Writes <paramref name="value"/> as <c>tostring</c> does (<c>%.14g</c>) into <paramref name="destination"/>,
    /// without creating a string, and returns the byte count.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <param name="destination">At least <see cref="MaxNumberLength"/> bytes.</param>
    public static int FormatNumber(double value, Span<byte> destination) => NumberFormatter.Format(value, destination);

    /// <summary>
    /// Reads <paramref name="text"/> as a number, as <c>tonumber</c> reads a string (<see cref="LuaString.TryParseNumber"/>),
    /// without creating a string: a decimal or hexadecimal numeral, <c>inf</c> or <c>nan</c>, with an optional sign and
    /// white space around it. The text ends at its first zero byte, as in PUC-Rio.
    /// </summary>
    /// <param name="text">The bytes to read.</param>
    /// <param name="value">The number, or 0 if <paramref name="text"/> isn't one.</param>
    /// <returns>Whether <paramref name="text"/> is a number.</returns>
    public static bool TryParseNumber(ReadOnlySpan<byte> text, out double value) => Frontend.LuaNumber.TryParseText(text, out value);

    /// <summary>
    /// The text Lua's <c>tostring</c> gives <paramref name="value"/> without a <c>__tostring</c> metamethod: numbers as
    /// <c>%.14g</c>, and objects as their type and an id unique within this engine, such as <c>table: 0x0000002a</c>.
    /// </summary>
    public LuaString ToText(LuaValue value)
    {
        if (value.TryGetString(out var s))
        {
            return s;
        }

        if (value.AsObject() is { } o)
        {
            return Strings.Get(string.Concat(value.TypeName, ": 0x", ObjectId(o).ToString("x8", System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (value.IsNumber && LuaOps.ToStringCoerce(this, value, out var number))
        {
            return number;
        }

        // Booleans and nil: the text the value gives itself.
        return Strings.Get(value.ToString());
    }

    // Ids for objects that tostring shows, assigned on first use. Weak, so an id keeps nothing alive. The sweeper of its
    // own has nothing to sweep, as ids aren't objects, and no budget, as ObjectId charges. Null until there is an id.
    private WeakStore? _ids;
    private long _nextId;

    private long ObjectId(LuaObject o)
    {
        var ids = _ids ??= new WeakStore(weakKeys: true, weakValues: false, new WeakSweeper());   // one, so not charged
        var key = new LuaValue(o);
        var id = ids.Get(key);
        if (id.IsNil)
        {
            Memory.Charge(ObjectIdSize);
            id = ++_nextId;
            ids.Set(key, id);
        }

        return (long)id.AsNumber();
    }

    /// <summary>
    /// <paramref name="thread"/>'s calls from <paramref name="level"/> down, as PUC-Rio 5.1.5's <c>debug.traceback</c>
    /// prints them: <c>stack traceback:</c> and a line per level, with tail calls and the <c>pcall</c> below each
    /// protected call, up to level 11 and then, if more than 11 follow, <c>...</c> and the last 10. After
    /// <paramref name="message"/> and a newline, if one is given.
    /// </summary>
    /// <remarks>
    /// Level 0 is the frame on top: from a .NET function a script called, that function. An error's
    /// <see cref="LuaException.LuaTraceback"/> is what <c>debug.traceback</c> prints as the error handler of
    /// <c>xpcall</c>: its level 1, the function that raised the error, and down.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="thread"/> belongs to another engine.</exception>
    public string Traceback(LuaThread thread, string? message = null, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(thread);
        if (thread.Engine != this)
        {
            throw new ArgumentException("Not a thread of this engine.", nameof(thread));
        }

        var text = LuaErrors.Traceback(thread, level);
        return message is null ? text : message + "\n" + text;
    }

    /// <summary>The environment of a Lua function (its globals), or null for a .NET function, which has none.</summary>
    public LuaTable? GetEnvironment(LuaFunction function) => function is LuaClosure closure ? closure.Env : null;

    /// <summary>Sets the environment of a Lua function. Returns false for a .NET function, whose isn't changeable.</summary>
    public bool TrySetEnvironment(LuaFunction function, LuaTable environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (function is not LuaClosure closure)
        {
            return false;
        }

        closure.Env = environment;
        return true;
    }

    /// <summary>
    /// Lets the .NET collector reclaim what scripts dropped: clears the thread's unused slots, then, if
    /// <see cref="LuaEngineOptions.AllowCollect"/>, runs a full blocking collection and gives back cached strings. Then runs
    /// the <c>__gc</c> of what is garbage, as <see cref="RunFinalizers()"/> does.
    /// </summary>
    /// <remarks>
    /// Called from a .NET function a script called, the collection runs as that function returns, before the script's
    /// next instruction: the interpreter's loop leaves the .NET stack first, so nothing it last touched survives in its
    /// locals (D-065).
    /// </remarks>
    public void Collect()
    {
        if (Interpreting > 0)
        {
            CollectRequested = true;
            Interrupted = true;
            return;
        }

        CollectNow();
        RunFinalizers();
    }

    /// <summary>The interpreter loops on the .NET stack; while there are any, <see cref="Collect"/> is deferred.</summary>
    internal int Interpreting;

    /// <summary>
    /// The .NET stack's address at the outermost interpreter loop, from which compiled code counts its use of the stack
    /// (<see cref="CompiledOps.MaxStack"/>).
    /// </summary>
    internal nuint StackStart;

    /// <summary>
    /// Whether functions can have compiled code, so that the loop looks for it (<see cref="Tiered"/>): there is a compiler,
    /// or a script with code generated at build time was loaded (add-build-time-lua D5).
    /// </summary>
    internal bool RunsCompiled { get; private set; }

    /// <summary><see cref="LuaRuntimeCompiler.CallHeat"/> of the engine's compiler, or 0.</summary>
    internal readonly int CallHeat;

    /// <summary>What the engine may still hold of its compiler's code; null without one.</summary>
    internal readonly CompiledRoom? CompiledRoom;

    // What binds scripts' functions to the code generated for them at build time, made anew at each load. A script can load
    // one as often as it likes, and past this much it is interpreted (R4). Not charged, for the reason CompiledRoom gives.
    private readonly CompiledRoom _boundRoom = new(32 << 20);

    /// <summary>A collection was asked for while the interpreter ran; it runs when the innermost loop next leaves.</summary>
    internal bool CollectRequested;

    /// <summary>
    /// The innermost interpreter loop leaves at the next return of a .NET function: for a collection, finalizers, a hook
    /// change, a yield or a raised error (<see cref="LuaThread.Leaving"/>). One flag, so a call instruction tests one field.
    /// </summary>
    internal bool Interrupted;

    /// <summary>Whether something that was asked for still waits for a loop to leave.</summary>
    internal bool HasRequests => CollectRequested || FinalizersRequested;

    /// <summary>
    /// Counts what changes the form of the loop to run (<see cref="LoopChanged"/>): a hook set or removed on any thread
    /// (<see cref="LuaThread.SetHook"/>), and the first script with code generated at build time. A loop chooses its form
    /// when it is entered; a change while it runs makes the loops around it leave and choose again.
    /// </summary>
    internal int HookEpoch;

    /// <summary>The event names a hook is called with, made on first use.</summary>
    internal LuaString[]? HookEventNames;

    /// <summary>What the engine's scripts may still make it hold (engine R4).</summary>
    internal readonly MemoryBudget Memory;

    internal void CollectNow()
    {
        CollectRequested = false;
        ClearDead();
        if (!Options.AllowCollect)
        {
            return;
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // After the collections, so what a dead key's value kept alive goes at the next Collect, as in Lua 5.1.
        Memory.WeakSweeper.SweepAll();
        if (Memory.WeakSweeper.HasReleased)
        {
            Memory.Measure();   // which frees those that nothing leads to
        }

        Strings.Sweep();
    }

    // Has .NET find all that is garbage, whatever AllowCollect says, and queue the userdata with a __gc.
    private void FindGarbage()
    {
        ClearDead();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    // The running thread and those waiting on it, down to the main thread: their slots above what they use are dead, and so
    // are the frames, which still name the functions that ran in them.
    private void ClearDead()
    {
        for (var thread = Current; thread is not null; thread = thread.Resumer)
        {
            thread.ClearSlots(Interpreter.ScratchSlot(thread), thread.Stack.Length);
            Array.Clear(thread.Frames, thread.Depth + 1, thread.Frames.Length - thread.Depth - 1);
        }
    }

    internal void EnterChecked()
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

    internal void ExitChecked()
    {
        if (Options.CheckedMode && --_entries == 0)
        {
            Volatile.Write(ref _owner, 0);
        }
    }
}
