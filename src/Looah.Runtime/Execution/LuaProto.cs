using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;

namespace Looah;

/// <summary>
/// A compiled function as the interpreter runs it: the front end's <see cref="Proto"/> with its constants turned into
/// values once, at load time (design D1). Immutable, and shared by every closure of the function.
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
    }

    /// <summary>The managed size of this function, without its children, its constants' strings and its chunk's name.</summary>
    public long MeasureOwnSize()
    {
        // This object, the front end's, and both copies of the code and the lines, with their arrays' headers.
        var size = 440 + (16L * Code.Length) + (56L * Constants.Length) + (16L * Protos.Length) + (32L * Upvalues.Length) + (24L * Source.Locals.Length);

        // The front end keeps its own copy of a string constant, however long.
        foreach (ref readonly var constant in Constants.AsSpan())
        {
            size += constant.TryGetString(out var s) ? MemoryBudget.StringBytes(s.Length) : 0;
        }

        // A chunk's names are interned, so one used by several functions is counted for each.
        foreach (ref readonly var local in Source.Locals)
        {
            size += 24 + (2L * local.Name.Length);
        }

        foreach (ref readonly var upvalue in Upvalues.AsSpan())
        {
            size += 24 + (2L * upvalue.Name.Length);
        }

        return size;
    }

    /// <summary>The managed size of this function and those inside it, with their string constants.</summary>
    public long MeasureSize()
    {
        var total = MeasureOwnSize();
        foreach (var constant in Constants)
        {
            total += constant.TryGetString(out var s) ? MemoryBudget.StringBytes(s.Length) : 0;
        }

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
    public bool IsMain => Source.LineDefined == 0;

    /// <summary>Converts a compiled chunk, sharing its string constants through the engine's cache.</summary>
    /// <param name="main">The main function.</param>
    /// <param name="strings">The engine's strings.</param>
    public static LuaProto Load(Proto main, StringCache strings)
    {
        // PUC-Rio's LUA_IDSIZE is 60, including the terminating zero.
        var chunkId = LuaDiagnostic.ChunkId(main.Source, 60);
        return Convert(main, strings, new LuaChunk(main.Source), chunkId);
    }

    private static LuaProto Convert(Proto p, StringCache strings, LuaChunk chunk, byte[] chunkId)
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
            children[i] = Convert(p.Protos[i], strings, chunk, chunkId);
        }

        return new LuaProto(p, constants, children, chunkId, chunk);
    }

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
    /// <summary>The last trace that visited this chunk (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;

    /// <summary>The managed size of this object and the chunk's name, which may be its whole source text.</summary>
    public long Size => 128 + (2L * name.Length);
}

/// <summary>A Lua function: a prototype, its captured variables and its environment (§2.6, §2.9).</summary>
internal sealed class LuaClosure : LuaFunction
{
    public LuaClosure(LuaProto proto, LuaTable env, Upvalue[] upvalues)
    {
        Proto = proto;
        Env = env;
        Upvalues = upvalues;
    }

    /// <summary>The function's code.</summary>
    public LuaProto Proto { get; }

    /// <summary>The table global names are looked up in. <c>setfenv</c> changes it.</summary>
    public LuaTable Env { get; set; }

    /// <summary>The captured variables, by upvalue index.</summary>
    public Upvalue[] Upvalues { get; }

    /// <summary>The last trace that visited this function (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;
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
    public LuaThread? Thread => Index >= 0 ? System.Runtime.CompilerServices.Unsafe.As<LuaThread>(_closed.AsObject()) : null;

    /// <summary>The stack slot while open; -1 once closed.</summary>
    public int Index { get; private set; }

    /// <summary>The variable's value.</summary>
    public LuaValue Value
    {
        get => Index >= 0 ? Thread!.Stack[Index] : _closed;
        set
        {
            if (Thread is { } t)
            {
                t.Stack[Index] = value;
            }
            else
            {
                _closed = value;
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
