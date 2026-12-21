using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using MiniVm;
using MiniVm.IlTier;

BenchmarkSwitcher.FromAssembly(typeof(TailCallBench).Assembly).Run(args);

/// <summary>
/// Tail-call spike (design D6): call-heavy scripts on the interpreter and the IL tier, before (main) and after the
/// change, and the IL tier's three tail-call strategies. <c>tailcalls</c> chains are 100,000 calls deep, within the
/// frame limit, so they also run on main, where every tail call pushes a frame.
/// </summary>
[MemoryDiagnoser]
public class TailCallBench
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    /// <summary>TAILBENCH_SCRIPTS and TAILBENCH_ENGINES (comma-separated) narrow a run, for focused A/B comparisons.</summary>
    [ParamsSource(nameof(Scripts))]
    public string Script { get; set; } = "";

    [ParamsSource(nameof(Engines))]
    public string Engine { get; set; } = "";

    public static IEnumerable<string> Scripts() => Pick("TAILBENCH_SCRIPTS", ["fib", "closures", "tailcalls"]);

#if BEFORE
    public static IEnumerable<string> Engines() => Pick("TAILBENCH_ENGINES", ["switch", "resumable", "il"]);
#else
    public static IEnumerable<string> Engines() => Pick("TAILBENCH_ENGINES", ["switch", "resumable", "il", "il-interpret", "il-direct"]);
#endif

    private static IEnumerable<string> Pick(string variable, string[] all) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } v ? v.Split(',').Where(all.Contains) : all;

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Engine == "switch" ? Variant.SwitchPacked : Variant.Resumable);
        if (Engine.StartsWith("il", StringComparison.Ordinal))
        {
            var options = new TierOptions { CallThreshold = 1 };
#if !BEFORE
            options = options with
            {
                TailCalls = Engine switch
                {
                    "il-interpret" => TailCallStrategy.Interpret,
                    "il-direct" => TailCallStrategy.DirectCall,
                    _ => TailCallStrategy.Trampoline,
                },
            };
#endif
            IlCompiler.Install(_engine, options);
        }

        _engine.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "bench", Script + ".lua")));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run() => _engine.Call(_bench).Number;
}
