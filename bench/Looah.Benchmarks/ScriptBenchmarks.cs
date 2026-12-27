using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>
/// The interpreter on the spike's bench scripts (add-interpreter 6.2), and pcall_ok and pcall_error from the spike's
/// calls-bench corpus (add-base-library 4.3, gate: within 20% of the spike): looah against the spike's resumable interpreter,
/// the baseline whose design it implements (D-017, D-018, D-025), and against MoonSharp, NLua and Lua-CSharp. Each
/// engine loads the script once in setup; an op is one call of the script's global <c>bench()</c>. <c>LooahCompiled</c> is
/// looah with the runtime compiler (add-il-tier), once it has compiled what the script runs.
/// </summary>
/// <remarks>
/// Gate (design, risks): no script more than 10% slower than the spike, or the cause is explained and logged. The
/// scripts need only <c>math.sqrt</c> and <c>math.pi</c> from the standard library, which every engine opens.
/// </remarks>
[MemoryDiagnoser]
public class ScriptBenchmarks
{
    // A property: BenchmarkDotNet's ParamsSource doesn't read fields.
    public static string[] Names { get; } =
    [
        "fib", "loops", "closures", "strings", "nbody", "spectral", "tailcalls", "pcall_ok", "pcall_error", "coroutines",
        "frame_particles", "frame_ui", "frame_ai", "frame_events",
    ];

    private LuaEngine _looah = null!;
    private LuaValue _looahBench;
    private LuaEngine _compiled = null!;
    private LuaValue _compiledBench;
    private MiniVm.LuaEngine _spike = null!;
    private MiniVm.LuaFunction _spikeBench = null!;
    private global::MoonSharp.Interpreter.Script _moon = null!;
    private global::MoonSharp.Interpreter.DynValue _moonBench = null!;
    private global::NLua.Lua _nlua = null!;
    private global::NLua.LuaFunction _nluaBench = null!;
    private Lua.LuaState _luaCs = null!;
    private Lua.LuaValue _luaCsBench;

    [ParamsSource(nameof(Names))]
    public string Script { get; set; } = "";

    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scripts", name + ".lua"));

    /// <summary>A looah engine with the script loaded, and its bench function.</summary>
    public static (LuaEngine Engine, LuaValue Bench) LoadLooah(string source, params LuaLibrary[] others) =>
        LoadLooah(new LuaEngine(), source, others);

    /// <summary>The same with the runtime compiler, on this thread at the usual thresholds, so that the warmup's last iterations have all of it.</summary>
    public static (LuaEngine Engine, LuaValue Bench) LoadCompiled(string source) =>
        LoadLooah(new LuaEngine(new LuaEngineOptions { Compiler = new LuaIlCompiler(new LuaIlCompilerOptions { Background = false }) }), source);

    private static (LuaEngine Engine, LuaValue Bench) LoadLooah(LuaEngine engine, string source, params LuaLibrary[] others)
    {
        engine.Open(LuaLibraries.Safe);
        engine.Open(others);
        var loaded = (LuaLoadResult.Loaded)engine.Load(source, "=bench");
        engine.Call(loaded.Function);
        return (engine, engine.Globals[engine.CreateString("bench")]);
    }

    [GlobalSetup]
    public void Setup()
    {
        var source = Read(Script);
        (_looah, _looahBench) = LoadLooah(source);
        (_compiled, _compiledBench) = LoadCompiled(source);

        _spike = new MiniVm.LuaEngine(MiniVm.Variant.Resumable);
        _spike.Run(source);
        _spikeBench = (MiniVm.LuaFunction)_spike.Globals["bench"].Ref!;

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
    public double Spike() => _spike.Call(_spikeBench).Number;

    [Benchmark]
    public double Looah() => _looah.Call(_looahBench).AsNumber();

    [Benchmark]
    public double LooahCompiled() => _compiled.Call(_compiledBench).AsNumber();

    [Benchmark]
    public double MoonSharp() => _moon.Call(_moonBench).Number;

    [Benchmark]
    public double NLua() => Convert.ToDouble(_nluaBench.Call()[0], System.Globalization.CultureInfo.InvariantCulture);

    [Benchmark]
    public double LuaCSharp() =>
        Lua.LuaStateExtensions.CallAsync(_luaCs, _luaCsBench, [], default).AsTask().GetAwaiter().GetResult()[0].Read<double>();

    /// <summary>Prints every engine's result for every script: they must agree, or the comparison is meaningless.</summary>
    public static void Check()
    {
        foreach (var name in Names)
        {
            var b = new ScriptBenchmarks { Script = name };
            b.Setup();
            Console.WriteLine($"{name,-9} looah={b.Looah():R} compiled={b.LooahCompiled():R} spike={b.Spike():R} moon={b.MoonSharp():R} nlua={b.NLua():R} luacs={b.LuaCSharp():R}");
            b.Cleanup();
        }
    }
}
