using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>What the host uses a script's table as.</summary>
[LuaContract]
public interface IBenchEnemy
{
    double Mood { get; set; }

    double Score(double hp);

    double Armor(double hp) => hp;
}

/// <summary>
/// Uses of a Lua object, whose methods are in its class's table, through a contract (D-095), and the same call with the function
/// kept, or looked up by hand where it is.
/// </summary>
[MemoryDiagnoser]
public class ContractBenchmarks
{
    private LuaEngine _engine = null!;
    private IBenchEnemy _enemy = null!;
    private LuaTable _table = null!;
    private LuaTable _class = null!;
    private LuaString _score = null!;
    private LuaValue _function;

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _engine.RegisterContract<IBenchEnemy, IBenchEnemyLua>();
        _engine.Open(LuaLibraries.Safe);
        var chunk = (LuaLoadResult.Loaded)_engine.Load(
            "local E = {} E.__index = E function E:score(hp) return hp + 1 end return setmetatable({ mood = 1 }, E), E", "=bench");
        (_table, _class) = _engine.Invoke<LuaTable, LuaTable>(chunk.Function);
        _enemy = new IBenchEnemyLua(_engine, _table);
        _score = _engine.CreateString("score");
        _function = _class[_score];
    }

    [Benchmark(Baseline = true)]
    public double InvokeKept() => _engine.Invoke<LuaTable, double, double>(_function, _table, 5);

    [Benchmark]
    public double InvokeFound() => _engine.Invoke<LuaTable, double, double>(_class[_score], _table, 5);

    [Benchmark]
    public double Method() => _enemy.Score(5);

    [Benchmark]
    public double Default() => _enemy.Armor(5);

    [Benchmark]
    public double Read() => _enemy.Mood;

    [Benchmark]
    public void Write() => _enemy.Mood = 2;
}
