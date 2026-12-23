extern alias baseline;
extern alias finished;
extern alias keyed;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Base = baseline::Looah.Harness;
using Finished = finished::Looah.Harness;
using Keyed = keyed::Looah.Harness;

namespace HashFlooding;

/// <summary>
/// Honest string-key and number-key work in the product's table: as it is, with the prototype, and with the prototype and
/// one more multiply in the string hash. Compare within a category (fill, read, churn).
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory, BenchmarkLogicalGroupRule.ByParams)]
[CategoriesColumn]
public class TableBenchmarks
{
    private readonly (object Keys, object Table)[] _data = new (object, object)[3];

    [Params("names", "short", "long", "fractions")]
    public string Keys { get; set; } = "";

    [Params(1000, 100_000)]
    public int N { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        object[] keys;
        if (Keys == "fractions")
        {
            double[] numbers = [.. Enumerable.Range(0, N).Select(i => i + 0.25)];
            keys = [Base.MakeKeys(numbers), Keyed.MakeKeys(numbers), Finished.MakeKeys(numbers)];
        }
        else
        {
            byte[][] strings = Keys switch
            {
                "names" => [.. Enumerable.Range(0, N).Select(i => System.Text.Encoding.UTF8.GetBytes("key" + i))],
                "short" => Studies.Random(N, 8),
                _ => Studies.Random(N, 200),
            };
            keys = [Base.MakeKeys(strings), Keyed.MakeKeys(strings), Finished.MakeKeys(strings)];
        }

        _data[0] = (keys[0], Base.MakeTable(keys[0]));
        _data[1] = (keys[1], Keyed.MakeTable(keys[1]));
        _data[2] = (keys[2], Finished.MakeTable(keys[2]));
    }

    [Benchmark(Baseline = true), BenchmarkCategory("fill")]
    public double FillNow() => Base.FillAndRead(_data[0].Keys);

    [Benchmark, BenchmarkCategory("fill")]
    public double FillKeyed() => Keyed.FillAndRead(_data[1].Keys);

    [Benchmark, BenchmarkCategory("fill")]
    public double FillFinished() => Finished.FillAndRead(_data[2].Keys);

    [Benchmark(Baseline = true), BenchmarkCategory("read")]
    public double ReadNow() => Base.Read(_data[0].Table, _data[0].Keys);

    [Benchmark, BenchmarkCategory("read")]
    public double ReadKeyed() => Keyed.Read(_data[1].Table, _data[1].Keys);

    [Benchmark, BenchmarkCategory("read")]
    public double ReadFinished() => Finished.Read(_data[2].Table, _data[2].Keys);

    [Benchmark(Baseline = true), BenchmarkCategory("churn")]
    public double ChurnNow() => Base.Churn(_data[0].Keys);

    [Benchmark, BenchmarkCategory("churn")]
    public double ChurnKeyed() => Keyed.Churn(_data[1].Keys);

    [Benchmark, BenchmarkCategory("churn")]
    public double ChurnFinished() => Finished.Churn(_data[2].Keys);
}

/// <summary>The spec's scenario on the prototype: 10^5 crafted keys inserted and looked up, against random keys.</summary>
[MemoryDiagnoser]
public class AttackBenchmarks
{
    private object _keys = null!;

    [Params("random16", "knownSeed", "random272", "anySeed", "randomNumbers", "numbers")]
    public string Keys { get; set; } = "";

    [GlobalSetup]
    public void Setup() => _keys = Keys switch
    {
        "random16" => Keyed.MakeKeys(Studies.Random(100_000, 8)),
        "knownSeed" => Keyed.MakeKeys(CollidingKeys.KnownSeed(100_000, 1)),
        "random272" => Keyed.MakeKeys(Studies.Random(100_000, 272)),
        "anySeed" => Keyed.MakeKeys(CollidingKeys.AnySeed(17)[..100_000]),
        "randomNumbers" => Keyed.MakeKeys([.. Enumerable.Range(0, 100_000).Select(i => i / 7.0)]),
        _ => Keyed.MakeKeys(CollidingKeys.Doubles(100_000)),
    };

    [Benchmark]
    public double FillAndRead() => Keyed.FillAndRead(_keys);
}

/// <summary>The candidates' fallbacks under the same attack, in one table class.</summary>
[MemoryDiagnoser]
public class CandidateBenchmarks
{
    private Key[] _keys = null!;

    [Params("random", "knownSeed", "anySeed")]
    public string Keys { get; set; } = "";

    [Params(Fallback.ReseedSip, Fallback.Tree, Fallback.InsertionOrder)]
    public Fallback Fallback { get; set; }

    [GlobalSetup]
    public void Setup() => _keys = Studies.Keys(
        Keys switch
        {
            "random" => Studies.Random(100_000, 8),
            "knownSeed" => CollidingKeys.KnownSeed(100_000, 1),
            _ => CollidingKeys.AnySeed(17)[..100_000],
        },
        b => CollidingKeys.Hash(b));

    [Benchmark]
    public double FillAndRead()
    {
        var t = new CandidateTable(Fallback);
        foreach (var key in _keys)
        {
            t.Set(key, 1);
        }

        double sum = 0;
        foreach (var key in _keys)
        {
            sum += t.Get(key);
        }

        return sum;
    }
}

/// <summary>What (c), or any keyed hash for every string, would cost each string made.</summary>
public class HashBenchmarks
{
    private readonly SipHash _sip = new(1, 2);
    private byte[] _bytes = null!;

    [Params(4, 8, 13, 24, 40, 1024)]
    public int Length { get; set; }

    [GlobalSetup]
    public void Setup() => _bytes = Studies.Random(1, Length)[0];

    [Benchmark(Baseline = true)]
    public int Now() => CollidingKeys.Hash(_bytes);

    [Benchmark]
    public int Finished() => CollidingKeys.Finish(CollidingKeys.Hash(_bytes));

    [Benchmark]
    public int Sip13() => _sip.Hash32(_bytes);

    [Benchmark]
    public int Marvin() => CandidateTable.Keyed(_bytes);
}

/// <summary>Whole scripts: bench/Looah.Benchmarks' own, and three for what the prototype changes outside ordinary tables.</summary>
[MemoryDiagnoser]
public class ScriptBenchmarks
{
    private static readonly Dictionary<string, string> Own = new()
    {
        // A cache with weak values under string keys, and object data under weak keys.
        ["weak_values"] = """
            local cache, held = setmetatable({}, {__mode = "v"}), {}
            local names = {} for i = 1, 2000 do names[i] = "asset_" .. i end
            function bench()
              local n = 0
              for r = 1, 20 do for i = 1, #names do
                local v = cache[names[i]]
                if not v then v = {i}; cache[names[i]] = v; held[i] = v end
                n = n + v[1]
              end end
              return n
            end
            """,
        ["weak_keys"] = """
            local objects = {} for i = 1, 2000 do objects[i] = {} end
            function bench()
              local data, n = setmetatable({}, {__mode = "k"}), 0
              for i = 1, #objects do data[objects[i]] = i end
              for r = 1, 10 do for i = 1, #objects do n = n + data[objects[i]] end end
              return n
            end
            """,

        // Records of two types in turn, so that the root's last transition is never the one needed.
        ["two_records"] = """
            function bench()
              local n = 0
              for i = 1, 20000 do
                local a, b = {x = i, y = i}, {name = i, id = i}
                n = n + a.x + b.id
              end
              return n
            end
            """,
    };

    private Base _base = null!;
    private Keyed _keyed = null!;
    private Finished _finished = null!;

    public static string[] Names { get; } =
    [
        "fib", "loops", "closures", "strings", "nbody", "spectral", "pcall_ok", "coroutines", "frame_particles", "frame_ui",
        "frame_ai", "frame_events", "str_format", "str_gmatch", "str_gsub", "str_method", "tbl_build", "tbl_sort", .. Own.Keys,
    ];

    [ParamsSource(nameof(Names))]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        var source = Own.TryGetValue(Script, out var own) ? own : File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scripts", Script + ".lua"));
        _base = Base.Script(source);
        _keyed = Keyed.Script(source);
        _finished = Finished.Script(source);
        if (_base.Bench() is var expected && (_keyed.Bench() != expected || _finished.Bench() != expected))
        {
            throw new InvalidOperationException(Script + ": the variants disagree");
        }
    }

    [Benchmark(Baseline = true)]
    public double Now() => _base.Bench();

    [Benchmark]
    public double Prototype() => _keyed.Bench();

    [Benchmark]
    public double PrototypeFinished() => _finished.Bench();
}

/// <summary>The front end's hash, FNV-1a against Marvin, over a chunk with many names and constants.</summary>
[MemoryDiagnoser]
public class CompileBenchmarks
{
    private readonly string _source = string.Join('\n', Enumerable.Range(0, 2000).Select(i =>
        $"do local function update_{i}(self, dt) self.position_{i % 50} = self.position_{i % 50} + dt * {i / 8.0} return self.name_{i % 300} .. 'text {i}' end end"));

    [Benchmark(Baseline = true)]
    public double Now() => Base.Compile(_source);

    [Benchmark]
    public double Prototype() => Keyed.Compile(_source);
}
