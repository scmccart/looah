using System.Runtime.CompilerServices;
using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;

namespace Looah;

/// <summary>
/// A compiled function as the interpreter runs it: the front end's <see cref="Proto"/> with its constants turned into
/// values once, at load time (design D1). Shared by every closure of the function, and immutable but for what a compiler
/// (<see cref="LuaRuntimeCompiler"/>) and a trace keep here, so that a compiler can read it on another thread (engine R8).
/// </summary>
/// <remarks>
/// The interpreter reads registers without bounds checks on the invariants the front end's verifier states on
/// <see cref="OpCode"/>: every register is below <see cref="MaxStack"/> and every constant, upvalue and child index
/// is in range (engine R12). Only code from looah's compiler reaches here, since binary chunks are refused.
/// </remarks>
internal sealed class LuaProto
{
    private LuaProto(Proto source, LuaValue[] constants, LuaProto[] protos, byte[] chunkId, LuaChunk chunk)
    {
        Chunk = chunk;
        Source = source;
        Code = source.Code.ToArray();
        Lines = source.Lines.ToArray();
        Constants = constants;
        Protos = protos;
        Upvalues = source.Upvalues.ToArray();
        NumParams = source.NumParams;
        Varargs = source.Varargs;
        MaxStack = Math.Max(source.MaxStackSize, 2);
        ChunkId = chunkId;
        OwnSize = MeasureOwnSize();
    }

    /// <summary>
    /// The managed size of this function, without its children, its constants' strings and its chunk's name. It never
    /// changes, and every measurement asks for it.
    /// </summary>
    public long OwnSize { get; }

    private long MeasureOwnSize()
    {
        // This object, the front end's, and both copies of the code and the lines, with their arrays' headers. The front
        // end keeps its own copy of a string constant, however long.
        var size = 464 + (16L * Code.Length) + (56L * Constants.Length) + (16L * Protos.Length) + (32L * Upvalues.Length) + (24L * Source.Locals.Length)
            + ConstantStringBytes();

        // A chunk's names are interned, so one used by several functions is counted for each.
        foreach (ref readonly var local in Source.Locals)
        {
            size += MemoryBudget.TextBytes(local.Name.Length);
        }

        foreach (ref readonly var upvalue in Upvalues.AsSpan())
        {
            size += MemoryBudget.TextBytes(upvalue.Name.Length);
        }

        return size;
    }

    private long ConstantStringBytes()
    {
        long size = 0;
        foreach (ref readonly var constant in Constants.AsSpan())
        {
            size += constant.TryGetString(out var s) ? MemoryBudget.StringBytes(s.Length) : 0;
        }

        return size;
    }

    /// <summary>The managed size of this function and those inside it, with their string constants.</summary>
    public long MeasureSize()
    {
        var total = OwnSize + ConstantStringBytes();
        foreach (var child in Protos)
        {
            total += child.MeasureSize();   // no deeper than the parser's nesting limit
        }

        return total;
    }

    /// <summary>The front end's function.</summary>
    public Proto Source { get; }

    /// <summary>The instructions.</summary>
    public uint[] Code { get; }

    /// <summary>The source line of each instruction.</summary>
    public int[] Lines { get; }

    /// <summary>The constants, as values.</summary>
    public LuaValue[] Constants { get; }

    /// <summary>The child functions.</summary>
    public LuaProto[] Protos { get; }

    /// <summary>Where each upvalue of a new closure comes from.</summary>
    public UpvalueDesc[] Upvalues { get; }

    /// <summary>The fixed parameters.</summary>
    public int NumParams { get; }

    /// <summary>Whether the function takes <c>...</c>, and how its <c>arg</c> local starts.</summary>
    public VarargKind Varargs { get; }

    /// <summary>The registers a frame of this function needs.</summary>
    public int MaxStack { get; }

    /// <summary>The chunk name as messages print it, such as <c>mod.lua</c> for <c>@mod.lua</c> (PUC-Rio's chunk id).</summary>
    public byte[] ChunkId { get; }

    /// <summary>The line of the function's definition; 0 for a main chunk.</summary>
    public int LineDefined => Source.LineDefined;

    /// <summary>Whether this is a main chunk.</summary>
    public bool IsMain => Source.IsMain;

    /// <summary>Converts a compiled chunk, sharing its string constants through the engine's cache.</summary>
    /// <param name="main">The main function.</param>
    /// <param name="chunkName">The name it was compiled with. Line directives can give its functions others.</param>
    /// <param name="strings">The engine's strings.</param>
    /// <param name="compiler">The engine's compiler, if it has one.</param>
    public static LuaProto Load(Proto main, string chunkName, StringCache strings, LuaRuntimeCompiler? compiler) =>
        Convert(main, strings, new LuaChunk(chunkName), compiler);

    private static LuaProto Convert(Proto p, StringCache strings, LuaChunk chunk, LuaRuntimeCompiler? compiler)
    {
        var source = p.Constants;
        var constants = new LuaValue[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            constants[i] = source[i] switch
            {
                LuaConstant.Nil => default,
                LuaConstant.Boolean b => b.Value,
                LuaConstant.Number n => n.Value,
                LuaConstant.String s => strings.Pin(s.Bytes, chunk),
                _ => throw new System.Diagnostics.UnreachableException(),
            };
        }

        var children = new LuaProto[p.Protos.Length];
        for (var i = 0; i < children.Length; i++)
        {
            children[i] = Convert(p.Protos[i], strings, chunk, compiler);
        }

        return new LuaProto(p, constants, children, chunk.ShortNameOf(p.Source), chunk)   // after its children's names
        {
            Heat = compiler?.HeatOf(p.Code.Length) ?? int.MaxValue,
        };
    }

    /// <summary>
    /// What is left of the calls and iterations this function may run before it is to be compiled (add-il-tier D4). Only
    /// the loop that runs compiled code uses it (<see cref="LuaEngine.RunsCompiled"/>). Without a compiler it starts at
    /// the most there is.
    /// </summary>
    internal int Heat;

    /// <summary>Whether the compiler has this function in its queue. Only the engine's thread sets it.</summary>
    internal volatile bool Queued;

    /// <summary><see cref="Queued"/> for <see cref="CompiledCounting"/>.</summary>
    internal volatile bool QueuedCounting;

    /// <summary>
    /// The function's compiled code, once there is some. The thread that compiles writes it, once, with a volatile write;
    /// a plain read then sees a whole object, as .NET orders reads through a reference after the read of it. Code
    /// generated at build time is here before the function can run, and no compiler is asked for it.
    /// </summary>
    internal CompiledCode? Compiled;

    /// <summary>
    /// The same for code that counts its instructions, which threads run whose hook has count events and no others
    /// (compile-under-count-hook D1).
    /// </summary>
    internal CompiledCode? CompiledCounting;

    /// <summary><see cref="CompiledCounting"/> or <see cref="Compiled"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal CompiledCode? CompiledFor(bool counting) => counting ? CompiledCounting : Compiled;

    /// <summary>The loaded chunk, which every function in it refers to.</summary>
    public LuaChunk Chunk { get; }

    /// <summary>The last trace that visited this function (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;

    /// <summary>The line of the instruction before <paramref name="pc"/> (the one running when pc was saved), or -1.</summary>
    public int LineAt(int pc) => pc > 0 && pc <= Lines.Length ? Lines[pc - 1] : -1;
}

/// <summary>
/// One loaded chunk: the pin owner of its constants (<see cref="StringCache.Pin"/>), which stay shared while any of its
/// closures is alive, and what a measurement counts once for all of its functions.
/// </summary>
internal sealed class LuaChunk(string name)
{
    private string? _source;
    private byte[] _shortName = [];

    /// <summary>The last trace that visited this chunk (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;

    /// <summary>The name the chunk was loaded with, whatever its line directives say.</summary>
    public string Name { get; } = name;

    /// <summary>
    /// The managed size of this object, the chunk's name, which may be its whole source text, and its line directives'.
    /// </summary>
    public long Size { get; private set; } = 128 + (2L * name.Length);

    /// <summary>
    /// A function's name as messages print it. Functions with the same name must follow each other, as they do in the
    /// order in which they end: then each name is shortened and counted once, however long it is and many they are.
    /// </summary>
    /// <param name="source">The function's <see cref="Proto.Source"/>.</param>
    public byte[] ShortNameOf(string source)
    {
        if (!ReferenceEquals(source, _source))
        {
            _source = source;
            _shortName = LuaDiagnostic.ChunkId(source, 60);   // PUC-Rio's LUA_IDSIZE, including the terminating zero
            Size += ReferenceEquals(source, Name) ? 0 : MemoryBudget.TextBytes(source.Length) + MemoryBudget.ArrayHeader + _shortName.Length;
        }

        return _shortName;
    }
}

/// <summary>A Lua function: a prototype, its captured variables and its environment (§2.6, §2.9).</summary>
/// <remarks>
/// Scripts make closures all the time, so this has no field for a trace's mark, which would cost every one 8 bytes.
/// The mark is the last element of <see cref="Upvalues"/> instead, an object that stands for the trace: a function without
/// captured variables then costs nothing for it, since all of them share one array, and a trace gives them its own.
/// </remarks>
internal sealed class LuaClosure : LuaFunction
{
    public LuaClosure(LuaProto proto, LuaTable env, Upvalue[] upvalues)
    {
        Proto = proto;
        Env = env;
        Upvalues = upvalues;
    }

    /// <summary>
    /// The <see cref="Upvalues"/> of a new function without captured variables. Engines share it, so nothing writes to it.
    /// </summary>
    public static readonly Upvalue[] NoUpvalues = new Upvalue[1];

    /// <summary>The function's code.</summary>
    public LuaProto Proto { get; }

    /// <summary>The table global names are looked up in. <c>setfenv</c> changes it.</summary>
    public LuaTable Env { get; set; }

    /// <summary>
    /// The captured variables, by upvalue index, and after them one element for <see cref="MemoryTrace"/>, which is no
    /// variable and null until a trace has visited the function. <see cref="LuaFunction.UpvalueCount"/> leaves it out.
    /// </summary>
    public Upvalue[] Upvalues { get; private set; }

    /// <summary>The captured variables, without the trace's element.</summary>
    public ReadOnlySpan<Upvalue> Captured => Upvalues.AsSpan(..^1);

    /// <summary>The <see cref="Upvalues"/> for a new function with <paramref name="count"/> captured variables, to be filled in.</summary>
    public static Upvalue[] NewUpvalues(int count) => count == 0 ? NoUpvalues : new Upvalue[count + 1];

    /// <summary>Whether the trace with this mark has visited the function.</summary>
    /// <param name="mark">An array with the trace's mark as its only element.</param>
    public bool IsMarked(Upvalue[] mark) => Upvalues[^1] == mark[0];

    /// <summary>Marks the function as visited by a trace.</summary>
    /// <param name="mark">An array with the trace's mark as its only element.</param>
    public void SetMark(Upvalue[] mark)
    {
        if (Upvalues.Length == 1)
        {
            Upvalues = mark;   // the array is shared
        }
        else
        {
            Upvalues[^1] = mark[0];
        }
    }

    /// <summary>The managed size of the <see cref="Upvalues"/> of a function with <paramref name="count"/> of them.</summary>
    public static int UpvaluesBytes(int count) => count == 0 ? 0 : MemoryBudget.ArrayHeader + (8 * (count + 1));
}

/// <summary>
/// A captured variable. While the function that declared it is running it is open: it refers to that frame's register.
/// When the register's scope ends it is closed and holds the value itself, so every closure that shares it sees the
/// same variable (§2.6).
/// </summary>
internal sealed class Upvalue
{
    // The value once closed; while open, the thread whose stack holds it. Invariant: Index >= 0 exactly while it holds
    // the thread, which only the constructor and Close change, so the cast below is sound (engine R12).
    private LuaValue _closed;

    /// <summary>The last trace that visited this variable (<see cref="MemoryTrace"/>); it fits in padding.</summary>
    internal int MemoryMark;

    public Upvalue(LuaThread thread, int index)
    {
        _closed = new LuaValue(thread);
        Index = index;
    }

    private Upvalue(LuaValue value)
    {
        _closed = value;
        Index = -1;
    }

    /// <summary>The thread whose stack holds the variable while open; null once closed.</summary>
    public LuaThread? Thread => Index >= 0 ? Unsafe.As<LuaThread>(_closed.AsObject()) : null;

    /// <summary>The stack slot while open; -1 once closed.</summary>
    public int Index { get; private set; }

    /// <summary>The next open upvalue of the thread, at a lower slot; null once closed.</summary>
    public Upvalue? Next { get; set; }

    /// <summary>The variable's value.</summary>
    /// <remarks>Written so that Index is tested once and nothing is left to call: scripts read upvalues all the time.</remarks>
    public LuaValue Value
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            var index = Index;
            return index < 0 ? _closed : Unsafe.As<LuaThread>(_closed.AsObject())!.Stack[index];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            var index = Index;
            if (index < 0)
            {
                _closed = value;
            }
            else
            {
                Unsafe.As<LuaThread>(_closed.AsObject())!.Stack[index] = value;
            }
        }
    }

    /// <summary>A closed upvalue holding <paramref name="value"/>, for functions made outside a frame.</summary>
    public static Upvalue Closed(LuaValue value) => new(value);

    /// <summary>Copies the register into the upvalue and detaches it from the stack.</summary>
    public void Close()
    {
        _closed = Thread!.Stack[Index];
        Index = -1;
    }
}
