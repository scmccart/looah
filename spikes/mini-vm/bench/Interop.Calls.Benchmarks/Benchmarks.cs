using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using MiniVm;
using MiniVm.Interop;

if (args is ["check"])
{
    // Every engine must compute the same result, or the comparison is meaningless.
    foreach (var script in Scripts.Calls)
    {
        var c = new ScriptCompetitors { Script = script };
        c.Setup();
        Console.WriteLine($"{script,-19} mini={c.MiniVm():R} moon={c.MoonSharp():R} nlua={c.NLua():R} luacs={c.LuaCSharp():R}");
        c.Cleanup();
    }

    var calls = new CallStyles();
    calls.Setup();
    Console.WriteLine($"calls untyped={calls.MiniUntyped()} invoke={calls.MiniInvoke()} adapter={calls.MiniAdapter()} moon={calls.MoonSharp()} nlua={calls.NLua()} luacs={calls.LuaCSharp()}");
    calls.Cleanup();
    return;
}

var config = DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator);
BenchmarkSwitcher.FromAssembly(typeof(CallStyles).Assembly).Run(args, config);

internal static class Scripts
{
    public static readonly string[] Calls = ["coroutine_pingpong", "coroutine_create", "pcall_ok", "pcall_error", "callback"];

    public static string Read(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", dir, name + ".lua"));
}

[LuaContract]
public delegate double Adder(double a, double b);

/// <summary>Task 2.4: one host→Lua call of <c>add(a, b)</c>, three ways in the mini VM and each competitor's usual API. 1,000 calls per operation.</summary>
[MemoryDiagnoser]
public class CallStyles
{
    private const int N = 1000;
    private const string Source = "function add(a, b) return a + b end";
    private LuaEngine _mini = null!;
    private LuaFunction _add = null!;
    private Adder _adapter = null!;
    private readonly Value[] _args = new Value[2];
    private readonly Value[] _results = new Value[1];
    private global::MoonSharp.Interpreter.Script _moon = null!;
    private global::MoonSharp.Interpreter.DynValue _moonAdd = null!;
    private global::NLua.Lua _nlua = null!;
    private global::NLua.LuaFunction _nluaAdd = null!;
    private Lua.LuaState _luaCs = null!;
    private Lua.LuaValue _luaCsAdd;

    [GlobalSetup]
    public void Setup()
    {
        _mini = new LuaEngine(Variant.Resumable);
        _mini.Run(Source);
        _add = (LuaFunction)_mini.Globals["add"].Ref!;
        _adapter = AdderLua.Wrap(_mini, _add);

        _moon = new global::MoonSharp.Interpreter.Script(global::MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
        _moon.DoString(Source);
        _moonAdd = _moon.Globals.Get("add");

        _nlua = new global::NLua.Lua();
        _nlua.DoString(Source);
        _nluaAdd = _nlua.GetFunction("add");

        _luaCs = Lua.LuaState.Create();
        Lua.LuaStateExtensions.DoStringAsync(_luaCs, Source, "calls", default).AsTask().GetAwaiter().GetResult();
        _luaCsAdd = _luaCs.Environment["add"];
    }

    [GlobalCleanup]
    public void Cleanup() => _nlua.Dispose();

    [Benchmark(Baseline = true, OperationsPerInvoke = N)]
    public double MiniUntyped()
    {
        var s = 0.0;
        for (var i = 0; i < N; i++)
        {
            _args[0] = i;
            _args[1] = 1.0;
            _mini.Call(_add, _args, _results);
            s += _results[0].Number;
        }

        return s;
    }

    /// <summary>C# modelling spike: <c>Call(fn, params …)</c>, an array per call, or an inline array with -p:InlineArrays=true.</summary>
    [Benchmark(OperationsPerInvoke = N)]
    public double MiniParams()
    {
        var s = 0.0;
        for (var i = 0; i < N; i++) s += _mini.Call(_add, i, 1.0).Number;
        return s;
    }

    [Benchmark(OperationsPerInvoke = N)]
    public double MiniInvoke()
    {
        var s = 0.0;
        for (var i = 0; i < N; i++) s += _mini.Invoke<double, double, double>(_add, i, 1);
        return s;
    }

    [Benchmark(OperationsPerInvoke = N)]
    public double MiniAdapter()
    {
        var s = 0.0;
        for (var i = 0; i < N; i++) s += _adapter(i, 1);
        return s;
    }

    [Benchmark(OperationsPerInvoke = N)]
    public double MoonSharp()
    {
        var s = 0.0;
        for (var i = 0; i < N; i++) s += _moon.Call(_moonAdd, (double)i, 1.0).Number;
        return s;
    }

    [Benchmark(OperationsPerInvoke = N)]
    public double NLua()
    {
        var s = 0.0;
        for (var i = 0; i < N; i++) s += Convert.ToDouble(_nluaAdd.Call((double)i, 1.0)[0]);
        return s;
    }

    [Benchmark(OperationsPerInvoke = N)]
    public double LuaCSharp()
    {
        var s = 0.0;
        for (var i = 0; i < N; i++)
            s += Lua.LuaStateExtensions.CallAsync(_luaCs, _luaCsAdd, [i, 1.0], default).AsTask().GetAwaiter().GetResult()[0].Read<double>();
        return s;
    }
}

/// <summary>Tasks 3.4 and 4.2: coroutine, pcall/error and callback scripts across engines.</summary>
[MemoryDiagnoser]
public class ScriptCompetitors
{
    private LuaEngine _mini = null!;
    private LuaFunction _miniBench = null!;
    private global::MoonSharp.Interpreter.Script _moon = null!;
    private global::MoonSharp.Interpreter.DynValue _moonBench = null!;
    private global::NLua.Lua _nlua = null!;
    private global::NLua.LuaFunction _nluaBench = null!;
    private Lua.LuaState _luaCs = null!;
    private Lua.LuaValue _luaCsBench;

    [Params("coroutine_pingpong", "coroutine_create", "pcall_ok", "pcall_error", "callback")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        var source = Scripts.Read("calls-bench", Script);
        _mini = new LuaEngine(Variant.Resumable);
        _mini.Globals["inc"] = new NativeFunction("inc", static (args, r) =>
        {
            r[0] = args[0].Number + 1;
            return 1;
        });
        _mini.Run(source);
        _miniBench = (LuaFunction)_mini.Globals["bench"].Ref!;

        _moon = new global::MoonSharp.Interpreter.Script(global::MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
        _moon.Globals["inc"] = global::MoonSharp.Interpreter.DynValue.NewCallback(static (_, a) => global::MoonSharp.Interpreter.DynValue.NewNumber(a[0].Number + 1));
        _moon.DoString(source);
        _moonBench = _moon.Globals.Get("bench");

        _nlua = new global::NLua.Lua();
        _nlua["inc"] = new Func<double, double>(static x => x + 1);
        _nlua.DoString(source);
        _nluaBench = _nlua.GetFunction("bench");

        _luaCs = Lua.LuaState.Create();
        Lua.Standard.OpenLibsExtensions.OpenStandardLibraries(_luaCs);
        _luaCs.Environment["inc"] = new Lua.LuaFunction(static (context, _) =>
        {
            context.Return(context.GetArgument<double>(0) + 1);
            return new(1);
        });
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

/// <summary>Task 3.4: non-yielding callbacks must cost the same under the continuation convention.</summary>
[MemoryDiagnoser]
public class Callbacks
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    public enum Kind
    {
        /// <summary>NativeFunction on the dispatch spike's interpreter (SwitchPacked): the pre-spike baseline.</summary>
        NativeOnSwitchPacked,
        NativeOnResumable,
        ContextOnResumable,
    }

    [Params(Kind.NativeOnSwitchPacked, Kind.NativeOnResumable, Kind.ContextOnResumable)]
    public Kind Callback { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Callback == Kind.NativeOnSwitchPacked ? Variant.SwitchPacked : Variant.Resumable);
        _engine.Globals["inc"] = Callback == Kind.ContextOnResumable
            ? new ContextFunction("inc", static (ref LuaCallContext ctx) =>
            {
                ctx.Results[0] = ctx.Args[0].Number + 1;
                return 1;
            })
            : new NativeFunction("inc", static (args, r) =>
            {
                r[0] = args[0].Number + 1;
                return 1;
            });
        _engine.Run(Scripts.Read("calls-bench", "callback"));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run() => _engine.Call(_bench).Number;
}

/// <summary>Task 3.4: the host resumes a coroutine that yields from Lua, from a .NET function, or from a .NET function with a continuation. 1,000 resumes per operation.</summary>
[MemoryDiagnoser]
public class Continuations
{
    private const int N = 1000;
    private LuaEngine _engine = null!;
    private LuaThread _co = null!;
    private readonly Value[] _results = new Value[1];

    [Params("lua_yield", "dotnet_yield", "dotnet_continuation")]
    public string Kind { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Variant.Resumable);
        _engine.Globals["plain"] = new ContextFunction("plain", static (ref LuaCallContext ctx) => ctx.Yield(ctx.Args));
        _engine.Globals["cont"] = new ContextFunction("cont", static (ref LuaCallContext ctx) =>
            ctx.Yield(ctx.Args, static (ref LuaCallContext k, object? _) =>
            {
                k.Results[0] = k.Args.Length > 0 ? k.Args[0] : default;
                return 1;
            }));
        var call = Kind switch
        {
            "lua_yield" => "coroutine.yield(i)",
            "dotnet_yield" => "plain(i)",
            _ => "cont(i)",
        };
        _engine.Run($"function body() local i = 0 while true do i = i + 1 {call} end end");
        _co = _engine.NewCoroutine((LuaFunction)_engine.Globals["body"].Ref!);
    }

    [Benchmark(OperationsPerInvoke = N)]
    public double Resume()
    {
        for (var i = 0; i < N; i++) _engine.Resume(_co, [], _results, out _);
        return _results[0].Number;
    }
}

/// <summary>What resumability costs the interpreter: the dispatch corpus on the dispatch spike's loop and on the resumable loop.</summary>
[MemoryDiagnoser]
public class ResumableOverhead
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    [Params("fib", "loops", "closures", "nbody", "spectral", "strings")]
    public string Script { get; set; } = "";

    [Params(Variant.SwitchPacked, Variant.Resumable)]
    public Variant Variant { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Variant);
        _engine.Run(Scripts.Read("bench", Script));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run() => _engine.Call(_bench).Number;
}

/// <summary>Task 4.1: one <c>Tick(0.25)</c> with N coroutines parked on <c>wait</c>; staggered so a quarter wake each tick, or none.</summary>
[MemoryDiagnoser]
public class SchedulerTick
{
    private LuaScheduler _scheduler = null!;

    [Params(1_000, 10_000)]
    public int N { get; set; }

    [Params(true, false)]
    public bool QuarterDue { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var e = new LuaEngine(Variant.Resumable);
        _scheduler = new LuaScheduler(e);
        e.Run("""
            function worker(offset, period)
              wait(offset)
              local n = 0
              while true do n = n + 1 wait(period) end
            end
            """);
        var worker = (LuaFunction)e.Globals["worker"].Ref!;
        for (var i = 0; i < N; i++)
            _scheduler.Start(worker, [QuarterDue ? 0.25 * (1 + (i % 4)) : 1e9, QuarterDue ? 1.0 : 1e9]);
    }

    [Benchmark]
    public void Tick() => _scheduler.Tick(0.25);
}
