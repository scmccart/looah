using BenchmarkDotNet.Attributes;
using Looah.Spikes.Interop;
using Looah.Spikes.Samples;

/// <summary>
/// Task 5.1: the type-coverage stubs against hand-written equivalents. Each hand-written stub does the least the
/// call needs (no overload search, no pooling), so the gap is the generated machinery's cost.
/// </summary>
[ShortRunJob]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkDotNet.Configs.BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class CoverageBenchmarks
{
    private static readonly LuaFunction HandDouble = new("hand.f", static (a, r) =>
    {
        r[0] = a[1].AsNumber > 0 ? "double" : "neg";
        return 1;
    });

    private static readonly LuaFunction HandDivMod = new("hand.divmod", static (a, r) =>
    {
        var x = (int)a[1].AsNumber;
        var y = (int)a[2].AsNumber;
        r[0] = x / y;
        if (r.Length > 1) r[1] = x % y;
        return 2;
    });

    private static readonly LuaFunction HandTotal = new("hand.total", static (a, r) =>
    {
        a[1].TryGetTable(out var t);
        var sum = 0.0;
        foreach (var v in t.ArrayPart) sum += v.AsNumber;
        r[0] = sum;
        return 1;
    });

    private static readonly LuaFunction HandTotalCopy = new("hand.total.copy", static (a, r) =>
    {
        a[1].TryGetTable(out var t);
        var xs = new double[t.Length];
        for (var i = 0; i < xs.Length; i++) xs[i] = t.ArrayPart[i].AsNumber;
        r[0] = new Spans().Total(xs);
        return 1;
    });

    private static readonly LuaFunction HandParse = new("hand.parse", static (a, r) =>
    {
        a[2].TryGetString(out var s);
        r[0] = int.Parse(s);
        return 1;
    });

    private readonly LuaValue[] _results = new LuaValue[2];
    private LuaValue _overloads;
    private LuaValue _shapes;
    private LuaValue _spans;
    private LuaValue _generics;
    private LuaValue _emitter;
    private LuaValue[] _half = null!;
    private LuaValue[] _divmod = null!;
    private LuaValue[] _sum = null!;
    private LuaValue[] _table = null!;
    private LuaValue[] _scale = null!;
    private LuaValue[] _parse = null!;
    private LuaValue[] _hit = null!;
    private Player _player = null!;
    private LuaFunction _f = null!, _divmodFn = null!, _sumFn = null!, _totalFn = null!, _scaleFn = null!, _parseFn = null!, _hitFn = null!;
    private Token _token = null!;

    [GlobalSetup]
    public void Setup()
    {
        _overloads = Overloads.ToLua(new Overloads());
        _shapes = Shapes.ToLua(new Shapes());
        _spans = Spans.ToLua(new Spans());
        _generics = Generics.ToLua(new Generics());
        var em = new Looah.Spikes.Samples.Emitter();
        _emitter = Looah.Spikes.Samples.Emitter.ToLua(em);
        var handler = new LuaFunction("handler", static (a, r) => 0);
        Span<LuaValue> one = new LuaValue[1];
        LuaOps.Invoke(_emitter, "add_damaged", [handler], one);
        var t = new LuaTable();
        for (var i = 1; i <= 16; i++) t.Add(i);
        _half = [0.5];
        _divmod = [7.0, 2.0];
        _sum = [1.0, 2.0, 3.0];
        _table = [t];
        _scale = [t, 1.0];
        _parse = ["int", "42"];
        _hit = ["orc", 3.0];
        _player = new Player();
        _token = new Token();
        static LuaFunction Fn(LuaValue obj, string name)
        {
            LuaOps.Index(obj, name).TryGetFunction(out var f);
            return f;
        }

        _f = Fn(_overloads, "f");
        _divmodFn = Fn(_shapes, "divmod");
        _sumFn = Fn(_shapes, "sum");
        _totalFn = Fn(_spans, "total");
        _scaleFn = Fn(_spans, "scale");
        _parseFn = Fn(_generics, "parse");
        _hitFn = Fn(_emitter, "hit");
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Overloads")]
    public int Overload_HandWritten() => HandDouble.Callback([_overloads, 0.5], _results);

    /// <summary>f(0.5) walks past the int, long and char tests of a 12-overload group.</summary>
    [Benchmark, BenchmarkCategory("Overloads")]
    public int Overload_Generated() => _f.Callback([_overloads, 0.5], _results);

    /// <summary>The same call through <c>obj:f(...)</c>: adds the <c>__index</c> lookup of the method.</summary>
    [Benchmark, BenchmarkCategory("Overloads")]
    public int Overload_ViaInvoke() => LuaOps.Invoke(_overloads, "f", _half, _results);

    [Benchmark(Baseline = true), BenchmarkCategory("Out")]
    public int Out_HandWritten() => HandDivMod.Callback([_shapes, 7.0, 2.0], _results);

    [Benchmark, BenchmarkCategory("Out")]
    public int Out_Generated() => _divmodFn.Callback([_shapes, 7.0, 2.0], _results);

    [Benchmark, BenchmarkCategory("Out")]
    public int Params_Generated() => _sumFn.Callback([_shapes, 1.0, 2.0, 3.0], _results);

    [Benchmark(Baseline = true), BenchmarkCategory("Span")]
    public int Span_HandWritten() => HandTotal.Callback([_spans, _table[0]], _results);

    [Benchmark, BenchmarkCategory("Span")]
    public int Span_HandCopy() => HandTotalCopy.Callback([_spans, _table[0]], _results);

    [Benchmark, BenchmarkCategory("Span")]
    public int Span_Generated() => _totalFn.Callback([_spans, _table[0]], _results);

    [Benchmark, BenchmarkCategory("Span")]
    public int SpanCopyBack_Generated() => _scaleFn.Callback([_spans, _table[0], 1.0], _results);

    [Benchmark(Baseline = true), BenchmarkCategory("Generic")]
    public int Generic_HandWritten() => HandParse.Callback([_generics, "int", "42"], _results);

    [Benchmark, BenchmarkCategory("Generic")]
    public int Generic_Generated() => _parseFn.Callback([_generics, "int", "42"], _results);

    [Benchmark(Baseline = true), BenchmarkCategory("Identity")]
    public LuaValue Identity_NewUserData() => LuaValue.FromUserData(new LuaUserData(_player, Player.LuaMetatable));

    [Benchmark, BenchmarkCategory("Identity")]
    public LuaValue Identity_Cached() => Player.ToLua(_player);

    [Benchmark, BenchmarkCategory("Identity")]
    public LuaValue Identity_OptedOut() => Token.ToLua(_token);

    /// <summary>A .NET event raised into one Lua handler through the cached delegate.</summary>
    [Benchmark, BenchmarkCategory("Event")]
    public int Event_Raise() => _hitFn.Callback([_emitter, "orc", 3.0], _results);
}
