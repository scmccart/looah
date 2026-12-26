using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>Functions that do next to nothing.</summary>
[LuaModule("m")]
public sealed partial class BenchModule
{
    private readonly double _step = 1;

    [LuaMember]
    public static double Add(double a, double b) => a + b;

    [LuaMember]
    public double Next(double value) => value + _step;

    [LuaMember]
    public static double Length(string text) => text.Length;
}

/// <summary>
/// A script's calls of a module's functions (D-094), and of the same functions written by hand, in the table "h". An op is one
/// of 1,000 calls.
/// </summary>
[MemoryDiagnoser]
public class ModuleBenchmarks
{
    private const int Uses = 1000;

    private LuaEngine _engine = null!;
    private LuaFunction _function = null!;

    [Params("m.add(i, 1)", "h.add(i, 1)", "m.next(i)", "h.next(i)", "m.length('abc')", "h.length('abc')")]
    public string Call { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _engine.Open(new BenchModule());
        var hand = _engine.CreateTable();
        var step = 1.0;
        Set("add", static (ref LuaCallContext c) => c.Return(c.Argument<double>(0) + c.Argument<double>(1)));
        Set("next", (ref LuaCallContext c) => c.Return(c.Argument<double>(0) + step));
        Set("length", static (ref LuaCallContext c) => c.Return(c.Argument<string>(0).Length));
        _engine.Globals[_engine.CreateString("h")] = hand;
        var chunk = (LuaLoadResult.Loaded)_engine.Load(
            $"local m, h = m, h return function() for i = 1, {Uses} do local x = {Call} end end", "=bench");
        _function = _engine.Call(chunk.Function).TryGetFunction(out var f) ? f : throw new InvalidOperationException();
        Run();

        void Set(string name, LuaHostFunction body) => hand[_engine.CreateString(name)] = _engine.CreateFunction(name, body);
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public void Run() => _engine.Call(_function);
}
