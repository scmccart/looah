using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>The host type the interop benchmarks expose.</summary>
public class BenchPlayer
{
    public double Health { get; set; } = 100;

    public string Name { get; set; } = "ann";

    public double Armor { get; set; }

    public double Speed { get; set; }

    public bool Alive => Health > 0;

    public void Heal(double amount) => Health += amount;
}

/// <summary>A hand-written binding, in the shape the generator is to emit.</summary>
public sealed class BenchPlayerBinding : LuaObjectBinding<BenchPlayer>, ILuaBinding<BenchPlayerBinding>
{
    private BenchPlayerBinding(LuaEngine engine)
        : base(engine, "Player")
    {
        DefineProperty("health", 0, canWrite: true);
        DefineProperty("name", 1, canWrite: true);
        DefineProperty("armor", 2, canWrite: true);
        DefineProperty("speed", 3, canWrite: true);
        DefineProperty("alive", 4);
        DefineMethod("heal", Heal);
    }

    public static BenchPlayerBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetProperty(BenchPlayer self, int id) => id switch
    {
        0 => LuaConvert<double>.ToLua(Engine, self.Health),
        1 => LuaConvert<string>.ToLua(Engine, self.Name),
        2 => LuaConvert<double>.ToLua(Engine, self.Armor),
        3 => LuaConvert<double>.ToLua(Engine, self.Speed),
        4 => LuaConvert<bool>.ToLua(Engine, self.Alive),
        _ => base.GetProperty(self, id),
    };

    protected override bool SetProperty(BenchPlayer self, int id, LuaValue value)
    {
        switch (id)
        {
            case 0:
                if (!TryConvert<double>(value, out var health))
                {
                    return false;
                }

                self.Health = health;
                return true;
            case 1:
                if (!TryConvert<string>(value, out var name))
                {
                    return false;
                }

                self.Name = name;
                return true;
            case 2:
                if (!TryConvert<double>(value, out var armor))
                {
                    return false;
                }

                self.Armor = armor;
                return true;
            case 3:
                if (!TryConvert<double>(value, out var speed))
                {
                    return false;
                }

                self.Speed = speed;
                return true;
            default:
                return base.SetProperty(self, id, value);
        }
    }

    private int Heal(ref LuaCallContext c)
    {
        Self(ref c).Heal(c.CheckNumber(1));
        return 0;
    }
}

/// <summary>
/// How a script's use of a host object finds its member (D-016 on byte strings, D-085). <c>Binding</c> is the product:
/// the shared index operation calls the binding, which looks the name up in a table. <c>FunctionTable</c> does the same
/// in an ordinary <c>__index</c> function; <c>FunctionSwitch</c> compares the name's bytes there. An op is 1,000 uses.
/// </summary>
[MemoryDiagnoser]
public class MemberDispatchBenchmarks
{
    private const string Source = """
        function get(o) local s = 0 for i = 1, 1000 do s = s + o.speed end return s end
        function set(o) for i = 1, 1000 do o.speed = i end return o.speed end
        function call(o) for i = 1, 1000 do o:heal(1) end return 1 end
        """;

    private LuaEngine _engine = null!;
    private LuaValue _function, _object;

    [Params("Binding", "FunctionTable", "FunctionSwitch")]
    public string Dispatch { get; set; } = "";

    [Params("get", "set", "call")]
    public string Use { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _engine.Call(((LuaLoadResult.Loaded)_engine.Load(Source, "=bench")).Function);
        _function = _engine.Globals[_engine.CreateString(Use)];
        var player = new BenchPlayer { Speed = 2 };
        _object = Dispatch switch
        {
            "Binding" => _engine.Binding<BenchPlayerBinding>().ToLua(player),
            "FunctionTable" => _engine.CreateUserdata(player, TableMetatable(_engine)),
            _ => _engine.CreateUserdata(player, SwitchMetatable(_engine)),
        };
    }

    [Benchmark]
    public double Run() => _engine.Call(_function, _object).TryGetNumber(out var n) ? n : 0;

    private static BenchPlayer Self(ref LuaCallContext c) => (BenchPlayer)((LuaUserdata)c[0].AsObject()!).Value;

    private static LuaFunction Heal(LuaEngine engine) => engine.CreateFunction("heal", static (ref c) =>
    {
        Self(ref c).Heal(c.CheckNumber(1));
        return 0;
    });

    private static LuaTable TableMetatable(LuaEngine engine)
    {
        var members = engine.CreateTable();
        var i = 0;
        foreach (var name in (string[])["health", "name", "armor", "speed", "alive"])
        {
            members[engine.CreateString(name)] = i++;
        }

        members[engine.CreateString("heal")] = Heal(engine);
        var mt = engine.CreateTable();
        mt[engine.CreateString("__index")] = engine.CreateFunction("__index", (ref c) =>
        {
            var self = Self(ref c);
            var member = members.RawGet(c[1]);
            return c.Return(member.TryGetNumber(out var id) ? Get(c.Engine, self, (int)id) : member);
        });
        mt[engine.CreateString("__newindex")] = engine.CreateFunction("__newindex", (ref c) =>
        {
            Set(ref c, Self(ref c), members.RawGet(c[1]).TryGetNumber(out var id) ? (int)id : -1);
            return 0;
        });
        return mt;
    }

    private static LuaTable SwitchMetatable(LuaEngine engine)
    {
        var heal = Heal(engine);
        var mt = engine.CreateTable();
        mt[engine.CreateString("__index")] = engine.CreateFunction("__index", (ref c) =>
        {
            var id = IdOf(c[1]);
            return c.Return(id == 5 ? heal : Get(c.Engine, Self(ref c), id));
        });
        mt[engine.CreateString("__newindex")] = engine.CreateFunction("__newindex", static (ref c) =>
        {
            Set(ref c, Self(ref c), IdOf(c[1]));
            return 0;
        });
        return mt;
    }

    private static int IdOf(LuaValue key)
    {
        if (!key.TryGetString(out var text))
        {
            return -1;
        }

        var name = text.AsSpan();
        switch (name.Length)
        {
            case 4: return name.SequenceEqual("name"u8) ? 1 : name.SequenceEqual("heal"u8) ? 5 : -1;
            case 5:
                return name[0] switch
                {
                    (byte)'s' => name.SequenceEqual("speed"u8) ? 3 : -1,
                    (byte)'a' => name.SequenceEqual("armor"u8) ? 2 : name.SequenceEqual("alive"u8) ? 4 : -1,
                    _ => -1,
                };
            case 6: return name.SequenceEqual("health"u8) ? 0 : -1;
            default: return -1;
        }
    }

    private static LuaValue Get(LuaEngine engine, BenchPlayer self, int id) => id switch
    {
        0 => self.Health,
        1 => engine.CreateString(self.Name),
        2 => self.Armor,
        3 => self.Speed,
        4 => self.Alive,
        _ => default,
    };

    private static void Set(ref LuaCallContext c, BenchPlayer self, int id)
    {
        if (!c[2].TryGetNumber(out var value))
        {
            c.TypeError(2, "number");
        }

        switch (id)
        {
            case 0: self.Health = value; break;
            case 2: self.Armor = value; break;
            case 3: self.Speed = value; break;
            default: c.Error("no such member"); break;
        }
    }
}

/// <summary>
/// What passing 1,000 objects to Lua costs with an identity map and without (D-031, D-085): the same objects each time,
/// as a game passes its entities each frame, or new ones, the map's worst case. The function called ignores them.
/// </summary>
[MemoryDiagnoser]
public class IdentityBenchmarks
{
    private const int Count = 1000;
    private readonly BenchPlayer[] _players = new BenchPlayer[Count];
    private readonly LuaValue[] _held = new LuaValue[Count];
    private LuaEngine _engine = null!;
    private BenchPlayerBinding _binding = null!;
    private WithoutIdentity _without = null!;

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _binding = _engine.Binding<BenchPlayerBinding>();
        _without = _engine.Binding<WithoutIdentity>();
        for (var i = 0; i < Count; i++)
        {
            _players[i] = new BenchPlayer();
            _held[i] = _binding.ToLua(_players[i]);
        }
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Count)]
    public int SameObjectsWithout() => Pass(_without, _players);

    [Benchmark(OperationsPerInvoke = Count)]
    public int SameObjectsWithMap() => Pass(_binding, _players);

    [Benchmark(OperationsPerInvoke = Count)]
    public int NewObjectsWithout() => PassNew(_without);

    [Benchmark(OperationsPerInvoke = Count)]
    public int NewObjectsWithMap() => PassNew(_binding);

    private static int Pass(LuaObjectBinding<BenchPlayer> binding, BenchPlayer[] players)
    {
        var n = 0;
        foreach (var player in players)
        {
            n += Use(binding.ToLua(player));
        }

        return n;
    }

    private static int PassNew(LuaObjectBinding<BenchPlayer> binding)
    {
        var n = 0;
        for (var i = 0; i < Count; i++)
        {
            n += Use(binding.ToLua(new BenchPlayer()));
        }

        return n;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Use(LuaValue value) => value.IsNil ? 0 : 1;

    private sealed class WithoutIdentity(LuaEngine engine) : LuaObjectBinding<BenchPlayer>(engine, "Player", identity: false), ILuaBinding<WithoutIdentity>
    {
        public static WithoutIdentity Create(LuaEngine engine) => new(engine);
    }
}
