using System.Buffers;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Flyweights;
using MiniVm;

// Modes:
//   frames [--repeat N] [--frames N] [--only name]   the frame harness (design D1), markdown tables
//   competitors [--frames N]                         the frame scripts on MoonSharp, Lua-CSharp and NLua
//   (anything else)                                  BenchmarkDotNet's switcher
Console.OutputEncoding = System.Text.Encoding.UTF8;
var opt = new Dictionary<string, string>();
for (var i = 1; i + 1 < args.Length; i += 2) opt[args[i].TrimStart('-')] = args[i + 1];
int Opt(string k, int d) => opt.TryGetValue(k, out var v) ? int.Parse(v) : d;

switch (args.FirstOrDefault())
{
    case "frames":
        FrameHarness.RunAll(Console.Out, Opt("repeat", 5), Opt("frames", 2000),
            opt.TryGetValue("only", out var only) ? n => n.StartsWith(only, StringComparison.Ordinal) : null);
        break;
    case "strings-stats":
        // F2's hit rate on the ui workload: why the cache saves bytes but costs pause time.
        var ui = new FrameRunner(File.ReadAllText(FrameHarness.CorpusPath("frames", "ui")), new() { StringFlyweights = true });
        for (var f = 0; f < 2200; f++) ui.Frame(1.0 / 60);
        var sc = ui.Engine.Strings!;
        Console.WriteLine($"hits {sc.Hits:N0}, misses {sc.Misses:N0}, hit rate {100.0 * sc.Hits / (sc.Hits + sc.Misses):F1}%");
        break;
    case "competitors":
        Competitors.Run(Console.Out, Opt("repeat", 5), Opt("frames", 2000));
        break;
    default:
        BenchmarkSwitcher.FromAssembly(typeof(FrameHarness).Assembly).Run(args);
        break;
}

/// <summary>F1: one table's cost, shaped against layout B, built the way <c>{ x = 1, y = 2, z = 3 }</c> builds it.</summary>
[MemoryDiagnoser]
public class ShapedTables
{
    private static readonly Value X = "x", Y = "y", Z = "z";
    private LuaTable _node = null!;
    private LuaTable _shaped = null!;

    [GlobalSetup]
    public void Setup()
    {
        _node = Build(TableLayout.Node);
        _shaped = Build(TableLayout.Shaped);
    }

    private static LuaTable Build(TableLayout layout)
    {
        var t = LuaTable.Create(layout, 0, 3);
        t.Set(X, 1.0);
        t.Set(Y, 2.0);
        t.Set(Z, 3.0);
        return t;
    }

    [Benchmark(Baseline = true)]
    public LuaTable Create_Node() => Build(TableLayout.Node);

    [Benchmark]
    public LuaTable Create_Shaped() => Build(TableLayout.Shaped);

    [Benchmark(OperationsPerInvoke = 3)]
    public double Read_Node() => _node.Get(X).Number + _node.Get(Y).Number + _node.Get(Z).Number;

    [Benchmark(OperationsPerInvoke = 3)]
    public double Read_Shaped() => _shaped.Get(X).Number + _shaped.Get(Y).Number + _shaped.Get(Z).Number;

    [Benchmark(OperationsPerInvoke = 3)]
    public void Write_Node()
    {
        _node.Set(X, 4.0);
        _node.Set(Y, 5.0);
        _node.Set(Z, 6.0);
    }

    [Benchmark(OperationsPerInvoke = 3)]
    public void Write_Shaped()
    {
        _shaped.Set(X, 4.0);
        _shaped.Set(Y, 5.0);
        _shaped.Set(Z, 6.0);
    }
}

/// <summary>F2: a concatenation whose result is already cached (hit), one that never repeats (miss), and the plain path.</summary>
[MemoryDiagnoser]
public class StringFlyweights
{
    private readonly StringCache _cache = new();
    private readonly Value _label = "hp: ";
    private readonly Value _hp = 42.0;
    private int _n;

    [Benchmark(Baseline = true)]
    public Value Concat_Plain() => Ops.Concat(_label, _hp);

    [Benchmark]
    public Value Concat_CacheHit() => _cache.Concat(_label, _hp);

    [Benchmark]
    public Value Concat_CacheMiss() => _cache.Concat(_label, 100_000.0 + _n++);

    [Benchmark]
    public Value ToString_Plain() => Value.FormatNumber(1234.0);

    [Benchmark]
    public string ToString_Cached() => _cache.FromNumber(1234.0);
}

/// <summary>F4/F5: renting and returning one object or buffer, against allocating it.</summary>
[MemoryDiagnoser]
public class Pools
{
    private readonly ObjectPoolCoroutines _objectPool = new(200_000);
    private readonly FreeListCoroutines _freeList = new();
    private readonly Microsoft.Extensions.ObjectPool.DefaultObjectPool<Value[]> _bufferObjectPool = new(new BufferPolicy(), 64);
    private readonly Value[]?[] _bufferFreeList = new Value[]?[64];
    private int _bufferCount;

    [Benchmark(Baseline = true)]
    public LuaThread Thread_New() => new(200_000, LuaEngine.CoroutineStack, LuaEngine.CoroutineFrames);

    [Benchmark]
    public LuaThread Thread_ObjectPool()
    {
        var t = _objectPool.Rent()!;
        _objectPool.Return(t);
        return t;
    }

    [Benchmark]
    public LuaThread Thread_FreeList()
    {
        var t = _freeList.Rent() ?? new LuaThread(200_000, LuaEngine.CoroutineStack, LuaEngine.CoroutineFrames);
        _freeList.Return(t);
        return t;
    }

    [Benchmark]
    public Value[] Buffer16_New() => new Value[16];

    [Benchmark]
    public Value[] Buffer16_ArrayPool()
    {
        var b = ArrayPool<Value>.Shared.Rent(16);
        ArrayPool<Value>.Shared.Return(b, clearArray: true);
        return b;
    }

    [Benchmark]
    public Value[] Buffer16_ObjectPool()
    {
        var b = _bufferObjectPool.Get();
        Array.Clear(b);
        _bufferObjectPool.Return(b);
        return b;
    }

    [Benchmark]
    public Value[] Buffer16_FreeList()
    {
        var b = _bufferCount > 0 ? _bufferFreeList[--_bufferCount]! : new Value[16];
        Array.Clear(b);
        if (_bufferCount < _bufferFreeList.Length) _bufferFreeList[_bufferCount++] = b;
        return b;
    }

    private sealed class BufferPolicy : Microsoft.Extensions.ObjectPool.PooledObjectPolicy<Value[]>
    {
        public override Value[] Create() => new Value[16];

        public override bool Return(Value[] obj) => true;
    }
}

/// <summary>Do the candidates cost anything on the benchmark corpus, which they don't target? (resumable variant)</summary>
[MemoryDiagnoser]
public class BenchCorpus
{
    private LuaEngine _engine = null!;
    private LuaFunction _bench = null!;
    private readonly Value[] _result = new Value[1];

    [Params("fib", "loops", "closures", "strings", "nbody", "spectral")]
    public string Script { get; set; } = "";

    [Params("off", "all")]
    public string Config { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine(Variant.Resumable) { Options = FrameHarness.Configs.First(c => c.Name == Config).Options };
        _engine.Run(File.ReadAllText(FrameHarness.CorpusPath("bench", Script)));
        _bench = (LuaFunction)_engine.Globals["bench"].Ref!;
    }

    [Benchmark]
    public double Run()
    {
        _engine.Call(_bench, [], _result);
        return _result[0].Number;
    }
}
