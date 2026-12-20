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

// Type coverage (spike-interop-type-coverage, task 5.2): every shape the generator now handles.
Span<LuaValue> two = [default, default];
var ov = Overloads.ToLua(new Overloads());
foreach (var arg in new LuaValue[] { 1.0, 1099511627776.0, 0.5, "x", "xy", true, LuaValue.FromTable(new LuaTable()) })
{
    LuaOps.Invoke(ov, "f", [arg], one);
    sum.Add(one[0].ToString());
}

LuaOps.Invoke(ov, "g", [1.0, 2.0, 3.0], one);
sum.Add(one[0].ToString());
var shapes = Shapes.ToLua(new Shapes());
LuaOps.Invoke(shapes, "divmod", [7.0, 2.0], two);
sum.Add(two[0].AsNumber).Add(two[1].AsNumber);
LuaOps.Invoke(shapes, "swap", ["a", "b"], two);
sum.Add(two[0].ToString() + two[1].ToString());
LuaOps.Invoke(shapes, "join", [",", "a", "b"], one);
sum.Add(one[0].ToString());
LuaOps.Invoke(shapes, "greet", ["Ada", LuaValue.Nil, 2.0], one);
sum.Add(one[0].ToString());
var spans = Spans.ToLua(new Spans());
var nums = new LuaTable();
foreach (var n in new[] { 3.0, 1.0, 2.0 }) nums.Add(n);
LuaOps.Invoke(spans, "sort", [LuaValue.FromTable(nums)], one);
LuaOps.Invoke(spans, "total", [LuaValue.FromTable(nums)], one);
sum.Add(nums[1].AsNumber).Add(one[0].AsNumber);
var gen = Generics.ToLua(new Generics());
LuaOps.Invoke(gen, "parse", ["int", "42"], one);
sum.Add(one[0].AsNumber);
LuaOps.Invoke(gen, "pair", ["int", "string", 1.0, "a"], one);
sum.Add(one[0].ToString());
LuaOps.Call(Generics.LuaClass["make"], [LuaValue.FromTable(Vec.LuaClass)], one);
sum.Add(one[0].RawRef is LuaUserData { Target: Vec } ? 1 : 0);
LuaOps.Call(Vec.LuaClass["new"], [3.0, 4.0], one);
LuaOps.Invoke(one[0], "length", [], one);
sum.Add(one[0].AsNumber).Add(ColorLua.LuaClass["Blue"].AsNumber);
var inv = new Inventory();
var items = LuaOps.Index(Inventory.ToLua(inv), "items");
LuaOps.NewIndex(items, 3, "bow");
sum.Add(LuaOps.Len(items).AsNumber).Add(inv.Items[2]);
var em = new Looah.Spikes.Samples.Emitter();
var emLua = Looah.Spikes.Samples.Emitter.ToLua(em);
var heard = 0.0;
var handler = new LuaFunction("h", (a, r) =>
{
    heard += a[1].AsNumber;
    return 0;
});
LuaOps.Invoke(emLua, "add_damaged", [LuaValue.FromFunction(handler)], one);
LuaOps.Invoke(emLua, "hit", ["orc", 3.0], one);
LuaOps.Invoke(emLua, "remove_damaged", [LuaValue.FromFunction(handler)], one);
LuaOps.Invoke(emLua, "hit", ["orc", 3.0], one);
LuaOps.Call(LuaOps.Index(emLua, "doubler"), [21.0], one);
sum.Add(heard).Add(em.HandlerCount).Add(one[0].AsNumber);
var p1 = new Player();
sum.Add(ReferenceEquals(Player.ToLua(p1).RawRef, Player.ToLua(p1).RawRef) ? 1 : 0);
DropResource();
GC.Collect();
GC.WaitForPendingFinalizers();
sum.Add(LuaFinalizers.Run() >= 0 ? 1 : 0);

Console.WriteLine($"Runtime: {(System.Runtime.JitInfo.GetCompiledMethodCount() > 0 ? "JIT" : "NativeAOT")}");
Console.WriteLine($"Checksum: {sum.Value:X16}");

[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static void DropResource() => Resource.ToLua(new Resource { Name = "file" });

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
