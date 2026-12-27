using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>
/// The scripts of <see cref="ScriptBenchmarks"/> as a host runs those it doesn't trust: with a count hook that looks
/// at a budget every 10,000 instructions (compile-under-count-hook), interpreted and with the runtime compiler.
/// Compare with <see cref="ScriptBenchmarks"/> for what the hook costs.
/// </summary>
[MemoryDiagnoser]
public class BudgetBenchmarks
{
    private LuaEngine _interpreted = null!;
    private LuaValue _interpretedBench;
    private LuaEngine _compiled = null!;
    private LuaValue _compiledBench;

    [ParamsSource(nameof(Names))]
    public string Script { get; set; } = "";

    public static string[] Names => ScriptBenchmarks.Names;

    [GlobalSetup]
    public void Setup()
    {
        var source = ScriptBenchmarks.Read(Script);
        (_interpreted, _interpretedBench) = ScriptBenchmarks.LoadLooah(new LuaEngine(), source);
        var compiler = new LuaIlCompiler(new LuaIlCompilerOptions { Background = false });
        (_compiled, _compiledBench) = ScriptBenchmarks.LoadLooah(new LuaEngine(new LuaEngineOptions { Compiler = compiler }), source);
        SetBudget(_interpreted);
        SetBudget(_compiled);
    }

    [Benchmark(Baseline = true)]
    public double Looah() => _interpreted.Call(_interpretedBench).AsNumber();

    [Benchmark]
    public double LooahCompiled() => _compiled.Call(_compiledBench).AsNumber();

    private static void SetBudget(LuaEngine engine)
    {
        var left = long.MaxValue;
        var hook = engine.CreateFunction("budget", (ref LuaCallContext _) => --left > 0 ? 0 : throw new LuaException("too many instructions"));
        engine.MainThread.SetHook(hook, LuaHookMask.Count, 10_000);
    }
}
