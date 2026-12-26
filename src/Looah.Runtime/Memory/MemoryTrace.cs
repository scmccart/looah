using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// Adds up the managed size of everything an engine reaches, for its <see cref="MemoryBudget"/>. It frees nothing, so a
/// value it misses costs accuracy, never safety.
/// </summary>
/// <remarks>
/// <para>An object is visited once per trace: each has a mark, and it is visited when that isn't this trace's number.
/// Work waits on an explicit stack made of fixed-size segments, so a deep structure doesn't recurse on the .NET stack,
/// and the stack costs at most 8 bytes per object waiting. Everything here is linear in what is visited, since a
/// script chooses it and waits for it.</para>
/// <para>The numbers are per engine, but a few strings are shared by engines: <see cref="LuaString.Empty"/>, the
/// metamethods' names, and any the host gives to several. Another engine's trace may leave the same number in such a
/// string, which then isn't counted this time, or change it, so that it is counted twice. Both are off by no more than
/// the shared strings' own size, and the mark is part of an int, so nothing can tear.</para>
/// <para>A string's mark has only 8 bits, the rest being its keyed hash. An old one can match only on a string that no
/// trace reached for a multiple of 255 traces and that then came back: one of the few short strings in the
/// <see cref="StringCache"/>, or one a host kept. It is then missed once.</para>
/// </remarks>
internal sealed class MemoryTrace
{
    private const int SegmentSize = 4096;
    private const int KeptSegments = 4;

    private readonly List<object?[]> _segments = [new object?[SegmentSize]];
    private readonly List<WeakStore> _weakKeyed = [];
    private readonly List<LuaValue> _weaklyHeld = [];
    private object?[] _segment;
    private int _segmentIndex;
    private int _top;
    private int _epoch;
    private byte _stringEpoch;   // _epoch as strings keep it, 1 to 255

    // Closures have no room for a number (LuaClosure): their mark is one of these objects, each in an array of its own.
    // They are used in turn, so that measuring allocates nothing. A closure last visited exactly this many traces ago, and
    // unreachable from the engine in all those since, is therefore missed once.
    private const int ClosureMarks = 128;
    private readonly Upvalue[][] _closureMarks = new Upvalue[ClosureMarks][];
    private Upvalue[] _closureMark;
    private long _total, _weakBytes;

    public MemoryTrace()
    {
        _segment = _segments[0];
        for (var i = 0; i < ClosureMarks; i++)
        {
            _closureMarks[i] = [Upvalue.Closed(default)];
        }

        _closureMark = _closureMarks[0];
    }

    /// <summary>
    /// The trace's work in Lua instructions, roughly: 8 for an object visited and one for every two values scanned. It
    /// depends only on what was reached, so a replay counts the same.
    /// </summary>
    public long Steps { get; private set; }

    /// <summary>
    /// What is reached other than through the value of a weak key, without the tables' slots: the least that could be left
    /// if every weak key had been collected.
    /// </summary>
    public long WithoutWeakKeys { get; private set; }

    /// <summary>What marks the Lua values in the host's collections once everything else is, as those are weakly held.</summary>
    public HostGrowth? Growth { get; set; }

    public void Begin()
    {
        _epoch++;
        if (_epoch == 0)
        {
            _epoch = 1;   // 0 is "never"; after 2^32 traces an old mark could match, which would undercount once
        }

        _stringEpoch = (byte)(((uint)_epoch % 255) + 1);
        _closureMark = _closureMarks[(uint)_epoch % ClosureMarks];
        _total = _weakBytes = 0;
        Steps = 0;
    }

    /// <summary>
    /// Visits all that the marked roots reach, then what only userdata in <paramref name="waiting"/> lead to, and returns
    /// the size of what counts. <paramref name="handling"/> says whether a handler runs.
    /// </summary>
    public long Finish(FinalizerQueue? waiting = null, bool handling = false)
    {
        Drain();
        WithoutWeakKeys = _total - _weakBytes;
        Reach();
        if (waiting is not null)
        {
            var reached = _total;
            waiting.MarkTaken(this);
            if (!handling)
            {
                waiting.MarkPushed(this);
            }

            Reach();
            _total = reached + waiting.CountGrowth(_total - reached);
            if (handling)
            {
                waiting.MarkPushed(this);   // in full
                Reach();
            }

            WithoutWeakKeys += _total - reached;
        }

        if (_segments.Count > KeptSegments)
        {
            _segments.RemoveRange(KeptSegments, _segments.Count - KeptSegments);
        }

        return _total;
    }

    // Visits all that is marked, what is weakly held included.
    private void Reach()
    {
        Drain();
        MarkAll(CollectionsMarshal.AsSpan(_weaklyHeld));
        Growth?.MarkHeld(this);
        Growth = null;
        Drain();

        // Last, as the host may hold a table with weak keys too. Each once: what it reaches may add more to the list.
        for (var i = 0; i < _weakKeyed.Count; i++)
        {
            _weakKeyed[i].MarkWeakKeysValues(this);
            Drain();
        }

        Empty(_weakKeyed);
        Empty(_weaklyHeld);
    }

    // Clears a list for the next trace, and gives back a large array.
    private static void Empty<T>(List<T> list)
    {
        list.Clear();
        if (list.Capacity > SegmentSize)
        {
            list.Capacity = SegmentSize;
        }
    }

    public void AddBytes(long bytes) => _total += bytes;

    /// <summary>Counts <paramref name="values"/> looked at.</summary>
    public void AddScan(int values) => Steps += values / 2;

    /// <summary>Counts what is held until .NET collects something else: the value once everything else is.</summary>
    public void AddWeaklyHeld(LuaValue value, long bytes)
    {
        _total += bytes;
        _weakBytes += bytes;
        if (value.AsObject() is not null)
        {
            _weaklyHeld.Add(value);
        }
    }

    /// <summary>Has the values of the store's weak keys counted once everything else is.</summary>
    public void AddWeakKeyed(WeakStore entries) => _weakKeyed.Add(entries);

    /// <summary>Whether this trace has reached <paramref name="o"/>, which isn't a string.</summary>
    public bool IsMarked(LuaObject o) => o switch
    {
        LuaTable t => t.MemoryMark == _epoch,
        LuaClosure c => c.IsMarked(_closureMark),
        HostFunction h => h.MemoryMark == _epoch,
        LuaThread t => t.MemoryMark == _epoch,
        LuaUserdata u => u.MemoryMark == _epoch,
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Mark(LuaValue value)
    {
        if (value.AsObject() is { } o)
        {
            MarkObject(value.Type, o);
        }
    }

    public void MarkAll(ReadOnlySpan<LuaValue> values)
    {
        AddScan(values.Length);
        foreach (ref readonly var value in values)
        {
            Mark(value);
        }
    }

    // The casts rest on LuaValue's invariant: a reference's tag is its class.
    private void MarkObject(LuaType type, LuaObject o)
    {
        switch (type)
        {
            case LuaType.String:
                Mark(Unsafe.As<LuaString>(o));
                break;
            case LuaType.Table:
                Mark(Unsafe.As<LuaTable>(o));
                break;
            case LuaType.Function:
                Mark(Unsafe.As<LuaFunction>(o));
                break;
            case LuaType.Thread:
                Mark(Unsafe.As<LuaThread>(o));
                break;
            case LuaType.Userdata:
                Mark(Unsafe.As<LuaUserdata>(o));
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    public void Mark(LuaString s)
    {
        if (s.MemoryMark != _stringEpoch)
        {
            s.MemoryMark = _stringEpoch;
            Steps += StepsPerObject;
            _total += MemoryBudget.StringBytes(s.Length);
        }
    }

    public void Mark(LuaTable? t)
    {
        if (t is not null && t.MemoryMark != _epoch)
        {
            t.MemoryMark = _epoch;
            Push(t);
        }
    }

    public void Mark(LuaFunction f)
    {
        if (f is LuaClosure closure)
        {
            if (!closure.IsMarked(_closureMark))
            {
                closure.SetMark(_closureMark);
                Push(closure);
            }

            return;
        }

        var host = Unsafe.As<HostFunction>(f);   // the only other kind
        if (host.MemoryMark != _epoch)
        {
            host.MemoryMark = _epoch;
            Push(host);
        }
    }

    public void Mark(LuaThread? t)
    {
        if (t is not null && t.MemoryMark != _epoch)
        {
            t.MemoryMark = _epoch;
            Push(t);
        }
    }

    private void Mark(LuaUserdata u)
    {
        if (u.MemoryMark != _epoch)
        {
            u.MemoryMark = _epoch;
            Push(u);
        }
    }

    /// <summary>A shape and those above it, with their key strings: shared by every table that uses it.</summary>
    public void Mark(Shape? shape)
    {
        for (; shape is not null && shape.MemoryMark != _epoch; shape = shape.Parent)
        {
            shape.MemoryMark = _epoch;
            Steps += StepsPerObject;
            _total += MemoryBudget.ShapeSize + MemoryBudget.ArrayHeader + (8 * shape.Count);
            if (shape.Count > 0)
            {
                Mark(shape.Keys[^1]);   // the others are the parent's
            }
        }
    }

    private void Mark(LuaProto proto)
    {
        if (proto.MemoryMark != _epoch)
        {
            proto.MemoryMark = _epoch;
            Push(proto);
        }
    }

    private void Push(object o)
    {
        if (_top == SegmentSize)
        {
            _segmentIndex++;
            if (_segmentIndex == _segments.Count)
            {
                _segments.Add(new object?[SegmentSize]);
            }

            _segment = _segments[_segmentIndex];
            _top = 0;
        }

        _segment[_top++] = o;
    }

    private const int StepsPerObject = 8;

    private void Drain()
    {
        while (true)
        {
            if (_top == 0)
            {
                if (_segmentIndex == 0)
                {
                    return;
                }

                _segment = _segments[--_segmentIndex];
                _top = SegmentSize;
            }

            ref var slot = ref _segment[--_top];
            var o = slot!;
            slot = null;
            Steps += StepsPerObject;

            // Sizes go through AddBytes: "_total += Measure()" would read _total before the call adds to it.
            switch (o)
            {
                case LuaTable t:
                    AddBytes(t.MeasureMemory(this));
                    break;
                case LuaClosure c:
                    Scan(c);
                    break;
                case HostFunction h:
                    _total += MemoryBudget.HostFunctionSize;
                    if (h.Body.Target is ILuaMemoryHolder state)
                    {
                        state.MeasureMemory(new LuaMemoryMeter(this));
                    }

                    break;
                case LuaThread t:
                    AddBytes(t.MeasureMemory(this));
                    break;
                case LuaUserdata u:
                    _total += MemoryBudget.UserdataSize + (u.Finalizer is null ? 0 : MemoryBudget.FinalizerSize);
                    Mark(u.Metatable);
                    if (u.Value is ILuaMemoryHolder content)
                    {
                        content.MeasureMemory(new LuaMemoryMeter(this));
                    }
                    else if (u.Value is Exception)
                    {
                        _total += MemoryBudget.HostErrorSize;
                    }

                    break;
                case LuaProto p:
                    Scan(p);
                    break;
                default:
                    throw new System.Diagnostics.UnreachableException();
            }
        }
    }

    private void Scan(LuaProto p)
    {
        _total += p.OwnSize;
        AddScan(p.Code.Length);
        MarkAll(p.Constants);
        foreach (var child in p.Protos)
        {
            Mark(child);
        }

        if (p.Chunk.MemoryMark != _epoch)
        {
            p.Chunk.MemoryMark = _epoch;
            _total += p.Chunk.Size;
        }
    }

    private void Scan(LuaClosure c)
    {
        var upvalues = c.Captured;
        _total += MemoryBudget.ClosureSize + LuaClosure.UpvaluesBytes(upvalues.Length);
        Mark(c.Env);
        Mark(c.Proto);
        AddScan(upvalues.Length);
        foreach (var upvalue in upvalues)
        {
            Mark(upvalue);
        }
    }

    public void Mark(Upvalue upvalue)
    {
        if (upvalue.MemoryMark == _epoch)
        {
            return;
        }

        upvalue.MemoryMark = _epoch;
        Steps += StepsPerObject;
        _total += MemoryBudget.UpvalueSize;
        if (upvalue.Thread is { } thread)
        {
            Mark(thread);   // an open upvalue keeps the whole thread
        }
        else
        {
            Mark(upvalue.Value);
        }
    }
}
