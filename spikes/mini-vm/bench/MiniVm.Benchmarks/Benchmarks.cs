using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using MiniVm;

if (args is ["check"])
{
    // Every engine must compute the same result, or the comparison is meaningless.
    foreach (var script in new[] { "fib", "loops", "closures", "strings", "nbody", "spectral" })
    {
        var c = new Competitors { Script = script };
        c.Setup();
        Console.WriteLine($"{script,-9} mini={c.MiniVm():R} moon={c.MoonSharp():R} nlua={c.NLua():R} luacs={c.LuaCSharp():R}");
        c.Cleanup();
    }

    return;
}

var config = DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator);
BenchmarkSwitcher.FromAssembly(typeof(Dispatch).Assembly).Run(args, config);

internal static class Scripts
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "bench", name + ".lua"));
}

/// <summary>Each interpreter variant on each script: one call of the script's <c>bench()</c> per op (exploratory ShortRun, D-003).</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class Dispatch
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    [Params("fib", "loops", "closures", "strings", "nbody", "spectral")]
    public string Script { get; set; } = "";

    [ParamsAllValues]
    public Variant Variant { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Variant);
        _engine.Run(Scripts.Read(Script));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run() => _engine.Call(_bench).Number;
}

/// <summary>
/// mini-vm's chosen variant against the existing .NET Lua implementations on the same scripts (design D5).
/// Each engine loads the script once in setup; an op is one call of the global <c>bench()</c>.
/// </summary>
[ShortRunJob]
[MemoryDiagnoser]
public class Competitors
{
    private LuaEngine _mini = null!;
    private LuaFunction _miniBench = null!;
    private global::MoonSharp.Interpreter.Script _moon = null!;
    private global::MoonSharp.Interpreter.DynValue _moonBench = null!;
    private global::NLua.Lua _nlua = null!;
    private global::NLua.LuaFunction _nluaBench = null!;
    private Lua.LuaState _luaCs = null!;
    private Lua.LuaValue _luaCsBench;

    [Params("fib", "loops", "closures", "strings", "nbody", "spectral")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        var source = Scripts.Read(Script);

        _mini = new LuaEngine(Variant.SwitchPacked);
        _mini.Run(source);
        _miniBench = (LuaFunction)_mini.Globals["bench"].Ref!;

        _moon = new global::MoonSharp.Interpreter.Script(global::MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
        _moon.DoString(source);
        _moonBench = _moon.Globals.Get("bench");

        _nlua = new global::NLua.Lua();
        _nlua.DoString(source);
        _nluaBench = _nlua.GetFunction("bench");

        _luaCs = Lua.LuaState.Create();
        Lua.Standard.OpenLibsExtensions.OpenStandardLibraries(_luaCs);
        Lua.LuaStateExtensions.DoStringAsync(_luaCs, source, "bench", default).AsTask().GetAwaiter().GetResult();
        _luaCsBench = _luaCs.Environment["bench"];
    }

    [GlobalCleanup]
    public void Cleanup() => _nlua.Dispose();

    [Benchmark(Baseline = true)]
    public double MiniVm() => _mini.Call(_miniBench).Number;

    [Benchmark]
    public double MoonSharp() => _moon.Call(_moonBench).Number;

    [Benchmark]
    public double NLua() => Convert.ToDouble(_nluaBench.Call()[0]);

    [Benchmark]
    public double LuaCSharp() => Lua.LuaStateExtensions.CallAsync(_luaCs, _luaCsBench, [], default).AsTask().GetAwaiter().GetResult()[0].Read<double>();
}

/// <summary>The deciding run (default job, not ShortRun, per D-003) for the register variants that ShortRun could not separate.</summary>
[MemoryDiagnoser]
public class DispatchFull
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    [Params("fib", "loops", "nbody", "spectral")]
    public string Script { get; set; } = "";

    [Params(Variant.SwitchPacked, Variant.SwitchStruct, Variant.SwitchPackedReentrant, Variant.HandlerTable)]
    public Variant Variant { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Variant);
        _engine.Run(Scripts.Read(Script));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run() => _engine.Call(_bench).Number;
}
