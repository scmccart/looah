using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using Looah.Spikes.Values;

var config = DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator);
BenchmarkSwitcher.FromAssembly(typeof(LayoutMicro<>).Assembly).Run(args, config);

/// <summary>Exploratory micro-benchmarks (ShortRun, per decision D-003).</summary>
[ShortRunJob]
[MemoryDiagnoser]
[GenericTypeArguments(typeof(ValueA))]
[GenericTypeArguments(typeof(ValueB))]
[GenericTypeArguments(typeof(ValueC))]
[GenericTypeArguments(typeof(ValueD))]
public class LayoutMicro<T>
    where T : struct, IValueOps<T>
{
    private T[] _numbers = [];
    private T[] _mixed = [];
    private T[] _copy = [];
    private T[] _dst = [];
    private double[] _src = [];
    private Dictionary<T, int> _table = [];
    private T[] _keys = [];

    [GlobalSetup]
    public void Setup()
    {
        _numbers = Ops<T>.Numbers(1024, 1);
        _mixed = Ops<T>.Mixed(4096, 2);
        _copy = Ops<T>.Mixed(1024, 3);
        _src = new double[4096];
        for (var i = 0; i < _src.Length; i++) _src[i] = i * 0.5;
        _dst = new T[4096];
        (_table, _keys) = Ops<T>.HashSetup(2048, 4);
    }

    [Benchmark]
    public double Arith() => Ops<T>.Arith(_numbers, 4);

    [Benchmark]
    public int Copy() => Ops<T>.Copy(_copy, 4);

    [Benchmark]
    public int Dispatch() => Ops<T>.Dispatch(_mixed);

    [Benchmark]
    public int Truthy() => Ops<T>.Truthy(_mixed);

    [Benchmark]
    public double StoreLoad() => Ops<T>.StoreLoad(_src, _dst);

    [Benchmark]
    public int Hashing() => Ops<T>.Hashing(_table, _keys);
}

/// <summary>The deciding benchmark: full default job (D-003).</summary>
[MemoryDiagnoser]
[GenericTypeArguments(typeof(ValueA))]
[GenericTypeArguments(typeof(ValueB))]
[GenericTypeArguments(typeof(ValueC))]
[GenericTypeArguments(typeof(ValueD))]
public class LayoutWorkload<T>
    where T : struct, IValueOps<T>
{
    [Benchmark]
    public long Synthetic() => Ops<T>.Synthetic(200_000, 42);
}

[ShortRunJob]
[MemoryDiagnoser]
[GenericTypeArguments(typeof(Latin1String))]
[GenericTypeArguments(typeof(Utf16String))]
[GenericTypeArguments(typeof(ByteString))]
[GenericTypeArguments(typeof(InternedString))]
[GenericTypeArguments(typeof(HybridString))]
public class StringMicro<TStr>
    where TStr : ILuaStringRep<TStr>
{
    private TStr[] _corpus = [];
    private TStr[] _other = [];
    private Dictionary<TStr, int> _table = [];
    private string[] _texts = [];

    [GlobalSetup]
    public void Setup()
    {
        _corpus = StringOps<TStr>.Corpus(1024);
        _other = StringOps<TStr>.Corpus(1024);
        _table = [];
        for (var i = 0; i < _corpus.Length; i += 2) _table[_corpus[i]] = i;
        _texts = ["hello", "wörld ✓", "player_name_42", "naïve café"];
    }

    [Benchmark]
    public int Concat() => StringOps<TStr>.Concat(_corpus);

    [Benchmark]
    public int Hash() => StringOps<TStr>.Hash(_corpus);

    [Benchmark]
    public int Compare() => StringOps<TStr>.Compare(_corpus, _other);

    [Benchmark]
    public int AsKey() => StringOps<TStr>.AsKey(_table, _other);

    [Benchmark]
    public int DotNetRoundTrip() => StringOps<TStr>.RoundTripDotNet(_texts);
}

/// <summary>The string share of the workload, per representation (deciding, full job).</summary>
[MemoryDiagnoser]
[GenericTypeArguments(typeof(Latin1String))]
[GenericTypeArguments(typeof(ByteString))]
[GenericTypeArguments(typeof(InternedString))]
[GenericTypeArguments(typeof(HybridString))]
public class StringWorkload<TStr>
    where TStr : ILuaStringRep<TStr>
{
    [Benchmark]
    public long Workload() => StringOps<TStr>.Workload(100_000, 9);
}
