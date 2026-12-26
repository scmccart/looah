using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

[LuaTable]
public readonly partial record struct BenchItem(string Name, int Count);

[LuaTable]
public partial class BenchStats
{
    public int Strength { get; set; }

    public int Agility { get; set; }
}

[LuaTable]
public partial class BenchConfig
{
    public string Name { get; set; } = "";

    public int Level { get; set; }

    public double Speed { get; set; }

    public bool Hardcore { get; set; }

    public BenchStats? Stats { get; set; }

    public List<BenchItem> Items { get; set; } = [];

    public string[] Tags { get; set; } = [];
}

/// <summary>
/// Copying to and from tables with what the generator writes, and with the code a host would write by hand (D-087): a
/// configuration with a nested object and a list of 3, and lists of 1,000 numbers and strings. The code by hand has its
/// keys ready and checks each type, but bounds nothing.
/// </summary>
[MemoryDiagnoser]
public class TableCopyBenchmarks
{
    private readonly BenchConfig _config = new()
    {
        Name = "Ada",
        Level = 7,
        Speed = 1.5,
        Hardcore = true,
        Stats = new() { Strength = 12, Agility = 9 },
        Items = [new("sword", 1), new("potion", 4), new("map", 1)],
        Tags = ["melee", "night"],
    };

    private readonly double[] _numbers = [.. Enumerable.Range(1, 1000).Select(i => i * 0.5)];
    private readonly string[] _strings = [.. Enumerable.Range(1, 1000).Select(i => "s" + (i % 50))];
    private LuaEngine _engine = null!;
    private LuaValue _configTable, _numbersTable, _stringsTable;
    private LuaString _name = null!, _level = null!, _speed = null!, _hardcore = null!, _stats = null!, _items = null!, _tags = null!, _strength = null!, _agility = null!, _count = null!;

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _name = _engine.CreateString("name");
        _level = _engine.CreateString("level");
        _speed = _engine.CreateString("speed");
        _hardcore = _engine.CreateString("hardcore");
        _stats = _engine.CreateString("stats");
        _items = _engine.CreateString("items");
        _tags = _engine.CreateString("tags");
        _strength = _engine.CreateString("strength");
        _agility = _engine.CreateString("agility");
        _count = _engine.CreateString("count");
        _configTable = ConfigToLuaGenerated();
        _numbersTable = NumbersToLuaGenerated();
        _stringsTable = LuaArrayMarshaler<string, LuaStringMarshaler>.ToLua(_engine, _strings);
        if (ConfigFromLuaByHand().Items[1] != ConfigFromLuaGenerated().Items[1] || !NumbersFromLuaByHand().SequenceEqual(NumbersFromLuaGenerated()))
        {
            throw new InvalidOperationException("The two disagree.");
        }
    }

    [Benchmark]
    public LuaValue ConfigToLuaGenerated() => BenchConfig.LuaShape.ToLua(_engine, _config);

    [Benchmark]
    public LuaValue ConfigToLuaByHand()
    {
        var stats = _engine.CreateTable(0, 2);
        stats.RawSet(_strength, _config.Stats!.Strength);
        stats.RawSet(_agility, _config.Stats.Agility);
        var items = _engine.CreateTable(_config.Items.Count);
        for (var i = 0; i < _config.Items.Count; i++)
        {
            var item = _engine.CreateTable(0, 2);
            item.RawSet(_name, _engine.CreateString(_config.Items[i].Name));
            item.RawSet(_count, _config.Items[i].Count);
            items[i + 1] = item;
        }

        var tags = _engine.CreateTable(_config.Tags.Length);
        for (var i = 0; i < _config.Tags.Length; i++)
        {
            tags[i + 1] = _engine.CreateString(_config.Tags[i]);
        }

        var table = _engine.CreateTable(0, 7);
        table.RawSet(_name, _engine.CreateString(_config.Name));
        table.RawSet(_level, _config.Level);
        table.RawSet(_speed, _config.Speed);
        table.RawSet(_hardcore, _config.Hardcore);
        table.RawSet(_stats, stats);
        table.RawSet(_items, items);
        table.RawSet(_tags, tags);
        return table;
    }

    [Benchmark]
    public BenchConfig ConfigFromLuaGenerated()
    {
        var reading = new LuaReading(_engine);
        return BenchConfig.LuaShape.TryFromLua(ref reading, _configTable, out var config) ? config : throw new InvalidOperationException();
    }

    [Benchmark]
    public BenchConfig ConfigFromLuaByHand()
    {
        var table = Table(_configTable);
        var stats = Table(table.RawGet(_stats));
        var items = Table(table.RawGet(_items));
        var tags = Table(table.RawGet(_tags));
        var config = new BenchConfig
        {
            Name = Read<string>(table.RawGet(_name)),
            Level = Read<int>(table.RawGet(_level)),
            Speed = Read<double>(table.RawGet(_speed)),
            Hardcore = Read<bool>(table.RawGet(_hardcore)),
            Stats = new() { Strength = Read<int>(stats.RawGet(_strength)), Agility = Read<int>(stats.RawGet(_agility)) },
            Items = new(items.Length),
            Tags = new string[tags.Length],
        };
        var count = items.Length;
        for (var i = 1; i <= count; i++)
        {
            var item = Table(items.RawGet(i));
            config.Items.Add(new(Read<string>(item.RawGet(_name)), Read<int>(item.RawGet(_count))));
        }

        for (var i = 0; i < config.Tags.Length; i++)
        {
            config.Tags[i] = Read<string>(tags.RawGet(i + 1));
        }

        return config;
    }

    [Benchmark]
    public LuaValue NumbersToLuaGenerated() => LuaArrayMarshaler<double, LuaValueMarshaler<double>>.ToLua(_engine, _numbers);

    [Benchmark]
    public LuaValue NumbersToLuaByHand()
    {
        var table = _engine.CreateTable(_numbers.Length);
        for (var i = 0; i < _numbers.Length; i++)
        {
            table[i + 1] = _numbers[i];
        }

        return table;
    }

    [Benchmark]
    public double[] NumbersFromLuaGenerated() => FromLua<double[], LuaArrayMarshaler<double, LuaValueMarshaler<double>>>(_numbersTable);

    [Benchmark]
    public double[] NumbersFromLuaByHand() => ArrayByHand<double>(_numbersTable);

    [Benchmark]
    public string[] StringsFromLuaGenerated() => FromLua<string[], LuaArrayMarshaler<string, LuaStringMarshaler>>(_stringsTable);

    [Benchmark]
    public string[] StringsFromLuaByHand() => ArrayByHand<string>(_stringsTable);

    private T FromLua<T, TMarshaler>(LuaValue value)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(_engine);
        return TMarshaler.TryFromLua(ref reading, value, out var result) ? result : throw new InvalidOperationException();
    }

    private T[] ArrayByHand<T>(LuaValue value)
    {
        var table = Table(value);
        var items = new T[table.Length];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = Read<T>(table.RawGet(i + 1));
        }

        return items;
    }

    private static LuaTable Table(LuaValue value) => value.TryGetTable(out var table) ? table : throw new InvalidOperationException();

    private T Read<T>(LuaValue value) => LuaConvert<T>.TryFromLua(_engine, value, out var result) ? result : throw new InvalidOperationException();
}
