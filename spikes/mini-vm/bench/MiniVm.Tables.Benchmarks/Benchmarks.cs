using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using MiniVm;

if (args is ["check"])
{
    // Every engine and layout must compute the same result, or the comparison is meaningless.
    foreach (var script in Scripts.All)
    {
        var c = new TableCompetitors { Script = script };
        c.Setup();
        var layouts = string.Join(" ", Enum.GetValues<TableConfig>().Select(cfg =>
        {
            var l = new Layouts { Script = script, Config = cfg };
            l.Setup();
            return $"{cfg}={l.Run():R}";
        }));
        Console.WriteLine($"{script,-13} {layouts} moon={c.MoonSharp():R} nlua={c.NLua():R} luacs={c.LuaCSharp():R}");
        c.Cleanup();
    }

    return;
}

var config = DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator);
BenchmarkSwitcher.FromAssembly(typeof(Layouts).Assembly).Run(args, config);

internal static class Scripts
{
    public static readonly string[] All = ["array", "hash_str", "hash_num", "globals", "oop", "iterate", "binary_trees", "nbody"];

    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "tables-bench", name + ".lua"));
}

public enum TableConfig
{
    Dictionary,
    Node,
    Open,
    /// <summary>Layout B reached through virtual calls (the interpreter not specialised per layout).</summary>
    NodeVirtual,
}

/// <summary>Each layout on each table workload; one call of the script's <c>bench()</c> per op (exploratory ShortRun, D-003).</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class Layouts
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    [Params("array", "hash_str", "hash_num", "globals", "oop", "iterate", "binary_trees", "nbody")]
    public string Script { get; set; } = "";

    [ParamsAllValues]
    public TableConfig Config { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var layout = Config switch
        {
            TableConfig.Dictionary => TableLayout.Dictionary,
            TableConfig.Open => TableLayout.Open,
            _ => TableLayout.Node,
        };
        _engine = new LuaEngine(Variant.SwitchPacked, layout: layout, specializeTables: Config != TableConfig.NodeVirtual);
        _engine.Run(Scripts.Read(Script));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run() => _engine.Call(_bench).Number;
}

/// <summary>The OOP workload with and without the metamethod cache (design D3).</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class MetaCache
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    [Params(TableLayout.Dictionary, TableLayout.Node, TableLayout.Open)]
    public TableLayout Layout { get; set; }

    [Params(true, false)]
    public bool Cache { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        Ops.MetaCacheEnabled = Cache;
        _engine = new LuaEngine(Variant.SwitchPacked, layout: Layout);
        _engine.Run(Scripts.Read("oop"));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Oop()
    {
        Ops.MetaCacheEnabled = Cache; // per-thread switch: set on the benchmark thread
        return _engine.Call(_bench).Number;
    }
}

/// <summary>Weak-table cost against a strong table, through the same raw API (design D4).</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class WeakTables
{
    private LuaTable _strong = null!;
    private LuaTable _weakK = null!;
    private LuaTable _weakV = null!;
    private Value[] _keys = null!;

    [GlobalSetup]
    public void Setup()
    {
        _keys = Enumerable.Range(0, 1000).Select(_ => (Value)LuaTable.Create(TableLayout.Node)).ToArray();
        _strong = LuaTable.Create(TableLayout.Node);
        _weakK = Make("k");
        _weakV = Make("v");
        foreach (var t in new[] { _strong, _weakK, _weakV })
            foreach (var k in _keys) Ops.RawSet(t, k, k);
    }

    private static LuaTable Make(string mode)
    {
        var t = LuaTable.Create(TableLayout.Node);
        var mt = LuaTable.Create(TableLayout.Node);
        mt["__mode"] = mode;
        t.Metatable = mt;
        return t;
    }

    private double Lookups(LuaTable t)
    {
        var n = 0.0;
        foreach (var k in _keys) n += Ops.RawGet(t, k).IsNil ? 0 : 1;
        return n;
    }

    [Benchmark(Baseline = true)]
    public double StrongGet() => Lookups(_strong);

    [Benchmark]
    public double WeakKeyGet() => Lookups(_weakK);

    [Benchmark]
    public double WeakValueGet() => Lookups(_weakV);

    [Benchmark]
    public double WeakKeyInsertAndClear()
    {
        var t = Make("k");
        foreach (var k in _keys) Ops.RawSet(t, k, 1);
        return t.Weak!.Count;
    }

    [Benchmark]
    public double StrongInsert()
    {
        var t = LuaTable.Create(TableLayout.Node);
        foreach (var k in _keys) t.Set(k, 1);
        return t.Length;
    }
}

/// <summary>mini-vm (layout chosen by parameter) against the other .NET Lua engines on the table workloads.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class TableCompetitors
{
    private LuaEngine _mini = null!;
    private LuaFunction _miniBench = null!;
    private global::MoonSharp.Interpreter.Script _moon = null!;
    private global::MoonSharp.Interpreter.DynValue _moonBench = null!;
    private global::NLua.Lua _nlua = null!;
    private global::NLua.LuaFunction _nluaBench = null!;
    private Lua.LuaState _luaCs = null!;
    private Lua.LuaValue _luaCsBench;

    [Params("array", "hash_str", "hash_num", "globals", "oop", "iterate", "binary_trees", "nbody")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        var source = Scripts.Read(Script);
        _mini = new LuaEngine(Variant.SwitchPacked, layout: TableLayout.Node);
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

/// <summary>The deciding run (default job, per D-003) on the workloads where ShortRun hinted at a difference.</summary>
[MemoryDiagnoser]
public class LayoutsFull
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;

    [Params("binary_trees", "globals", "hash_str", "oop")]
    public string Script { get; set; } = "";

    [Params(TableLayout.Dictionary, TableLayout.Node, TableLayout.Open)]
    public TableLayout Layout { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Variant.SwitchPacked, layout: Layout);
        _engine.Run(Scripts.Read(Script));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run() => _engine.Call(_bench).Number;
}
