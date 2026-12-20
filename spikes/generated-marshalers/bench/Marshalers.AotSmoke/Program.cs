using System.Numerics;
using Looah.Spikes.Interop;
using Looah.Spikes.Samples;

// Task 7.1: exercises every generated sample, so a NativeAOT publish proves the generated
// code is trim- and AOT-clean. The checksum must match between `dotnet run` and the native binary.

var sum = new Checksum();

// Table shapes.
var config = new PlayerConfig
{
    Name = "Ada", Level = 7, Speed = 1.5, Hardcore = true, Difficulty = Difficulty.Hard, Title = "the Brave", Score = 1200,
    Stats = new Stats { Strength = 12, Agility = 9 },
    Inventory = [new Item("sword", 1) { Weight = 3.5 }, new Item("potion", 4)],
    Tags = ["melee", "night"], Counters = new() { ["kills"] = 3 },
};
var back = RoundTrip(config);
sum.Add(back.Name).Add(back.Level).Add(back.Speed).Add(back.Title!).Add(back.Score ?? 0).Add(back.Stats.Agility)
   .Add(back.Inventory[0].Weight).Add(back.Tags[1]).Add(back.Counters["kills"]).Add((int)back.Difficulty);
sum.Add(RoundTrip(new Spawn { Kind = "orc", X = 4, Y = 2 }).X);
sum.Add(RoundTrip(new StrictOptions { Fps = 60 }).Fps);
var manifest = new ModManifest { Name = "mod", Extra = new LuaTable() };
manifest.Extra["version"] = "1.2";
sum.Add(RoundTrip(manifest).Extra!["version"].ToString());
sum.Add(RoundTrip(new RenderSettings { ShadowQuality = 3, AntiAliasing = true }).ShadowQuality);

var e = default(MarshalError);
sum.Add(Spawn.TryFromLua(new LuaTable(), out _, ref e) ? "ok" : e.ToString());

// Table views.
config.Stats = new Stats { Strength = 1, Agility = 2 };
PlayerConfig.ToLua(config).TryGetTable(out var raw);
var view = new PlayerConfigView(raw);
view.Level = 9;
var statsView = view.Stats;
statsView.Agility = 5;
sum.Add(view.Name).Add(view.Level).Add(view.Speed).Add(view.Stats.Agility);

// Precise marshalers.
var tx = RoundTrip(new Transaction
{
    Amount = 12345.6789m, Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
    At = new DateTime(2026, 12, 20, 10, 30, 0, DateTimeKind.Utc), AccountId = long.MaxValue, Sequence = 42, Quantity = 3,
    Rarity = Rarity.Epic, Position = new Vector3(1, 2.5f, -3),
});
sum.Add(tx.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)).Add(tx.Id.ToString()).Add(tx.At.Ticks)
   .Add(tx.AccountId).Add((int)tx.Rarity).Add(tx.Position.Y);

// Lua-facing objects and views.
var ada = Player.ToLua(new Player { Name = "Ada", Health = 10 });
LuaOps.NewIndex(ada, "hp", 12);
Span<LuaValue> one = [default];
LuaOps.Invoke(ada, "heal", [3.0, "potion"], one);
sum.Add(LuaOps.Index(ada, "hp").AsNumber).Add(LuaOps.ToLuaString(ada)).Add(LuaOps.Len(ada).AsNumber);
LuaOps.Invoke(ada, "greet", [Player.ToLua(new Player { Name = "Bob" })], one);
sum.Add(one[0].ToString());
LuaOps.Call(ada, ["hi"], one);
sum.Add(one[0].ToString());

var orc = MonsterView.ToLua(new Monster("orc", 20));
LuaOps.Invoke(orc, "hit", [5.0, 2.0], one);
LuaOps.Invoke(orc, "taunt", ["boo"], one);
sum.Add(one[0].ToString()).Add(LuaOps.Index(orc, "hp").AsNumber).Add(LuaOps.ToLuaString(orc));
sum.Add(LuaOps.Arith("__sub", orc, MonsterView.ToLua(new Monster("elf", 4))).AsNumber);
sum.Add(LuaOps.LessThan(MonsterView.ToLua(new Monster("elf", 4)), orc) ? 1 : 0);

// Every dispatch strategy.
foreach (var obj in new[] { Wide16Switch.ToLua(new()), Wide16Frozen.ToLua(new()), Wide16Interned.ToLua(new()) })
{
    sum.Add(LuaOps.Index(obj, string.Concat("f", "15")).AsNumber);
    LuaOps.Invoke(obj, "sum", [], one);
    sum.Add(one[0].AsNumber);
}

Console.WriteLine($"Runtime: {(System.Runtime.JitInfo.GetCompiledMethodCount() > 0 ? "JIT" : "NativeAOT")}");
Console.WriteLine($"Checksum: {sum.Value:X16}");

static T RoundTrip<T>(T value)
    where T : ILuaShape<T>
{
    var e = default(MarshalError);
    return T.TryFromLua(T.ToLua(value), out var r, ref e) ? r : throw new InvalidOperationException(e.ToString());
}

internal sealed class Checksum
{
    public ulong Value { get; private set; } = 14695981039346656037UL;

    public Checksum Add(string s)
    {
        foreach (var c in s) Mix(c);
        return this;
    }

    public Checksum Add(double d) => Mix((ulong)BitConverter.DoubleToInt64Bits(d));

    public Checksum Add(long l) => Mix((ulong)l);

    private Checksum Mix(ulong x)
    {
        Value = (Value ^ x) * 1099511628211UL;
        return this;
    }
}
