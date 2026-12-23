using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// Adds up the managed size of everything an engine reaches (the memory-budget spike's strategy 4). It frees nothing,
/// so a value it misses costs accuracy, never safety.
/// </summary>
/// <remarks>
/// An object is visited once per trace: each has a mark, and it is visited when that isn't this trace's number. Work
/// waits on an explicit stack made of fixed-size segments, so a deep structure doesn't recurse on the .NET stack, and
/// the stack costs at most 8 bytes per object waiting.
/// </remarks>
internal sealed class MemoryTrace
{
    private const int SegmentSize = 4096;
    private const int KeptSegments = 4;

    // Rounds over the weak-key tables before what is left counts as strong: a chain of ephemerons crafted to give one
    // more value per round would otherwise make the trace quadratic.
    private const int MaxEphemeronRounds = 8;

    private readonly List<object?[]> _segments = [new object?[SegmentSize]];
    private readonly List<WeakStore> _ephemerons = [];
    private object?[] _segment;
    private int _segmentIndex;
    private int _top;
    private int _epoch;
    private long _total;

    public MemoryTrace() => _segment = _segments[0];

    /// <summary>Objects visited (the spike's statistics).</summary>
    public long Visited;

    /// <summary>The most segments the stack needed (the spike's statistics).</summary>
    public int PeakSegments;

    public void Begin()
    {
        _epoch++;
        if (_epoch == 0)
        {
            _epoch = 1;   // 0 is "never"; after 2^32 traces an old mark could match, which would undercount once
        }

        _total = 0;
        Visited = 0;
        PeakSegments = 1;
    }

    public long Finish()
    {
        Drain();
        for (var round = 0; _ephemerons.Count > 0; round++)
        {
            var progress = false;
            var all = round >= MaxEphemeronRounds;
            foreach (var store in _ephemerons)
            {
                progress |= store.MarkEphemerons(this, all);
            }

            Drain();
            if (!progress)
            {
                break;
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

    public void AddEphemerons(WeakStore store) => _ephemerons.Add(store);

    public bool IsMarked(LuaObject o) => o switch
    {
        LuaString s => s.MemoryMark == _epoch,
        LuaTable t => t.MemoryMark == _epoch,
        LuaFunction f => f.MemoryMark == _epoch,
        LuaThread t => t.MemoryMark == _epoch,
        LuaUserdata u => u.MemoryMark == _epoch,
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
            Visited++;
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
        if (f.MemoryMark != _epoch)
        {
            f.MemoryMark = _epoch;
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
            // The object, its keys, and a transition (a dictionary entry and a weak reference) in its parent.
            _total += 72 + MemoryBudget.ArrayHeader + (8 * shape.Count) + 100;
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

            PeakSegments = Math.Max(PeakSegments, _segmentIndex + 1);
            _segment = _segments[_segmentIndex];
            _top = 0;
        }

        _segment[_top++] = o;
    }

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
            Visited++;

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

                    break;
                case LuaProto p:
                    _total += p.Size;
                    MarkAll(p.Constants);
                    foreach (var child in p.Protos)
                    {
                        Mark(child);
                    }

                    break;
                default:
                    throw new System.Diagnostics.UnreachableException();
            }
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
