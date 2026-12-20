using System.Numerics;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using Looah.Spikes.Interop;
using Looah.Spikes.Reflection;
using Looah.Spikes.Samples;
using Looah.Spikes.Samples.HandWritten;

BenchmarkSwitcher.FromAssembly(typeof(TableShapeBenchmarks).Assembly)
    .Run(args, DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator));

internal static class Data
{
    public static PlayerConfig Config() => new()
    {
        Name = "Ada",
        Level = 7,
        Speed = 1.5,
        Hardcore = true,
        Difficulty = Difficulty.Hard,
        Title = "the Brave",
        Score = 1200,
        Stats = new Stats { Strength = 12, Agility = 9 },
        Inventory = [new Item("sword", 1) { Weight = 3.5 }, new Item("potion", 4), new Item("map", 1)],
        Tags = ["melee", "night"],
        Counters = new() { ["kills"] = 3, ["deaths"] = 1 },
    };

    public static Transaction Transaction() => new()
    {
        Amount = 12345.6789m,
        Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
        At = new DateTime(2026, 12, 20, 10, 30, 0, DateTimeKind.Utc),
        AccountId = 1234567890123,
        Sequence = 42,
        Quantity = 3,
        Rarity = Rarity.Epic,
        Position = new Vector3(1, 2.5f, -3),
    };
}

/// <summary>Task 4.4: copying a shape to and from Lua, and live views, per implementation.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class TableShapeBenchmarks
{
    private PlayerConfig _config = null!;
    private LuaValue _table;
    private LuaTable _raw = null!;

    [GlobalSetup]
    public void Setup()
    {
        _config = Data.Config();
        _table = PlayerConfig.ToLua(_config);
        _table.TryGetTable(out _raw);
    }

    [Benchmark(Baseline = true), BenchmarkCategory("ToLua")]
    public LuaValue ToLua_Hand() => HandPlayerConfig.ToLua(_config);

    [Benchmark, BenchmarkCategory("ToLua")]
    public LuaValue ToLua_Generated() => PlayerConfig.ToLua(_config);

    [Benchmark, BenchmarkCategory("ToLua")]
    public LuaValue ToLua_Reflection() => ReflectionMarshal.ToLua(_config);

    [Benchmark, BenchmarkCategory("FromLua")]
    public PlayerConfig FromLua_Hand()
    {
        var e = default(MarshalError);
        HandPlayerConfig.TryFromLua(_table, out var r, ref e);
        return r;
    }

    [Benchmark, BenchmarkCategory("FromLua")]
    public PlayerConfig FromLua_Generated()
    {
        var e = default(MarshalError);
        PlayerConfig.TryFromLua(_table, out var r, ref e);
        return r;
    }

    [Benchmark, BenchmarkCategory("FromLua")]
    public PlayerConfig FromLua_Reflection()
    {
        var e = default(MarshalError);
        ReflectionMarshal.TryFromLua<PlayerConfig>(_table, out var r, ref e);
        return r;
    }

    // One field: copy the whole shape then read it, or read it through a view.
    [Benchmark, BenchmarkCategory("OneField")]
    public int OneField_Copy()
    {
        var e = default(MarshalError);
        PlayerConfig.TryFromLua(_table, out var r, ref e);
        return r.Level;
    }

    [Benchmark, BenchmarkCategory("OneField")]
    public int OneField_HandView() => new HandPlayerConfigView(_raw).Level;

    [Benchmark, BenchmarkCategory("OneField")]
    public int OneField_GeneratedView() => new PlayerConfigView(_raw).Level;

    [Benchmark, BenchmarkCategory("OneField")]
    public int OneField_ReflectionView() => new ReflectionTableView(_raw, typeof(PlayerConfig)).Get<int>("Level");

    // Every view field once (name, level, speed, title, stats.strength, stats.agility).
    [Benchmark, BenchmarkCategory("FullRead")]
    public double FullRead_HandView()
    {
        var v = new HandPlayerConfigView(_raw);
        var s = v.Stats;
        return v.Name.Length + v.Level + v.Speed + (v.Title?.Length ?? 0) + s.Strength + s.Agility;
    }

    [Benchmark, BenchmarkCategory("FullRead")]
    public double FullRead_GeneratedView()
    {
        var v = new PlayerConfigView(_raw);
        var s = v.Stats;
        return v.Name.Length + v.Level + v.Speed + (v.Title?.Length ?? 0) + s.Strength + s.Agility;
    }

    // The same field read 100 times: a view pays a table lookup and conversion each time.
    [Benchmark, BenchmarkCategory("Repeated")]
    public long Repeated100_GeneratedView()
    {
        var v = new PlayerConfigView(_raw);
        long sum = 0;
        for (var i = 0; i < 100; i++) sum += v.Level;
        return sum;
    }

    [Benchmark, BenchmarkCategory("Repeated")]
    public long Repeated100_CopyOnce()
    {
        var e = default(MarshalError);
        PlayerConfig.TryFromLua(_table, out var r, ref e);
        long sum = 0;
        for (var i = 0; i < 100; i++) sum += r.Level;
        return sum;
    }
}

/// <summary>Task 5.2: precise marshalers. Static abstract vs instance-interface dispatch, generated, reflection.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class MarshalerBenchmarks
{
    private Transaction _tx = null!;
    private LuaValue _table;

    [GlobalSetup]
    public void Setup()
    {
        _tx = Data.Transaction();
        _table = Transaction.ToLua(_tx);
    }

    [Benchmark(Baseline = true)]
    public LuaValue ToLua_Hand() => HandTransaction.ToLua(_tx);

    [Benchmark]
    public LuaValue ToLua_Generated() => Transaction.ToLua(_tx);

    [Benchmark]
    public LuaValue ToLua_Reflection() => ReflectionMarshal.ToLua(_tx);

    [Benchmark]
    public Transaction FromLua_Hand()
    {
        var e = default(MarshalError);
        HandTransaction.TryFromLua(_table, out var r, ref e);
        return r;
    }

    [Benchmark]
    public Transaction FromLua_Generated()
    {
        var e = default(MarshalError);
        Transaction.TryFromLua(_table, out var r, ref e);
        return r;
    }

    [Benchmark]
    public Transaction FromLua_Reflection()
    {
        var e = default(MarshalError);
        ReflectionMarshal.TryFromLua<Transaction>(_table, out var r, ref e);
        return r;
    }

    // Dispatch isolated: the same two members through static abstract calls or instance interfaces.
    [Benchmark]
    public LuaValue TwoMembers_ToLua_StaticAbstract() => HandTransactionStatic.ToLua(_tx);

    [Benchmark]
    public LuaValue TwoMembers_ToLua_Instance() => HandTransactionInstance.ToLua(_tx);

    [Benchmark]
    public Transaction TwoMembers_FromLua_StaticAbstract()
    {
        var e = default(MarshalError);
        HandTransactionStatic.TryFromLua(_table, out var r, ref e);
        return r;
    }

    [Benchmark]
    public Transaction TwoMembers_FromLua_Instance()
    {
        var e = default(MarshalError);
        HandTransactionInstance.TryFromLua(_table, out var r, ref e);
        return r;
    }
}

/// <summary>Task 6.4: Lua-facing objects through the metatable, as the VM would reach them.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class ObjectBenchmarks
{
    private LuaValue _hand, _generated, _reflection, _other;
    private LuaValue _handM, _generatedM, _reflectionM;
    private readonly LuaValue _hp = "hp";
    private readonly LuaValue _one = 1.0;

    [GlobalSetup]
    public void Setup()
    {
        _hand = HandPlayer.ToLua(new Player { Name = "Ada", Health = 10 });
        _generated = Player.ToLua(new Player { Name = "Ada", Health = 10 });
        _reflection = ReflectionObjects.ToLua(new Player { Name = "Ada", Health = 10 });
        _other = Player.ToLua(new Player { Name = "Bob", Health = 1 });
        _handM = HandMonster.ToLua(new Monster("orc", 1_000_000));
        _generatedM = MonsterView.ToLua(new Monster("orc", 1_000_000));
        _reflectionM = ReflectionObjects.ToLua(new Monster("orc", 1_000_000));
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Get")]
    public LuaValue Get_Hand() => LuaOps.Index(_hand, _hp);

    [Benchmark, BenchmarkCategory("Get")]
    public LuaValue Get_Generated() => LuaOps.Index(_generated, _hp);

    [Benchmark, BenchmarkCategory("Get")]
    public LuaValue Get_Reflection() => LuaOps.Index(_reflection, _hp);

    [Benchmark, BenchmarkCategory("Set")]
    public void Set_Hand() => LuaOps.NewIndex(_hand, _hp, _one);

    [Benchmark, BenchmarkCategory("Set")]
    public void Set_Generated() => LuaOps.NewIndex(_generated, _hp, _one);

    [Benchmark, BenchmarkCategory("Set")]
    public void Set_Reflection() => LuaOps.NewIndex(_reflection, _hp, _one);

    [Benchmark, BenchmarkCategory("Method")]
    public int Method_Hand() => Invoke(_hand, "heal", _one);

    [Benchmark, BenchmarkCategory("Method")]
    public int Method_Generated() => Invoke(_generated, "heal", _one);

    [Benchmark, BenchmarkCategory("Method")]
    public int Method_Reflection() => Invoke(_reflection, "heal", _one);

    // Same-arity overloads picked by argument type (view on a foreign type).
    [Benchmark, BenchmarkCategory("Overload")]
    public int TauntNumber_Hand() => Invoke(_handM, "taunt", _one);

    [Benchmark, BenchmarkCategory("Overload")]
    public int TauntNumber_Generated() => Invoke(_generatedM, "taunt", _one);

    [Benchmark, BenchmarkCategory("Overload")]
    public int TauntNumber_Reflection() => Invoke(_reflectionM, "taunt", _one);

    [Benchmark, BenchmarkCategory("Metamethod")]
    public LuaValue Len_Hand() => LuaOps.Len(_hand);

    [Benchmark, BenchmarkCategory("Metamethod")]
    public LuaValue Len_Generated() => LuaOps.Len(_generated);

    [Benchmark, BenchmarkCategory("Metamethod")]
    public LuaValue Len_Reflection() => LuaOps.Len(_reflection);

    [Benchmark, BenchmarkCategory("Metamethod")]
    public LuaValue Sub_Generated() => LuaOps.Arith("__sub", _generatedM, _generatedM);

    [Benchmark, BenchmarkCategory("Metamethod")]
    public LuaValue Sub_Reflection() => LuaOps.Arith("__sub", _reflectionM, _reflectionM);

    private static int Invoke(in LuaValue obj, string method, in LuaValue arg)
    {
        ReadOnlySpan<LuaValue> args = [arg];
        Span<LuaValue> results = [default];
        return LuaOps.Invoke(obj, method, args, results);
    }
}

/// <summary>Task 6.3/6.4: <c>__index</c> dispatch strategies at 4, 16 and 64 members.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class DispatchBenchmarks
{
    [Params(4, 16, 64)]
    public int Members { get; set; }

    [Params("switch", "frozen", "interned", "reflection")]
    public string Strategy { get; set; } = "";

    /// <summary>Whether the key strings are interned (literals, or a core that interns) or fresh copies.</summary>
    [Params(true, false)]
    public bool InternedKeys { get; set; }

    private LuaValue _obj;
    private LuaValue[] _keys = [];

    [GlobalSetup]
    public void Setup()
    {
        _obj = (Members, Strategy) switch
        {
            (4, "switch") => Wide4Switch.ToLua(new()),
            (4, "frozen") => Wide4Frozen.ToLua(new()),
            (4, "interned") => Wide4Interned.ToLua(new()),
            (4, _) => ReflectionObjects.ToLua(new Wide4Switch()),
            (16, "switch") => Wide16Switch.ToLua(new()),
            (16, "frozen") => Wide16Frozen.ToLua(new()),
            (16, "interned") => Wide16Interned.ToLua(new()),
            (16, _) => ReflectionObjects.ToLua(new Wide16Switch()),
            (_, "switch") => Wide64Switch.ToLua(new()),
            (_, "frozen") => Wide64Frozen.ToLua(new()),
            (_, "interned") => Wide64Interned.ToLua(new()),
            _ => ReflectionObjects.ToLua(new Wide64Switch()),
        };
        _keys = new LuaValue[Members];
        for (var i = 0; i < Members; i++)
        {
            var k = string.Concat("f", i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _keys[i] = InternedKeys ? string.Intern(k) : k;
        }
    }

    /// <summary>Reads every member once; reported per read.</summary>
    [Benchmark(OperationsPerInvoke = 64)]
    public double ReadAll()
    {
        double sum = 0;
        var keys = _keys;
        for (var rep = 0; rep < 64 / keys.Length; rep++)
            for (var i = 0; i < keys.Length; i++)
                sum += LuaOps.Index(_obj, keys[i]).AsNumber;
        return sum;
    }
}
