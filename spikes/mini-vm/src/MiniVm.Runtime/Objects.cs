using MiniVm.Frontend;

namespace MiniVm;

/// <summary>
/// A Lua error. <see cref="Value"/> is the error value (any Lua value); a .NET exception thrown by a callback travels
/// as a userdata wrapping it and is kept as <see cref="Exception.InnerException"/> when the error reaches the host.
/// </summary>
public sealed class LuaException : Exception
{
    public LuaException(string message)
        : base(message) => Value = message;

    public LuaException(Value value, string? traceback = null, Exception? inner = null)
        : base(MessageOf(value), inner ?? value.Ref as Exception)
    {
        Value = value;
        LuaTraceback = traceback;
    }

    public Value Value { get; }

    /// <summary>The Lua frames active when the error was raised, innermost first (set when it crosses to the host).</summary>
    public string? LuaTraceback { get; internal set; }

    private static string MessageOf(Value v) => v.Ref is Exception ex ? ex.Message : v.ToString();
}

public abstract class LuaFunction;

public delegate int NativeCallback(ReadOnlySpan<Value> args, Span<Value> results);

public sealed class NativeFunction(string name, NativeCallback callback) : LuaFunction
{
    public string Name { get; } = name;

    public NativeCallback Callback { get; } = callback;
}

/// <summary>A .NET function that may yield: it gets a <see cref="LuaCallContext"/> and returns a result count or <see cref="LuaCallContext.Yield"/>'s marker.</summary>
public delegate int ContextCallback(ref LuaCallContext ctx);

/// <summary>Runs in place of the original .NET frame when a coroutine that yielded through it is resumed; <paramref name="ctx"/>'s arguments are the resume values.</summary>
public delegate int Continuation(ref LuaCallContext ctx, object? state);

/// <summary>A .NET function with the continuation calling convention (calls-and-coroutines spike, design D3). Only the resumable interpreter runs it.</summary>
public sealed class ContextFunction(string name, ContextCallback callback) : LuaFunction
{
    public string Name { get; } = name;

    public ContextCallback Callback { get; } = callback;
}

/// <summary>The built-in <c>pcall</c>: the resumable interpreter turns a call to it into a protected frame, so code under it can yield.</summary>
public sealed class PCallFunction : LuaFunction;

/// <summary>What a <see cref="ContextFunction"/> sees: its arguments, a result buffer, and the way to yield.</summary>
public ref struct LuaCallContext
{
    public const int YieldMarker = -1;

    internal LuaCallContext(LuaEngine engine, LuaThread thread, ReadOnlySpan<Value> args, Span<Value> results)
    {
        Engine = engine;
        Thread = thread;
        Args = args;
        Results = results;
    }

    public LuaEngine Engine { get; }

    public LuaThread Thread { get; }

    public ReadOnlySpan<Value> Args { get; }

    /// <summary>Write results here and return how many.</summary>
    public Span<Value> Results { get; }

    /// <summary>
    /// Suspends the running coroutine, handing <paramref name="values"/> to its resumer. When it is resumed,
    /// <paramref name="continuation"/> (if any) runs with the resume values as arguments and supplies this call's
    /// results; with none, the resume values are the results. Return the value this returns.
    /// </summary>
    public readonly int Yield(ReadOnlySpan<Value> values, Continuation? continuation = null, object? state = null)
    {
        Thread.PrepareYield(values, continuation, state);
        return YieldMarker;
    }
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

    // ---- tiered IL compiler spike ----

    /// <summary>The compiled entry point, or null while the function is interpreted. Set once, possibly from a background thread.</summary>
    public volatile CompiledFunction? Compiled;

    /// <summary>Calls counted toward the tier's call threshold.</summary>
    public int Calls;

    /// <summary>Loop back-edges counted toward the tier's loop threshold.</summary>
    public int BackEdges;
}

/// <summary>
/// A Lua function compiled by a tier. It runs the frame at <c>th.Frames[th.Depth]</c>, already pushed by its caller
/// exactly as for the interpreter, and says what happened: it returned (results stored, frame popped), a callee yielded
/// (the frame stays, with its <c>Pc</c> saved, for the interpreter to resume), or it made a tail call (the frame now
/// holds the callee at pc 0, for the caller's trampoline to run; see <see cref="TierOps.RunCompiled"/>).
/// </summary>
public delegate CompiledResult CompiledFunction(LuaEngine e, LuaThread th);

/// <summary>What a <see cref="CompiledFunction"/> did. The values are the IL tier's return constants.</summary>
public enum CompiledResult
{
    Returned = 0,
    Yielded = 1,
    TailCall = 2,
}

/// <summary>A tier the interpreter hands hot functions to (tiered IL compiler spike, design D4).</summary>
public interface ITierCompiler
{
    /// <summary>Calls before a function is compiled (1 compiles at the first call).</summary>
    int CallThreshold { get; }

    /// <summary>Loop back-edges before a function is compiled (it is used from its next call).</summary>
    int LoopThreshold { get; }

    /// <summary>Compiles <paramref name="p"/>, or queues it; returns the entry point when it is ready now.</summary>
    CompiledFunction? Request(RtProto p);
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
    /// <summary>Results the caller wants; -1 means all (host entry frames).</summary>
    public int Results;
    /// <summary><see cref="ProtectedFlag"/>: this frame was called through <c>pcall</c>; its status slot is <c>ReturnTo - 1</c>.</summary>
    public byte Flags;
    /// <summary>Tail calls that replaced this frame, for tracebacks (tail-call spike).</summary>
    public int TailCalls;

    public const byte ProtectedFlag = 1;
}

public enum CoStatus
{
    Suspended,
    Running,
    /// <summary>Resumed another coroutine and waits for it.</summary>
    Normal,
    Dead,
}

/// <summary>A Lua thread: a value stack that grows, the open upvalues, and (for non-reentrant interpreters) the frames.</summary>
public sealed class LuaThread(int maxDepth, int stackSize = 1024, int frames = 64)
{
    public Value[] Stack = new Value[stackSize];
    public CallInfo[] Frames = new CallInfo[frames];
    public int MaxDepth { get; } = maxDepth;
    internal Upvalue? OpenUpvals;
#if INLINE_ARRAYS
    internal ValueBuffer16 NativeResults;
#else
    internal readonly Value[] NativeResults = new Value[16];
#endif

    // ---- resumable interpreter state (calls-and-coroutines spike) ----

    /// <summary>Index of the innermost live frame; -1 when no Lua code is running on this thread.</summary>
    public int Depth = -1;

    /// <summary>First stack slot free for a host call: set before a .NET function runs, so a nested call lands above the caller's registers.</summary>
    public int Top;

    public CoStatus Status = CoStatus.Running;

    /// <summary>The coroutine's body, until the first resume.</summary>
    public LuaFunction? Body;

    public bool IsCoroutine => Body is not null || Started;

    internal bool Started;

    /// <summary>Owned by whatever drives this coroutine (a scheduler's job record); the VM never reads it.</summary>
    public object? HostData;

    /// <summary>The thread that resumed this one (null for the main thread or a suspended coroutine).</summary>
    public LuaThread? Resumer;

    /// <summary>Nested host→Lua loops running on this thread; yielding is only allowed when 0 (design D3).</summary>
    internal int NestLevel;

    /// <summary>Values passed by the last yield, or the results of the last completed host call.</summary>
#if INLINE_ARRAYS
    internal ValueBuffer16 Transfer;
#else
    internal readonly Value[] Transfer = new Value[16];
#endif
    internal int TransferCount;

    // A yield from a .NET function: where its results go, and what runs on resume.
    internal int PendingFunc;
    internal int PendingResults;
    /// <summary>How many results a .NET call for all results (-1) left, for the <c>RETURN A 0</c> after a tail call.</summary>
    internal int TailResults;
    /// <summary>The yielding function was called directly by <c>pcall</c>: its status slot is <c>PendingFunc - 1</c>, and a continuation error lands there instead of unwinding.</summary>
    internal bool PendingProtected;
    internal Continuation? PendingContinuation;
    internal object? PendingState;

    internal void PrepareYield(ReadOnlySpan<Value> values, Continuation? k, object? state)
    {
        if (Resumer is null) throw new LuaException("attempt to yield from outside a coroutine");
        if (NestLevel > 0) throw new LuaException("attempt to yield across a .NET call boundary");
        if (values.Length > Transfer.AsSpan().Length) throw new LuaException("too many values to yield");
        values.CopyTo(Transfer.AsSpan());
        TransferCount = values.Length;
        PendingContinuation = k;
        PendingState = state;
    }

    /// <summary>F4: created for an owner that releases it when dead (<see cref="LuaEngine.NewPoolableCoroutine"/>).</summary>
    internal bool Poolable;

    /// <summary>F4: Lua code obtained this thread (<c>coroutine.running</c>), so it may be referenced and must never be reused.</summary>
    internal bool Escaped;

    /// <summary>
    /// F4: makes a dead thread like new. Open upvalues are closed first, so a closure that outlived the coroutine
    /// keeps its value instead of reading the next coroutine's stack.
    /// </summary>
    internal void Reset()
    {
        CloseUpvals(0);
        if (Stack.Length > 1024) Stack = new Value[LuaEngine.CoroutineStack];
        else Array.Clear(Stack);
        if (Frames.Length > 64) Frames = new CallInfo[LuaEngine.CoroutineFrames];
        else Array.Clear(Frames);
        NativeResults.AsSpan().Clear();
        Transfer.AsSpan().Clear();
        TransferCount = 0;
        Depth = -1;
        Top = 0;
        Status = CoStatus.Suspended;
        Body = null;
        Started = false;
        HostData = null;
        Resumer = null;
        NestLevel = 0;
        PendingFunc = 0;
        PendingResults = 0;
        PendingProtected = false;
        PendingContinuation = null;
        PendingState = null;
        Escaped = false;
    }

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

#if INLINE_ARRAYS
/// <summary>Sixteen values stored inside their owner (C# modelling spike, design D2): no array object, no indirection.</summary>
[System.Runtime.CompilerServices.InlineArray(16)]
internal struct ValueBuffer16
{
    private Value _first;
}

internal static class ValueBuffers
{
    public static Span<Value> AsSpan(ref this ValueBuffer16 buffer) => buffer;

    public static Span<Value> AsSpan(ref this ValueBuffer16 buffer, int start, int length) => ((Span<Value>)buffer).Slice(start, length);
}
#endif
