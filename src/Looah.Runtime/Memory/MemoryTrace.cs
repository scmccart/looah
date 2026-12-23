using System.Runtime.CompilerServices;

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
/// the shared strings' own size, and the mark is an int, so nothing can tear.</para>
/// </remarks>
internal sealed class MemoryTrace
{
    private const int SegmentSize = 4096;
    private const int KeptSegments = 4;

    // Rounds over the ephemerons before what is left counts as strong: a chain of them crafted to give one more value
    // per round would otherwise make the trace quadratic.
    private const int MaxEphemeronRounds = 8;

    private readonly List<object?[]> _segments = [new object?[SegmentSize]];
    private readonly List<WeakStore> _ephemerons = [];
    private object?[] _segment;
    private int _segmentIndex;
    private int _top;
    private int _epoch;
    private long _total;

    public MemoryTrace() => _segment = _segments[0];

    /// <summary>
    /// The trace's work in Lua instructions, roughly: 8 for an object visited and one for every two values scanned. It
    /// depends only on what was reached, so a replay counts the same.
    /// </summary>
    public long Steps { get; private set; }

    public void Begin()
    {
        _epoch++;
        if (_epoch == 0)
        {
            _epoch = 1;   // 0 is "never"; after 2^32 traces an old mark could match, which would undercount once
        }

        _total = 0;
        Steps = 0;
    }

    /// <summary>Visits all that the marked roots reach, and returns its size.</summary>
    public long Finish()
    {
        Drain();
        var progress = _ephemerons.Count > 0;
        for (var round = 0; progress && round < MaxEphemeronRounds; round++)
        {
            progress = false;
            foreach (var entries in _ephemerons)
            {
                progress |= entries.MarkEphemerons(this, all: false);
            }

            Drain();
        }

        if (progress)
        {
            // Each once: what it reaches may add more to the list.
            for (var i = 0; i < _ephemerons.Count; i++)
            {
                _ephemerons[i].MarkEphemerons(this, all: true);
                Drain();
            }
        }

        _ephemerons.Clear();
        if (_segments.Count > KeptSegments)
        {
            _segments.RemoveRange(KeptSegments, _segments.Count - KeptSegments);
        }

        return _total;
    }

    public void AddBytes(long bytes) => _total += bytes;

    /// <summary>Counts <paramref name="values"/> looked at.</summary>
    public void AddScan(int values) => Steps += values / 2;

    public void AddEphemerons(WeakStore entries) => _ephemerons.Add(entries);

    /// <summary>Whether this trace has reached <paramref name="o"/>; true for an object it has no way to mark.</summary>
    public bool IsMarked(object o) => o switch
    {
        LuaString s => s.MemoryMark == _epoch,
        LuaTable t => t.MemoryMark == _epoch,
        LuaClosure c => c.MemoryMark == _epoch,
        HostFunction h => h.MemoryMark == _epoch,
        LuaThread t => t.MemoryMark == _epoch,
        LuaUserdata u => u.MemoryMark == _epoch,
        Upvalue u => u.MemoryMark == _epoch,
        _ => true,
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
        if (s.MemoryMark != _epoch)
        {
            s.MemoryMark = _epoch;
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
        // Two marks, not one in their base class, which would move the fields a call reads.
        ref var mark = ref f is LuaClosure closure ? ref closure.MemoryMark : ref Unsafe.As<HostFunction>(f).MemoryMark;
        if (mark != _epoch)
        {
            mark = _epoch;
            Push(f);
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
            foreach (var key in shape.Keys)
            {
                Mark(key);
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
                    _total += MemoryBudget.UserdataSize;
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
        _total += p.MeasureOwnSize();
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
        _total += MemoryBudget.ClosureSize;
        Mark(c.Env);
        Mark(c.Proto);
        var upvalues = c.Upvalues;
        if (upvalues.Length == 0)
        {
            return;
        }

        AddScan(upvalues.Length);
        _total += MemoryBudget.ArrayHeader + (8 * upvalues.Length);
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
