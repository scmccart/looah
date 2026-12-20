using MiniVm.Frontend;

namespace MiniVm;

public sealed class LuaException(string message) : Exception(message);

public abstract class LuaFunction;

public delegate int NativeCallback(ReadOnlySpan<Value> args, Span<Value> results);

public sealed class NativeFunction(string name, NativeCallback callback) : LuaFunction
{
    public string Name { get; } = name;

    public NativeCallback Callback { get; } = callback;
}

/// <summary>Runtime view of a compiled function: constants as values and every instruction format, so the interpreters read fields, not dictionaries.</summary>
public sealed class RtProto
{
    public RtProto(Proto p)
    {
        Source = p;
        Name = p.Name;
        NumParams = p.NumParams;
        MaxStack = p.MaxStack;
        Code = p.Code;
        Packed = p.PackedCode;
        StackCode = p.StackCode;
        MaxOperands = p.MaxOperands;
        Upvals = p.Upvals;
        K = p.Constants.Select(k => k is string s ? Value.FromObject(string.Intern(s)) : Value.FromNumber((double)k)).ToArray();
        Protos = p.Protos.Select(c => new RtProto(c)).ToArray();
    }

    public Proto Source { get; }
    public string Name { get; }
    public int NumParams { get; }
    public int MaxStack { get; }
    public Instr[] Code { get; }
    public uint[] Packed { get; }
    public StackInstr[] StackCode { get; }
    public int MaxOperands { get; }
    public UpvalDesc[] Upvals { get; }
    public Value[] K { get; }
    public RtProto[] Protos { get; }

    /// <summary>Registers plus operand stack: the most stack slots one frame can touch.</summary>
    public int FrameSize => MaxStack + MaxOperands;
}

public sealed class LuaClosure(RtProto proto, Upvalue[] upvals) : LuaFunction
{
    public RtProto Proto { get; } = proto;

    public Upvalue[] Upvals { get; } = upvals;
}

/// <summary>An upvalue: open (refers to a slot of a thread's stack, by index so the stack can grow) or closed (holds the value).</summary>
public sealed class Upvalue
{
    internal LuaThread? Thread;
    internal int Index;
    internal Value Closed;
    internal Upvalue? Next;

    public Value Get() => Thread is not null ? Thread.Stack[Index] : Closed;

    public void Set(in Value v)
    {
        if (Thread is not null) Thread.Stack[Index] = v;
        else Closed = v;
    }
}

/// <summary>One frame of the non-reentrant interpreters' explicit call stack.</summary>
public struct CallInfo
{
    public LuaClosure Closure;
    public int Base;
    public int Pc;
    /// <summary>Absolute stack index the results are copied to (the called function's slot).</summary>
    public int ReturnTo;
    /// <summary>Results the caller wants.</summary>
    public int Results;
}

/// <summary>A Lua thread: a value stack that grows, the open upvalues, and (for non-reentrant interpreters) the frames.</summary>
public sealed class LuaThread(int maxDepth)
{
    public Value[] Stack = new Value[1024];
    public CallInfo[] Frames = new CallInfo[64];
    public int MaxDepth { get; } = maxDepth;
    internal Upvalue? OpenUpvals;
    internal readonly Value[] NativeResults = new Value[8];

    public void EnsureStack(int needed)
    {
        if (needed <= Stack.Length) return;
        var size = Stack.Length;
        while (size < needed) size *= 2;
        if (size > 16 * 1024 * 1024) throw new LuaException("stack overflow");
        Array.Resize(ref Stack, size);
    }

    public void EnsureFrames(int depth)
    {
        if (depth < Frames.Length) return;
        if (depth >= MaxDepth) throw new LuaException("stack overflow");
        Array.Resize(ref Frames, Math.Min(Frames.Length * 2, MaxDepth + 1));
    }

    public Upvalue FindUpval(int index)
    {
        Upvalue? prev = null;
        var p = OpenUpvals;
        while (p is not null && p.Index > index)
        {
            prev = p;
            p = p.Next;
        }

        if (p is not null && p.Index == index) return p;
        var u = new Upvalue { Thread = this, Index = index, Next = p };
        if (prev is null) OpenUpvals = u;
        else prev.Next = u;
        return u;
    }

    public void CloseUpvals(int level)
    {
        while (OpenUpvals is not null && OpenUpvals.Index >= level)
        {
            var u = OpenUpvals;
            u.Closed = Stack[u.Index];
            u.Thread = null;
            OpenUpvals = u.Next;
        }
    }
}
