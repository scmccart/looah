using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>
/// LuaJIT 3's bit operators against the same work through the <c>bit</c> library (add-luajit-3-syntax 4.2, D-098). An op
/// is one call of a function of <c>bitops.lua</c>, which runs 100,000 rounds of 11 operations. No other .NET engine has
/// the operators with 32-bit semantics to compare with.
/// </summary>
[MemoryDiagnoser]
public class BitOperatorBenchmarks
{
    private LuaEngine _engine = null!;
    private LuaValue _operators;
    private LuaValue _library;

    [GlobalSetup]
    public void Setup()
    {
        (_engine, _) = ScriptBenchmarks.LoadLooah(ScriptBenchmarks.Read("bitops"));
        _operators = _engine.Globals[_engine.CreateString("operators")];
        _library = _engine.Globals[_engine.CreateString("library")];
        if (Operators() != Library())
        {
            throw new InvalidOperationException("The operators and the library disagree.");
        }
    }

    [Benchmark(Baseline = true)]
    public double Library() => _engine.Call(_library).AsNumber();

    [Benchmark]
    public double Operators() => _engine.Call(_operators).AsNumber();
}
