using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using MiniVm;
using MiniVm.IlTier;

string[] scripts = ["fib", "loops", "closures", "strings", "nbody", "spectral"];

if (args is ["compile"])
{
    // Compile cost (design D4): emit time and IL per function, managed allocation of the emit, and the first call
    // (which includes the JIT compiling each DynamicMethod) against the second.
    Console.WriteLine("| Script | Functions | Instructions | IL bytes | Emit total | Emit per instr | Emit alloc per fn | 1st call | 2nd call | Interpreted call |");
    Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
    foreach (var s in scripts)
    {
        var e = new LuaEngine(Variant.Resumable);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var tier = IlCompiler.Install(e, new TierOptions { CallThreshold = 1 });
        e.Run(Scripts.Read(s));
        var bench = (LuaFunction)e.Globals["bench"].Ref!;
        var t1 = Stopwatch.GetTimestamp();
        e.Call(bench);
        var first = Stopwatch.GetElapsedTime(t1);
        var t2 = Stopwatch.GetTimestamp();
        e.Call(bench);
        var second = Stopwatch.GetElapsedTime(t2);
        var interp = new LuaEngine(Variant.Resumable);
        interp.Run(Scripts.Read(s));
        var ib = (LuaFunction)interp.Globals["bench"].Ref!;
        interp.Call(ib);
        var t3 = Stopwatch.GetTimestamp();
        interp.Call(ib);
        var interpreted = Stopwatch.GetElapsedTime(t3);

        // Emit allocation, measured alone on a fresh copy of the script's functions.
        var probe = new LuaEngine(Variant.Resumable);
        var root = probe.Load(Scripts.Read(s)).Proto;
        var protos = new List<RtProto>();
        void Walk(RtProto p)
        {
            protos.Add(p);
            foreach (var c in p.Protos) Walk(c);
        }

        Walk(root);
        var a0 = GC.GetAllocatedBytesForCurrentThread();
        foreach (var p in protos) IlCompiler.Compile(p, RegisterMode.SharedStack, out _);
        var alloc = (GC.GetAllocatedBytesForCurrentThread() - a0) / protos.Count;
        Console.WriteLine($"| {s} | {tier.Functions} | {tier.Instructions} | {tier.IlBytes} | {tier.CompileTime.TotalMilliseconds:F2} ms | {tier.CompileTime.TotalMicroseconds / tier.Instructions:F2} µs | {alloc / 1024.0:F1} KB | {first.TotalMilliseconds:F1} ms | {second.TotalMilliseconds:F1} ms | {interpreted.TotalMilliseconds:F1} ms |");
        _ = before;
    }

    return;
}

if (args is ["warmup"])
{
    // Warm-up curves (design D4): the first calls of bench() on a fresh engine, per mode, in ms.
    var modes = new (string Name, Func<LuaEngine, IlCompiler?> Setup)[]
    {
        ("interpreter", _ => null),
        ("inline 1000", e => IlCompiler.Install(e, new TierOptions())),
        ("background 1000", e => IlCompiler.Install(e, new TierOptions { Background = true })),
        ("inline 1", e => IlCompiler.Install(e, new TierOptions { CallThreshold = 1 })),
    };
    foreach (var s in scripts)
    {
        Console.WriteLine($"\n{s}: ms per call, calls 1..8");
        foreach (var (name, setup) in modes)
        {
            var e = new LuaEngine(Variant.Resumable);
            setup(e);
            e.Run(Scripts.Read(s));
            var bench = (LuaFunction)e.Globals["bench"].Ref!;
            var times = new List<string>();
            for (var i = 0; i < 8; i++)
            {
                var t = Stopwatch.GetTimestamp();
                e.Call(bench);
                times.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds.ToString("F1"));
            }

            Console.WriteLine($"  {name,-16} {string.Join("  ", times)}");
        }
    }

    return;
}

if (args is ["check"])
{
    foreach (var s in scripts)
    {
        var t = new Tiers { Script = s };
        t.Setup();
        Console.WriteLine($"{s,-9} interp={t.Interpreter():R} tiered={t.Tiered():R} shared={t.AlwaysShared():R} locals={t.AlwaysLocals():R} nlua={t.NLua():R}");
        t.Cleanup();
    }

    return;
}

BenchmarkSwitcher.FromAssembly(typeof(Tiers).Assembly).Run(args, DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator));

internal static class Scripts
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "bench", name + ".lua"));
}

/// <summary>
/// Task 4.2: the resumable interpreter, the tier (default thresholds), always-compiled in both register variants, the
/// dispatch spike's fastest interpreter, and the competitors, on the mini-vm scripts. One op is one <c>bench()</c> call.
/// </summary>
[ShortRunJob]
[MemoryDiagnoser]
public class Tiers
{
    private LuaEngine _interp = null!, _switch = null!, _tiered = null!, _shared = null!, _locals = null!;
    private LuaFunction _fInterp = null!, _fSwitch = null!, _fTiered = null!, _fShared = null!, _fLocals = null!;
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
        (_interp, _fInterp) = Make(Variant.Resumable, null);
        (_switch, _fSwitch) = Make(Variant.SwitchPacked, null);
        (_tiered, _fTiered) = Make(Variant.Resumable, new TierOptions());
        (_shared, _fShared) = Make(Variant.Resumable, new TierOptions { CallThreshold = 1 });
        (_locals, _fLocals) = Make(Variant.Resumable, new TierOptions { CallThreshold = 1, Mode = RegisterMode.Locals });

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

        (LuaEngine, LuaFunction) Make(Variant v, TierOptions? o)
        {
            var e = new LuaEngine(v);
            if (o is not null) IlCompiler.Install(e, o);
            e.Run(source);
            return (e, (LuaFunction)e.Globals["bench"].Ref!);
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _nlua.Dispose();

    [Benchmark(Baseline = true)]
    public double Interpreter() => _interp.Call(_fInterp).Number;

    [Benchmark]
    public double SwitchPacked() => _switch.Call(_fSwitch).Number;

    [Benchmark]
    public double Tiered() => _tiered.Call(_fTiered).Number;

    [Benchmark]
    public double AlwaysShared() => _shared.Call(_fShared).Number;

    [Benchmark]
    public double AlwaysLocals() => _locals.Call(_fLocals).Number;

    [Benchmark]
    public double MoonSharp() => _moon.Call(_moonBench).Number;

    [Benchmark]
    public double NLua() => Convert.ToDouble(_nluaBench.Call()[0]);

    [Benchmark]
    public double LuaCSharp() => Lua.LuaStateExtensions.CallAsync(_luaCs, _luaCsBench, [], default).AsTask().GetAwaiter().GetResult()[0].Read<double>();
}

/// <summary>Task 2.3: the cost of each kind of call crossing, 100k calls of a one-line function per op.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class Crossings
{
    private const string Source = """
        function f(x) return x end
        function run(n) local s = 0 for i = 1, n do s = s + f(i) end return s end
        """;

    private LuaEngine _e = null!;
    private LuaFunction _run = null!;

    [Params("interp->interp", "interp->compiled", "compiled->interp", "compiled->compiled")]
    public string Kind { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _e = new LuaEngine(Variant.Resumable);
        _e.Run(Source);
        _run = (LuaFunction)_e.Globals["run"].Ref!;
        var compiledCaller = Kind.StartsWith("compiled", StringComparison.Ordinal);
        var compiledCallee = Kind.EndsWith("compiled", StringComparison.Ordinal);
        if (compiledCaller) Compile("run");
        if (compiledCallee) Compile("f");
    }

    private void Compile(string name)
    {
        var cl = (LuaClosure)_e.Globals[name].Ref!;
        cl.Proto.Compiled = IlCompiler.Compile(cl.Proto, RegisterMode.SharedStack, out _);
    }

    [Benchmark]
    public double Run() => _e.Call(_run, 100_000.0).Number;
}
