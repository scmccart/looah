using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>An object to which scripts give what the engine then counts while the host has it.</summary>
[LuaObject]
public sealed partial class BenchKeeper
{
    [LuaMember]
    public LuaTable? Table { get; set; }

    [LuaMember]
    public string Text { get; set; } = "";

    [LuaMember]
    public BenchKeeper? Friend { get; set; }

    [LuaMember]
    public void Take(LuaTable table) => _ = table;

    [LuaMember]
    public void Meet(BenchKeeper friend) => _ = friend;

    [LuaMember]
    public void Read(BenchStatsView stats) => _ = stats;

    [LuaMember]
    public double Sum(double[] numbers) => numbers.Length;
}

/// <summary>
/// A script giving values to a host object, which is what the memory limit follows (D-090). An op is one use, of 1,000 in a
/// call. <c>new table</c> is the worst case: each use brings an object not seen before.
/// </summary>
[MemoryDiagnoser]
public class HostKeptBenchmarks
{
    private const int Uses = 1000;

    private LuaEngine _engine = null!;
    private LuaFunction _function = null!;
    private LuaValue _object;

    [Params("assign table", "pass table", "new table", "pass view", "pass object", "two objects", "short text", "long text", "numbers")]
    public string Use { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        var use = Use switch
        {
            "assign table" => "h.table = t",
            "pass table" => "h:take(t)",
            "new table" => "h:take({ x = i })",
            "pass view" => "h:read(t)",
            "pass object" => "h:meet(h)",
            "two objects" => "h:meet(h) h:take(t)",
            "short text" => "h.text = 'short'",
            "long text" => "h.text = long",
            _ => "h:sum(n)",
        };
        var source = $$"""
            local t, long, n = { strength = 1 }, "{{new string('x', 1000)}}", {}
            for i = 1, 100 do n[i] = i end
            return function(h) for i = 1, {{Uses}} do {{use}} end end
            """;
        var chunk = (LuaLoadResult.Loaded)_engine.Load(source, "=bench");
        _function = _engine.Call(chunk.Function).TryGetFunction(out var f) ? f : throw new InvalidOperationException();
        _object = _engine.Binding<BenchKeeper.LuaBinding>().ToLua(new BenchKeeper());
        _engine.Call(_function, _object);
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public void Run() => _engine.Call(_function, _object);
}
