using Looah;
using Looah.Generators.Tests;

[assembly: LuaDefaultMarshaler(typeof(PointMarshaler))]

namespace Looah.Generators.Tests;

// What the build runs the generator on: classes as a host would write them. GeneratedObjectTests uses them from scripts.

public enum Mood
{
    Calm,
    Angry,
}

public readonly record struct Point(double X, double Y);

/// <summary>A point as a string, "x,y", for want of tables.</summary>
public abstract class PointMarshaler : ILuaMarshaler<Point>
{
    public static string Expected => "a point";

    public static LuaValue ToLua(LuaEngine engine, Point value) =>
        engine.CreateString(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.X},{value.Y}"));

    public static bool TryFromLua(ref LuaReading reading, LuaValue value, out Point result)
    {
        result = default;
        if (!value.TryGetString(out var text) || text.ToString().Split(',') is not [var x, var y])
        {
            return false;
        }

        result = new(double.Parse(x, System.Globalization.CultureInfo.InvariantCulture), double.Parse(y, System.Globalization.CultureInfo.InvariantCulture));
        return true;
    }
}

/// <summary>A string in brackets, to tell a member's own marshaler from the built-in conversion.</summary>
public abstract class BracketMarshaler : ILuaMarshaler<string>
{
    public static string Expected => "a string in brackets";

    public static LuaValue ToLua(LuaEngine engine, string value) => engine.CreateString($"[{value}]");

    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out string result)
    {
        result = value.TryGetString(out var text) && text.ToString() is ['[', .. var inner, ']'] ? inner : null;
        return result is not null;
    }
}

[LuaObject]
public partial class Player
{
    [LuaMember]
    private int _secretLevel = 3;

    [LuaMember]
    public readonly int Id = 7;

    [LuaMember]
    public double Health { get; set; } = 10;

    [LuaMember]
    public double MaxHealth { get; private set; } = 100;

    [LuaMember("title")]
    public string? Nickname { get; set; }

    [LuaMember]
    public string Name { get; set; } = "ann";

    [LuaMember(ReadOnly = true)]
    public int Score { get; set; } = 5;

    [LuaMember]
    public Mood Mood { get; set; }

    [LuaMember]
    public Player? Friend { get; set; }

    [LuaMember]
    public Monster? Target { get; set; }

    [LuaMember]
    public Point Position { get; set; }

    [LuaMember]
    public Point? Home { get; set; }

    [LuaMember, LuaMarshal(typeof(BracketMarshaler))]
    public string? Tag { get; set; }

    [LuaMember]
    public string Password { set => Name = value; }

    [LuaMember]
    public int? @class { get; set; }

    public string Hidden { get; set; } = "hidden";

    public int SecretLevel => _secretLevel;

    [LuaMember]
    public void Heal(double amount) => Health += amount;

    [LuaMember]
    public string Greet(Player other, string? with) => $"{Name} greets {other.Name} with {with ?? "nothing"}";

    [LuaMember]
    public Player? FindFriend() => Friend;

    [LuaMember]
    public Point Move(Point by, Point? twice) =>
        Position = new(Position.X + by.X + (twice?.X ?? 0), Position.Y + by.Y + (twice?.Y ?? 0));

    [LuaMember]
    [return: LuaMarshal(typeof(BracketMarshaler))]
    public string Quote([LuaMarshal(typeof(BracketMarshaler))] string text) => text + "!";

    [LuaMember]
    public int CountArguments(ref LuaCallContext c) => c.Return(c.ArgumentCount);

    [LuaMetamethod(LuaMetamethod.ToString)]
    public static string Describe(Player player) => $"Player({player.Name})";

    [LuaMetamethod(LuaMetamethod.Add)]
    private static double Add(Player player, double amount) => player.Health + amount;

    [LuaMetamethod(LuaMetamethod.Sub)]
    public static double operator -(Player player, double amount) => player.Health - amount;

    [LuaMetamethod(LuaMetamethod.Unm)]
    public static double operator -(Player player) => -player.Health;

    [LuaMetamethod(LuaMetamethod.Lt)]
    public static bool IsWeaker(Player a, Player b) => a.Health < b.Health;

    [LuaMetamethod(LuaMetamethod.Len)]
    public static int Length(Player player) => player.Name.Length;

    [LuaMetamethod(LuaMetamethod.Call)]
    public static string Shout(Player player, string words) => $"{player.Name}: {words}!";
}

[LuaObject]
public sealed partial class Mage : Player
{
    [LuaMember]
    public double Mana { get; set; } = 7;

    [LuaMember]
    public Player AsPlayer() => this;

    [LuaMember]
    public Mage AsMage() => this;

    // In the place of the base's.
    [LuaMetamethod(LuaMetamethod.Len)]
    public static int ManaLength(Mage mage) => (int)mage.Mana;
}

/// <summary>A class of the host's that isn't marked: to scripts it is a Player.</summary>
public sealed class Rogue : Player;

/// <summary>A class the host doesn't own.</summary>
public class Monster
{
    public string Species { get; set; } = "orc";

    public int HitPoints { get; set; } = 20;

    public string Secret { get; set; } = "secret";

    public void TakeDamage(int amount) => HitPoints -= amount;
}

public sealed class Boss : Monster
{
    public int Phase { get; set; } = 1;
}

[LuaBinding(typeof(Monster))]
[LuaInclude(nameof(Monster.Species), ReadOnly = true)]
[LuaInclude(nameof(Monster.HitPoints), "hp")]
[LuaInclude(nameof(Monster.TakeDamage))]
public sealed partial class MonsterBinding
{
    [LuaMember]
    private static string Roar(Monster monster, int times) => string.Concat(Enumerable.Repeat(monster.Species, times));

    [LuaProperty("enraged")]
    private static bool IsEnraged(Monster monster) => monster.HitPoints < 10;

    [LuaProperty("enraged")]
    private static void SetEnraged(Monster monster, bool value) => monster.HitPoints = value ? 1 : 20;

    [LuaMember]
    private static int Raw(ref LuaCallContext c) => c.Return(c.ArgumentCount);
}

[LuaBinding(typeof(Boss), "BigBoss", Extends = typeof(MonsterBinding), Identity = false)]
[LuaInclude(nameof(Boss.Phase))]
public sealed partial class BossBinding;

[LuaTable]
public partial class Stats
{
    public int Strength { get; set; } = 1;

    public double? Speed { get; set; }

    public Mood Mood { get; set; } = Mood.Angry;
}

[LuaTable(UnknownKeys = LuaUnknownKeys.Refuse)]
public readonly partial record struct Item(string Name, int Count = 1);

[LuaTable]
public partial class Hero : Stats
{
    [LuaMember("tag")]
    private string? _tag;

    public required string Name { get; init; }

    public string? Title { get; init; }

    public int Level = 5;

    public List<Item> Items { get; set; } = [new("knife")];

    public Dictionary<string, int[]>? Scores { get; set; }

    public Stats? Base { get; set; }

    public Point? Home { get; set; }

    public Player? Owner { get; set; }

    public IReadOnlyList<string?> Notes { get; set; } = [];

    [LuaMember]
    public int Power => Strength * Level;

    public int Unmarked => 1;

    [LuaIgnore]
    public object? Cache { get; set; }

    [LuaExtra]
    public LuaTable? Rest { get; set; }

    public string? Tag => _tag;
}

/// <summary>Marked for its members: it has no conversion of its own.</summary>
[LuaTable]
public abstract class Creature
{
    [LuaMember("hp")]
    public int Health { get; init; } = 3;

    [LuaMarshal(typeof(BracketMarshaler))]
    public virtual string Kind { get; set; } = "";
}

[LuaTable]
public partial class Fish : Creature
{
    public Fish(string name)
    {
        Name = name;
        Speed = 5;
    }

    public required string Name { get; set; }

    public int Speed { get; init; }

    public override string Kind { get; set; } = "cod";

    [Obsolete("Use Speed.", error: true)]
    public int Knots { get; set; }
}

[LuaTable]
public partial record struct Step(int Length)
{
    public Step()
        : this(7)
    {
    }

    public int Times { get; init; } = 2;
}

[LuaBinding(typeof(List<Fish>)), LuaInclude("Count")]
public partial class ShoalBinding;

[LuaObject]
public partial class Shop
{
    [LuaMember]
    public List<Fish> Shoal { get; } = [new("a") { Name = "a" }];

#pragma warning disable LUA009 // a copy, for the tests of one
    [LuaMember]
    public List<Item> Stock { get; set; } = [new("rope", 2)];
#pragma warning restore LUA009

    [LuaMember]
    public Item? Featured { get; set; }

    [LuaMember]
    public Hero? Owner { get; set; }

    [LuaMember]
    public int CountAll(IReadOnlyList<Item> items, Dictionary<Mood, int>? extra) => items.Sum(i => i.Count) + (extra?.Values.Sum() ?? 0);

    [LuaMember]
    public Player[] Players(Player one, Player two) => [one, two];
}

/// <summary>Live views, by type and by attribute.</summary>
[LuaObject]
public partial class Camp
{
    [LuaMember]
    public IList<string> Notes { get; set; } = new List<string> { "a", "b" };

    [LuaMember, LuaCollectionView]
    public List<Player> Guests { get; } = [];

    [LuaMember, LuaCollectionView]
    public System.Collections.ObjectModel.ObservableCollection<string?>? Log { get; set; } = ["x"];

    [LuaMember, LuaCollectionView]
    public int[] Slots { get; set; } = [1, 2, 3];

    [LuaMember, LuaCollectionView(ReadOnly = true)]
    public List<string> Rules { get; } = ["no fire"];

    [LuaMember]
    public IDictionary<string, double> Prices { get; set; } = new Dictionary<string, double> { ["rope"] = 2 };

    [LuaMember, LuaCollectionView]
    public IReadOnlyDictionary<Mood, string> Moods { get; } = new Dictionary<Mood, string> { [Mood.Angry] = "red" };

    [LuaMember]
    public IList<IList<int>> Grid { get; } = [new List<int> { 1, 2 }, new List<int> { 3 }];

    [LuaMember]
    public Stay Current { get; set; } = new();

    [LuaMember]
    public int CountCopy(List<string> notes, Dictionary<string, double>? prices) => notes.Count + (prices?.Count ?? 0);

    [LuaMember]
    public bool IsNotes(IList<string> notes) => ReferenceEquals(notes, Notes);

    [LuaMember]
    [return: LuaCollectionView]
    public string[] Split([LuaCollectionView] IReadOnlyList<string> parts) => [.. parts, "end"];
}

/// <summary>A table with a live collection in it.</summary>
[LuaTable]
public partial class Stay
{
    public IList<int> Nights { get; set; } = [];

    [LuaCollectionView]
    public List<string> Extras { get; set; } = [];
}

public static partial class Outer
{
    [LuaObject("Nested")]
    internal sealed partial record Inner([property: LuaMember] int Value);
}
