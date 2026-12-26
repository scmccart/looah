using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

[LuaTableView]
public readonly partial struct BenchConfigView
{
    public partial string Name { get; set; }

    public partial int Level { get; set; }

    public partial double Speed { get; set; }

    public partial bool Hardcore { get; set; }

    public partial BenchStatsView Stats { get; }
}

[LuaTableView]
public readonly partial struct BenchStatsView
{
    public partial int Strength { get; set; }
}

/// <summary>
/// 1,000 uses of an entry of a configuration's table through a generated view, and with raw access and the checks a host
/// would write by hand, its keys ready (D-089). One copy of the same table is there to compare with a single use.
/// </summary>
[MemoryDiagnoser]
public class TableViewBenchmarks
{
    private const int Uses = 1000;

    private LuaEngine _engine = null!;
    private LuaTable _table = null!;
    private LuaString _level = null!, _speed = null!, _stats = null!, _strength = null!, _name = null!;

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _name = _engine.CreateString("name");
        _level = _engine.CreateString("level");
        _speed = _engine.CreateString("speed");
        _stats = _engine.CreateString("stats");
        _strength = _engine.CreateString("strength");
        var config = new BenchConfig { Name = "Ada", Level = 7, Speed = 1.5, Hardcore = true, Stats = new() { Strength = 12, Agility = 9 } };
        _table = BenchConfig.LuaShape.ToLua(_engine, config).TryGetTable(out var table) ? table : throw new InvalidOperationException();
        if (ReadView() != ReadByHand() || ReadNestedView() != ReadNestedByHand() || ReadStringView() != ReadStringByHand())
        {
            throw new InvalidOperationException("The two disagree.");
        }
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public double ReadView()
    {
        var view = new BenchConfigView(_engine, _table);
        var sum = 0.0;
        for (var i = 0; i < Uses / 2; i++)
        {
            sum += view.Level + view.Speed;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public double ReadByHand()
    {
        var sum = 0.0;
        for (var i = 0; i < Uses / 2; i++)
        {
            sum += Read<int>(_table, _level) + Read<double>(_table, _speed);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public void WriteView()
    {
        var view = new BenchConfigView(_engine, _table);
        for (var i = 0; i < Uses; i++)
        {
            view.Level = i;
        }
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public void WriteByHand()
    {
        for (var i = 0; i < Uses; i++)
        {
            _table.RawSet(_level, i);
        }
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public int ReadNestedView()
    {
        var view = new BenchConfigView(_engine, _table);
        var sum = 0;
        for (var i = 0; i < Uses; i++)
        {
            sum += view.Stats.Strength;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public int ReadNestedByHand()
    {
        var sum = 0;
        for (var i = 0; i < Uses; i++)
        {
            sum += Read<int>(_table.RawGet(_stats).TryGetTable(out var stats) ? stats : throw new InvalidOperationException(), _strength);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public int ReadStringView()
    {
        var view = new BenchConfigView(_engine, _table);
        var sum = 0;
        for (var i = 0; i < Uses; i++)
        {
            sum += view.Name.Length;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public int ReadStringByHand()
    {
        var sum = 0;
        for (var i = 0; i < Uses; i++)
        {
            sum += Read<string>(_table, _name).Length;
        }

        return sum;
    }

    [Benchmark]
    public BenchConfig Copy()
    {
        var reading = new LuaReading(_engine);
        return BenchConfig.LuaShape.TryFromLua(ref reading, _table, out var config) ? config : throw new InvalidOperationException();
    }

    private T Read<T>(LuaTable table, LuaString key) =>
        LuaConvert<T>.TryFromLua(_engine, table.RawGet(key), out var result) ? result : throw new InvalidOperationException();
}
