using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>The bench scripts, compiled to C# with this project.</summary>
[LuaScripts("Scripts")]
internal static partial class BenchScripts;

/// <summary>
/// What loading a script costs: from source, and with the C# generated from it, whose functions are bound to it. The same
/// front end reads the text either way (add-build-time-lua D2).
/// </summary>
[MemoryDiagnoser]
public class ScriptLoadBenchmarks
{
    private readonly LuaEngine _engine = new();
    private LuaScript _script = null!;
    private byte[] _source = null!;

    [Params("fib", "nbody")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _script = BenchScripts.All[Script];
        _source = _script.Source.ToArray();
    }

    [Benchmark(Baseline = true)]
    public LuaLoadResult Source() => _engine.Load(_source, _script.ChunkName);

    [Benchmark]
    public LuaLoadResult BuildTime() => _engine.Load(_script);
}

/// <summary>
/// The interpreter on the spike's bench scripts (add-interpreter 6.2), and pcall_ok and pcall_error from the spike's
/// calls-bench corpus (add-base-library 4.3, gate: within 20% of the spike): looah against the spike's resumable interpreter,
/// the baseline whose design it implements (D-017, D-018, D-025), and against MoonSharp, NLua and Lua-CSharp. Each
/// engine loads the script once in setup; an op is one call of the script's global <c>bench()</c>. <c>LooahCompiled</c> is
/// looah with the runtime compiler (add-il-tier), once it has compiled what the script runs, and <c>LooahBuildTime</c> is
/// looah without it, on the C# generated from the script (add-build-time-lua).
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
    private LuaEngine _buildTime = null!;
    private LuaValue _buildTimeBench;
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

    /// <summary>The same with the C# generated from a bench script.</summary>
    public static (LuaEngine Engine, LuaValue Bench) LoadBuildTime(string name)
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        return Start(engine, engine.Load(BenchScripts.All[name]));
    }

    private static (LuaEngine Engine, LuaValue Bench) LoadLooah(LuaEngine engine, string source, params LuaLibrary[] others)
    {
        engine.Open(LuaLibraries.Safe);
        engine.Open(others);
        return Start(engine, engine.Load(source, "=bench"));
    }

    private static (LuaEngine Engine, LuaValue Bench) Start(LuaEngine engine, LuaLoadResult loaded)
    {
        engine.Call(((LuaLoadResult.Loaded)loaded).Function);
        return (engine, engine.Globals[engine.CreateString("bench")]);
    }

    [GlobalSetup]
    public void Setup()
    {
        var source = Read(Script);
        (_looah, _looahBench) = LoadLooah(source);
        (_compiled, _compiledBench) = LoadCompiled(source);
        (_buildTime, _buildTimeBench) = LoadBuildTime(Script);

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
    public double LooahBuildTime() => _buildTime.Call(_buildTimeBench).AsNumber();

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
            Console.WriteLine($"{name,-9} looah={b.Looah():R} compiled={b.LooahCompiled():R} buildtime={b.LooahBuildTime():R} spike={b.Spike():R} moon={b.MoonSharp():R} nlua={b.NLua():R} luacs={b.LuaCSharp():R}");
            b.Cleanup();
        }
    }
}
