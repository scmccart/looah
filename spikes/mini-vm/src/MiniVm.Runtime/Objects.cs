using MiniVm.Frontend;

namespace MiniVm;

public sealed class LuaException(string message) : Exception(message);

/// <summary>A simple table (the table-layout spike replaces it): 1-based array part plus a hash part, and a metatable for <c>__index</c>.</summary>
public sealed class LuaTable
{
    private Value[] _array;
    private int _count;
    private Dictionary<Value, Value>? _hash;

    public LuaTable(int arrayCapacity = 0, int hashCapacity = 0)
    {
        _array = arrayCapacity > 0 ? new Value[arrayCapacity] : [];
        if (hashCapacity > 0) _hash = new Dictionary<Value, Value>(hashCapacity);
    }

    public LuaTable? Metatable { get; set; }

    public int Length => _count;

    public Value this[string key]
    {
        get => Get(key);
        set => Set(key, value);
    }

    public Value Get(in Value key)
    {
        if (key.IsNumber)
        {
            var d = key.Number;
            var i = (int)d;
            if (i == d && (uint)(i - 1) < (uint)_count) return _array[i - 1];
        }

        return _hash is not null && _hash.TryGetValue(key, out var v) ? v : default;
    }

    public Value GetInt(int i) => (uint)(i - 1) < (uint)_count ? _array[i - 1] : Get(i);

    public void Set(in Value key, in Value value)
    {
        if (key.IsNumber)
        {
            var d = key.Number;
            if (double.IsNaN(d)) throw new LuaException("table index is NaN");
            var i = (int)d;
            if (i == d && i >= 1)
            {
                if (i <= _count)
                {
                    _array[i - 1] = value;
                    if (i == _count && value.IsNil) ShrinkBorder();
                    return;
                }

                if (i == _count + 1 && !value.IsNil)
                {
                    Append(value);
                    return;
                }
            }
        }
        else if (key.IsNil)
        {
            throw new LuaException("table index is nil");
        }

        if (value.IsNil)
        {
            _hash?.Remove(key);
            return;
        }

        (_hash ??= new Dictionary<Value, Value>())[key] = value;
    }

    private void Append(in Value value)
    {
        if (_count == _array.Length) Array.Resize(ref _array, Math.Max(4, _count * 2));
        _array[_count++] = value;
        _hash?.Remove(_count);
        // Migrate following integer keys out of the hash part.
        while (_hash is { Count: > 0 } && _hash.Remove(Value.FromNumber(_count + 1), out var next))
        {
            if (_count == _array.Length) Array.Resize(ref _array, _count * 2);
            _array[_count++] = next;
        }
    }

    private void ShrinkBorder()
    {
        while (_count > 0 && _array[_count - 1].IsNil) _count--;
    }
}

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
        K = p.Constants.Select(k => k is string s ? Value.FromObject(s) : Value.FromNumber((double)k)).ToArray();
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
