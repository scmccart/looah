using System.Globalization;
using System.Runtime.CompilerServices;
using MiniVm.Frontend;

namespace MiniVm;

/// <summary>Slow paths shared by every interpreter variant, so the variants differ only in dispatch, encoding and frames.</summary>
public static class Ops
{
    public static bool ToNumber(in Value v, out double d)
    {
        if (v.IsNumber)
        {
            d = v.Number;
            return true;
        }

        if (v.Ref is string s)
        {
            var t = s.Trim();
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && ulong.TryParse(t.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex))
            {
                d = hex;
                return true;
            }

            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return true;
        }

        d = 0;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Value Arith(OpCode op, in Value a, in Value b)
    {
        if (!ToNumber(a, out var x) || !ToNumber(b, out var y))
            throw new LuaException($"attempt to perform arithmetic on a {(ToNumber(a, out _) ? b : a).TypeName} value");
        return ArithNumbers(op, x, y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ArithNumbers(OpCode op, double x, double y) => op switch
    {
        OpCode.Add => x + y,
        OpCode.Sub => x - y,
        OpCode.Mul => x * y,
        OpCode.Div => x / y,
        OpCode.Mod => x - Math.Floor(x / y) * y,
        _ => Math.Pow(x, y),
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Mod(double x, double y) => x - Math.Floor(x / y) * y;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Value Unm(in Value a) =>
        ToNumber(a, out var x) ? -x : throw new LuaException($"attempt to perform arithmetic on a {a.TypeName} value");

    /// <summary>
    /// Metamethod cache switch (design D3), for the with/without benchmarks; per thread so tests can flip it.
    /// When the cache is on, a metatable remembers its <c>__index</c>/<c>__newindex</c> (present or absent)
    /// until its next raw write.
    /// </summary>
    [ThreadStatic] private static bool t_metaCacheOff;

    public static bool MetaCacheEnabled
    {
        get => !t_metaCacheOff;
        set => t_metaCacheOff = !value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value MetaIndex(LuaTable mt)
    {
        if (t_metaCacheOff) return mt.Get(LuaTable.IndexKey);
        if ((mt.MetaFlags & LuaTable.IndexCached) != 0) return mt.CachedIndex;
        var h = mt.Get(LuaTable.IndexKey);
        mt.CachedIndex = h;
        mt.MetaFlags |= LuaTable.IndexCached;
        return h;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value MetaNewIndex(LuaTable mt)
    {
        if (t_metaCacheOff) return mt.Get(LuaTable.NewIndexKey);
        if ((mt.MetaFlags & LuaTable.NewIndexCached) != 0) return mt.CachedNewIndex;
        var h = mt.Get(LuaTable.NewIndexKey);
        mt.CachedNewIndex = h;
        mt.MetaFlags |= LuaTable.NewIndexCached;
        return h;
    }

    /// <summary>Raw get that honours weak mode.</summary>
    public static Value RawGet(LuaTable t, in Value key) => t.Weak is { } w ? w.Get(key) : t.Get(key);

    /// <summary>Raw set that honours weak mode.</summary>
    public static void RawSet(LuaTable t, in Value key, in Value value)
    {
        if (t.Weak is { } w) w.Set(key, value);
        else t.Set(key, value);
    }

    public static bool RawNext(LuaTable t, ref Value key, out Value value) =>
        t.Weak is { } w ? w.Next(ref key, out value) : t.Next(ref key, out value);

    public static int RawLen(LuaTable t) => t.Weak is { } w ? w.Length : t.Length;

    /// <summary><c>t[key]</c> with <c>__index</c> tables.</summary>
    public static Value Index(in Value t, in Value key)
    {
        if (t.Ref is not LuaTable table)
        {
            if (t.Ref is ILuaIndexable ud) return ud.Index(key);
            throw new LuaException($"attempt to index a {t.TypeName} value");
        }

        var v = RawGet(table, key);
        return v.IsNil && table.Metatable is not null ? IndexMiss(table, key) : v;
    }

    /// <summary>The slow path after the interpreter's raw get on <paramref name="table"/> found nil and the table has a metatable.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Value IndexMiss(LuaTable table, in Value key)
    {
        for (var loop = 0; loop < 100; loop++)
        {
            if (table.Weak is { } w)
            {
                var wv = w.Get(key);
                if (!wv.IsNil) return wv;
            }

            var mt = table.Metatable;
            if (mt is null) return default;
            var h = MetaIndex(mt);
            if (h.IsNil) return default;
            if (h.Ref is not LuaTable next)
            {
                if (h.Ref is LuaFunction) throw new LuaException("__index functions are not in the subset");
                throw new LuaException($"attempt to index a {h.TypeName} value");
            }

            var v = next.Get(key);
            if (!v.IsNil) return v;
            table = next;
        }

        throw new LuaException("loop in gettable");
    }

    /// <summary><c>t[key] = value</c> with <c>__newindex</c> tables and weak mode.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void NewIndex(in Value t, in Value key, in Value value)
    {
        var cur = t;
        for (var loop = 0; loop < 100; loop++)
        {
            if (cur.Ref is not LuaTable table)
            {
                if (cur.Ref is ILuaIndexable ud)
                {
                    ud.NewIndex(key, value);
                    return;
                }

                throw new LuaException($"attempt to index a {cur.TypeName} value");
            }

            if (table.Weak is { } w)
            {
                w.Set(key, value);
                return;
            }

            var mt = table.Metatable;
            if (mt is null)
            {
                table.Set(key, value);
                return;
            }

            var h = MetaNewIndex(mt);
            if (h.IsNil || !table.Get(key).IsNil)
            {
                table.Set(key, value);
                return;
            }

            if (h.Ref is LuaFunction) throw new LuaException("__newindex functions are not in the subset");
            cur = h;
        }

        throw new LuaException("loop in settable");
    }

    public static Value Concat(in Value a, in Value b)
    {
        if ((a.Ref is string || a.IsNumber) && (b.Ref is string || b.IsNumber)) return string.Concat(a.ToString(), b.ToString());
        throw new LuaException($"attempt to concatenate a {(a.Ref is string || a.IsNumber ? b : a).TypeName} value");
    }

    public static Value Len(in Value a) => a.Ref switch
    {
        string s => s.Length,
        LuaTable t => RawLen(t),
        _ => throw new LuaException($"attempt to get length of a {a.TypeName} value"),
    };

    public static bool Lt(in Value a, in Value b)
    {
        if (a.IsNumber && b.IsNumber) return a.Number < b.Number;
        if (a.Ref is string x && b.Ref is string y) return string.CompareOrdinal(x, y) < 0;
        throw CompareError(a, b);
    }

    public static bool Le(in Value a, in Value b)
    {
        if (a.IsNumber && b.IsNumber) return a.Number <= b.Number;
        if (a.Ref is string x && b.Ref is string y) return string.CompareOrdinal(x, y) <= 0;
        throw CompareError(a, b);
    }

    private static LuaException CompareError(in Value a, in Value b) =>
        a.Type == b.Type ? new($"attempt to compare two {a.TypeName} values") : new($"attempt to compare {a.TypeName} with {b.TypeName}");

    public static LuaClosure MakeClosure(LuaThread th, RtProto p, LuaClosure parent, int frameBase)
    {
        var ups = p.Upvals.Length == 0 ? [] : new Upvalue[p.Upvals.Length];
        for (var i = 0; i < ups.Length; i++)
        {
            var d = p.Upvals[i];
            ups[i] = d.InStack ? th.FindUpval(frameBase + d.Index) : parent.Upvals[d.Index];
        }

        return new LuaClosure(p, ups);
    }

    /// <summary>Calls a native function with arguments at <c>stack[func+1..]</c>; results go to <c>stack[func..]</c>.</summary>
    public static void CallNative(LuaThread th, NativeFunction f, int func, int nargs, int nresults)
    {
        var results = th.NativeResults.AsSpan();
        results.Clear();
        var got = f.Callback(th.Stack.AsSpan(func + 1, nargs), results);
        Deliver(th, func, nresults, results, got);
    }

    /// <summary>Stores a .NET call's results at <paramref name="func"/>: <paramref name="want"/> of them, or all when it is -1 (a tail call from a frame that wants all).</summary>
    public static void Deliver(LuaThread th, int func, int want, ReadOnlySpan<Value> results, int got)
    {
        if (want < 0)
        {
            th.EnsureStack(func + got);
            results[..got].CopyTo(th.Stack.AsSpan(func));
            th.TailResults = got;
            return;
        }

        var stack = th.Stack;
        for (var i = 0; i < want; i++) stack[func + i] = i < got ? results[i] : default;
    }

    /// <summary>
    /// <c>TAILCALL</c> to a Lua closure (tail-call spike, design D2): closes the frame's upvalues and moves the callee
    /// and its arguments down to the frame's own function slot, so the callee runs in the frame it replaces.
    /// </summary>
    public static void ReplaceFrame(LuaThread th, int @base, int func, int nargs, RtProto callee)
    {
        if (th.OpenUpvals is not null && th.OpenUpvals.Index >= @base) th.CloseUpvals(@base);
        Array.Copy(th.Stack, func, th.Stack, @base - 1, nargs + 1);
        th.EnsureStack(@base + callee.FrameSize);
        var stack = th.Stack;
        for (var i = nargs; i < callee.NumParams; i++) stack[@base + i] = default;
    }

    /// <summary><c>TAILCALL</c> to a .NET function: an ordinary call for the frame's <paramref name="want"/> results, left at <paramref name="func"/>.</summary>
    public static void TailNative(LuaThread th, NativeFunction f, int func, int nargs, int want)
    {
        th.EnsureStack(func + Math.Max(want, 0));
        CallNative(th, f, func, nargs, want);
    }

    public static LuaException NotCallable(in Value v) => new($"attempt to call a {v.TypeName} value");
}

public enum Variant
{
    /// <summary>Register IR, packed 32-bit instructions, big switch, non-reentrant frames.</summary>
    SwitchPacked,
    /// <summary>Register IR, struct instructions, big switch, non-reentrant.</summary>
    SwitchStruct,
    /// <summary>Packed, big switch, reentrant (one .NET call per Lua call).</summary>
    SwitchPackedReentrant,
    /// <summary>Struct, big switch, reentrant.</summary>
    SwitchStructReentrant,
    /// <summary>Packed, handler table of function pointers, non-reentrant.</summary>
    HandlerTable,
    /// <summary>Stack-based lowering, big switch, non-reentrant.</summary>
    Stack,
    /// <summary>Packed, big switch, non-reentrant, entered from saved frame state: coroutines, pcall frames, continuations (calls spike).</summary>
    Resumable,
}

/// <summary>A Lua state running one interpreter variant.</summary>
public sealed partial class LuaEngine
{
    public LuaEngine(Variant variant, TextWriter? output = null, int maxDepth = 200_000,
        TableLayout layout = TableLayout.Node, bool specializeTables = true)
    {
        Variant = variant;
        Layout = layout;
        _tableLayout = layout;
        SpecializeTables = specializeTables;
        Globals = NewTable(0, 0);
        Thread = new LuaThread(maxDepth);
        Current = Thread;
        Output = output ?? TextWriter.Null;
        Stdlib.Open(this);
        if (variant == Variant.Resumable) CoroutineLib.Open(this);
    }

    public Variant Variant { get; }

    /// <summary>The compiled tier, if the host installed one (resumable variant only; tiered IL compiler spike).</summary>
    public ITierCompiler? Tier { get; set; }

    /// <summary>The table layout every table of this state uses (table spike).</summary>
    public TableLayout Layout { get; }

    /// <summary>False: the <see cref="Variant.SwitchPacked"/> interpreter reaches tables through virtual calls instead of a layout-specialised instantiation.</summary>
    public bool SpecializeTables { get; }

    public LuaTable Globals { get; }

    public LuaTable NewTable(int narr = 0, int nhash = 0) => LuaTable.Create(_tableLayout, narr, nhash);

    private TableLayout _tableLayout;
    private EngineOptions _options = EngineOptions.Default;

    /// <summary>The flyweights spike's candidates (design D2). Set once, right after construction.</summary>
    public EngineOptions Options
    {
        get => _options;
        init
        {
            _options = value;
            _tableLayout = value.TableShapes ? TableLayout.Shaped : Layout;
            Strings = value.StringFlyweights ? new StringCache() : null;
            CoroutinePool = value.CoroutinePool switch
            {
                PoolKind.ObjectPool => new ObjectPoolCoroutines(Thread.MaxDepth),
                PoolKind.FreeList => new FreeListCoroutines(),
                _ => null,
            };
        }
    }

    /// <summary>F2's string cache; null unless <see cref="EngineOptions.StringFlyweights"/>.</summary>
    public StringCache? Strings { get; private set; }

    /// <summary>F4's pool; null unless <see cref="EngineOptions.CoroutinePool"/> is set.</summary>
    public ICoroutinePool? CoroutinePool { get; private set; }
    public LuaThread Thread { get; }
    public TextWriter Output { get; }

    /// <summary>Reentrant variants: how deep the .NET-recursive interpreter got before the guard tripped (diagnostics).</summary>
    public int ReentrantDepth;

    public static Proto CompileProto(string source)
    {
        var p = Compiler.Compile(source);
        Packed.EncodeAll(p);
        StackLowering.LowerAll(p);
        return p;
    }

    public LuaClosure Load(string source) => Load(CompileProto(source));

    public LuaClosure Load(Proto p) => new(new RtProto(p), []);

    public Value Run(string source) => Call(Load(source));

    /// <summary>Calls a Lua function from the host and returns its first result.</summary>
#if INLINE_ARRAYS
    // C# 13 span params: the compiler puts a call's arguments in an inline array on the stack (design D2's small
    // fixed argument buffer, applied where the mini VM builds one, since its Lua subset has no varargs).
    public Value Call(LuaFunction fn, params ReadOnlySpan<Value> args)
#else
    public Value Call(LuaFunction fn, params Value[] args)
#endif
    {
        if (Variant == Variant.Resumable)
        {
            Span<Value> one = [default];
            Call(fn, args, one);
            return one[0];
        }

        var th = Thread;
        th.EnsureStack(args.Length + 2);
        th.Stack[0] = Value.FromObject(fn);
        for (var i = 0; i < args.Length; i++) th.Stack[1 + i] = args[i];
        if (fn is NativeFunction nf)
        {
            Ops.CallNative(th, nf, 0, args.Length, 1);
            return th.Stack[0];
        }

        var cl = (LuaClosure)fn;
        th.EnsureStack(1 + cl.Proto.FrameSize);
        for (var i = args.Length; i < cl.Proto.NumParams; i++) th.Stack[1 + i] = default;
        switch (Variant)
        {
            case Variant.SwitchPacked when !SpecializeTables: SwitchInterpreter<uint, PackedCode, NonReentrant, AnyOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.SwitchPacked when Layout == TableLayout.Dictionary: SwitchInterpreter<uint, PackedCode, NonReentrant, DictOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.SwitchPacked when Layout == TableLayout.Node: SwitchInterpreter<uint, PackedCode, NonReentrant, NodeOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.SwitchPacked when Layout == TableLayout.Open: SwitchInterpreter<uint, PackedCode, NonReentrant, OpenOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.SwitchPacked: SwitchInterpreter<uint, PackedCode, NonReentrant, AnyOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.SwitchStruct: SwitchInterpreter<Instr, StructCode, NonReentrant, AnyOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.SwitchPackedReentrant: SwitchInterpreter<uint, PackedCode, Reentrant, AnyOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.SwitchStructReentrant: SwitchInterpreter<Instr, StructCode, Reentrant, AnyOps>.Run(this, cl, 1, 0, 1); break;
            case Variant.HandlerTable: HandlerInterpreter.Run(this, cl, 1, 0, 1); break;
            default: StackInterpreter.Run(this, cl, 1, 0, 1); break;
        }

        th.CloseUpvals(0);
        return th.Stack[0];
    }
}

internal static class Stdlib
{
    public static void Open(LuaEngine e)
    {
        var g = e.Globals;
        g["print"] = new NativeFunction("print", (args, _) =>
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (i > 0) e.Output.Write('\t');
                e.Output.Write(args[i].ToString());
            }

            e.Output.Write('\n');
            return 0;
        });
        g["tostring"] = new NativeFunction("tostring", (args, r) =>
        {
            r[0] = args.Length == 0 ? "nil" : e.Strings is { } sc && args[0].IsNumber ? sc.FromNumber(args[0].Number) : args[0].ToString();
            return 1;
        });
        g["tonumber"] = new NativeFunction("tonumber", (args, r) =>
        {
            r[0] = args.Length > 0 && Ops.ToNumber(args[0], out var d) ? d : Value.Nil;
            return 1;
        });
        g["type"] = new NativeFunction("type", (args, r) =>
        {
            r[0] = args.Length > 0 ? args[0].TypeName : "nil";
            return 1;
        });
        g["setmetatable"] = new NativeFunction("setmetatable", (args, r) =>
        {
            var t = args[0].Ref as LuaTable ?? throw new LuaException("bad argument #1 to 'setmetatable' (table expected)");
            t.Metatable = args.Length > 1 ? args[1].Ref as LuaTable : null;
            r[0] = args[0];
            return 1;
        });
        g["getmetatable"] = new NativeFunction("getmetatable", (args, r) =>
        {
            r[0] = args.Length > 0 && args[0].Ref is LuaTable { Metatable: { } mt } ? mt : Value.Nil;
            return 1;
        });
        var next = new NativeFunction("next", (args, r) =>
        {
            var t = Table(args, 1, "next");
            var key = args.Length > 1 ? args[1] : default;
            if (Ops.RawNext(t, ref key, out var value))
            {
                r[0] = key;
                r[1] = value;
                return 2;
            }

            r[0] = default;
            return 1;
        });
        g["next"] = next;
        g["pairs"] = new NativeFunction("pairs", (args, r) =>
        {
            r[0] = next;
            r[1] = Table(args, 1, "pairs");
            r[2] = default;
            return 3;
        });
        var ipairsAux = new NativeFunction("ipairs_aux", (args, r) =>
        {
            var i = args[1].Number + 1;
            var v = Ops.RawGet((LuaTable)args[0].Ref!, i);
            if (v.IsNil)
            {
                r[0] = default;
                return 1;
            }

            r[0] = i;
            r[1] = v;
            return 2;
        });
        g["ipairs"] = new NativeFunction("ipairs", (args, r) =>
        {
            r[0] = ipairsAux;
            r[1] = Table(args, 1, "ipairs");
            r[2] = 0;
            return 3;
        });
        g["rawget"] = new NativeFunction("rawget", (args, r) =>
        {
            r[0] = Ops.RawGet(Table(args, 1, "rawget"), args.Length > 1 ? args[1] : default);
            return 1;
        });
        g["rawset"] = new NativeFunction("rawset", (args, r) =>
        {
            Ops.RawSet(Table(args, 1, "rawset"), args.Length > 1 ? args[1] : default, args.Length > 2 ? args[2] : default);
            r[0] = args[0];
            return 1;
        });
        g["rawequal"] = new NativeFunction("rawequal", (args, r) =>
        {
            r[0] = args.Length > 1 && args[0].Equals(args[1]);
            return 1;
        });
        g["assert"] = new NativeFunction("assert", (args, r) =>
        {
            if (args.Length == 0 || !args[0].IsTruthy) throw new LuaException(args.Length > 1 ? args[1].ToString() : "assertion failed!");
            r[0] = args[0];
            return 1;
        });
        g["collectgarbage"] = new NativeFunction("collectgarbage", (args, r) =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            r[0] = 0;
            return 1;
        });
        var table = e.NewTable();
        table["insert"] = new NativeFunction("insert", (args, r) =>
        {
            var t = Table(args, 1, "insert");
            if (args.Length == 2)
            {
                Ops.RawSet(t, Ops.RawLen(t) + 1, args[1]);
                return 0;
            }

            var n = Ops.RawLen(t);
            var pos = (int)args[1].Number;
            for (var i = n; i >= pos; i--) Ops.RawSet(t, i + 1, Ops.RawGet(t, i));
            Ops.RawSet(t, pos, args[2]);
            return 0;
        });
        table["remove"] = new NativeFunction("remove", (args, r) =>
        {
            var t = Table(args, 1, "remove");
            var n = Ops.RawLen(t);
            if (n == 0)
            {
                r[0] = default;
                return 1;
            }

            var pos = args.Length > 1 ? (int)args[1].Number : n;
            r[0] = Ops.RawGet(t, pos);
            for (var i = pos; i < n; i++) Ops.RawSet(t, i, Ops.RawGet(t, i + 1));
            Ops.RawSet(t, n, default);
            return 1;
        });
        g["table"] = table;
        g["error"] = new NativeFunction("error", (args, _) => throw new LuaException(args.Length > 0 ? args[0] : Value.Nil));

        var math = e.NewTable();
        math["sqrt"] = Num1("sqrt", Math.Sqrt);
        math["floor"] = Num1("floor", Math.Floor);
        math["abs"] = Num1("abs", Math.Abs);
        math["sin"] = Num1("sin", Math.Sin);
        math["cos"] = Num1("cos", Math.Cos);
        math["huge"] = double.PositiveInfinity;
        math["pi"] = Math.PI;
        g["math"] = math;
    }

    private static LuaTable Table(ReadOnlySpan<Value> args, int n, string fn) =>
        args.Length >= n && args[n - 1].Ref is LuaTable t ? t : throw new LuaException($"bad argument #{n} to '{fn}' (table expected)");

    private static NativeFunction Num1(string name, Func<double, double> f) => new(name, (args, r) =>
    {
        if (args.Length == 0 || !Ops.ToNumber(args[0], out var x)) throw new LuaException($"bad argument #1 to '{name}' (number expected)");
        r[0] = f(x);
        return 1;
    });
}
