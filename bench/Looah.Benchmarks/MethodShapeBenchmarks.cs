using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>Methods of each shape, that do next to nothing.</summary>
[LuaObject]
public sealed partial class BenchTools
{
    [LuaMember]
    public double One(double value) => value;

    [LuaMember]
    public double Two(int value) => value;

    [LuaMember]
    public double Two(string value) => value.Length;

    [LuaMember]
    public double Many(int value) => value;

    [LuaMember]
    public double Many(long value) => value;

    [LuaMember]
    public double Many(double value) => value;

    [LuaMember]
    public double Many(bool value) => value ? 1 : 0;

    [LuaMember]
    public double Many(BenchTools value) => value is null ? 0 : 1;

    [LuaMember]
    public double Many(BenchKeeper value) => value is null ? 0 : 1;

    [LuaMember]
    public double Many(LuaTable value) => value is null ? 0 : 1;

    [LuaMember]
    public double Many(LuaFunction value) => value is null ? 0 : 1;

    [LuaMember]
    public double Many(int a, int b) => a + b;

    [LuaMember]
    public double Many(int a, bool b) => b ? a : 0;

    [LuaMember]
    public double Many(double a, double b) => a + b;

    [LuaMember]
    public double Many(BenchTools a, double b) => a is null ? 0 : b;

    [LuaMember]
    public double Optional(double value = 1) => value;

    [LuaMember]
    public bool TryGet(int key, out double value)
    {
        value = key;
        return true;
    }

    [LuaMember]
    public double Array(double[] values) => values.Length;

    [LuaMember]
    public double Span(ReadOnlySpan<double> values) => values.Length;

    [LuaMember]
    public double Stored(Span<double> values) => values.Length;

    [LuaMember]
    public double Rest(params double[] values) => values.Length;

    [LuaMember]
    public double RestSpan(params ReadOnlySpan<double> values) => values.Length;

    /// <summary>What the generator is compared with: overloads told apart by hand.</summary>
    [LuaMember]
    public int ByHand(ref LuaCallContext c) =>
        c[1].TryGetNumber(out var n) ? c.Return(Two((int)n)) : c.Return(Two(c.CheckString(1).ToString()));

    /// <summary>The same for a list.</summary>
    [LuaMember]
    public int ListByHand(ref LuaCallContext c)
    {
        var table = c.CheckTable(1);
        Span<double> values = stackalloc double[16];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = table[i + 1].TryGetNumber(out var n) ? n : 0;
        }

        return c.Return(Span(values));
    }
}

/// <summary>A script's call of a generated method, by the shape of its parameters (D-091). An op is one of 1,000 calls.</summary>
[MemoryDiagnoser]
public class MethodShapeBenchmarks
{
    private const int Uses = 1000;

    private LuaEngine _engine = null!;
    private LuaFunction _function = null!;
    private LuaValue _object;

    [Params("one(i)", "by_hand(i)", "two(i)", "many(i)", "many(0.5)", "many(f)", "many(i, i)", "many(o, i)", "optional()", "try_get(i)",
        "list_by_hand(v)", "array(v)", "span(v)", "stored(v)", "rest(1, 2, 3)", "rest_span(1, 2, 3)")]
    public string Call { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        var source = $$"""
            local v, f = {}, function() end
            for i = 1, 16 do v[i] = i end
            return function(o) for i = 1, {{Uses}} do local a, b = o:{{Call}} end end
            """;
        var chunk = (LuaLoadResult.Loaded)_engine.Load(source, "=bench");
        _function = _engine.Call(chunk.Function).TryGetFunction(out var f) ? f : throw new InvalidOperationException();
        _object = _engine.Binding<BenchTools.LuaBinding>().ToLua(new BenchTools());
        _engine.Call(_function, _object);
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public void Run() => _engine.Call(_function, _object);
}
