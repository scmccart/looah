using Looah.Spikes.Interop;

namespace Looah.Spikes.Samples;

/// <summary>A type we own, exposed to Lua (design D5). Only <c>[LuaMember]</c> members are visible.</summary>
[LuaObject]
public partial class Player
{
    [LuaMember("name")]
    public string Name { get; set; } = "";

    [LuaMember("hp")]
    public double Health { get; set; }

    /// <summary>Not marked: unreachable from Lua.</summary>
    public string SecretKey { get; set; } = "hunter2";

    [LuaMember("alive")]
    public bool IsAlive => Health > 0;

    public List<string> Log { get; } = [];

    [LuaMember("heal")]
    public void Heal(double amount) => Health += amount;

    [LuaMember("heal")]
    public void Heal(double amount, string source)
    {
        Health += amount;
        Log.Add(source);
    }

    [LuaMember("greet")]
    public string Greet(Player other) => $"{Name} greets {other.Name}";

    [LuaMetamethod(LuaMetamethods.ToString)]
    public static string Describe(Player p) => $"Player({p.Name}, {p.Health})";

    [LuaMetamethod(LuaMetamethods.Eq)]
    public static bool SameName(Player a, Player b) => a.Name == b.Name;

    [LuaMetamethod(LuaMetamethods.Add)]
    public static Player Merge(Player a, Player b) => new() { Name = a.Name + "+" + b.Name, Health = a.Health + b.Health };

    [LuaMetamethod(LuaMetamethods.Len)]
    public static int NameLength(Player p) => p.Name.Length;

    [LuaMetamethod(LuaMetamethods.Call)]
    public static string Shout(Player p, string message) => $"{p.Name}: {message.ToUpperInvariant()}!";
}

/// <summary>A type we don't own (imagine it lives in a game engine assembly).</summary>
public sealed class Monster(string species, int hitPoints)
{
    public string Species { get; } = species;

    public int HitPoints { get; set; } = hitPoints;

    public string InternalState { get; set; } = "secret";

    public void TakeDamage(int amount) => HitPoints = Math.Max(0, HitPoints - amount);
}

/// <summary>How <see cref="Monster"/> looks to Lua: a view class (design D5).</summary>
[LuaView(typeof(Monster))]
public static partial class MonsterView
{
    [LuaProperty("species")]
    public static string GetSpecies(Monster self) => self.Species;

    [LuaProperty("hp")]
    public static int GetHp(Monster self) => self.HitPoints;

    [LuaProperty("hp")]
    public static void SetHp(Monster self, int value) => self.HitPoints = value;

    [LuaProperty("dead")]
    public static bool IsDead(Monster self) => self.HitPoints <= 0;

    [LuaMember("hit")]
    public static void Hit(Monster self, int damage) => self.TakeDamage(damage);

    [LuaMember("hit")]
    public static void Hit(Monster self, int damage, double multiplier) => self.TakeDamage((int)(damage * multiplier));

    /// <summary>Same arity as <c>hit(damage)</c>, told apart by the argument's type.</summary>
    [LuaMember("taunt")]
    public static string Taunt(Monster self, string word) => $"{self.Species} hears '{word}'";

    [LuaMember("taunt")]
    public static string Taunt(Monster self, double volume) => $"{self.Species} hears noise at {volume}";

    [LuaMetamethod(LuaMetamethods.ToString)]
    public static string Describe(Monster m) => $"Monster({m.Species}, {m.HitPoints})";

    [LuaMetamethod(LuaMetamethods.Eq)]
    public static bool SameSpecies(Monster a, Monster b) => a.Species == b.Species;

    [LuaMetamethod(LuaMetamethods.Lt)]
    public static bool Weaker(Monster a, Monster b) => a.HitPoints < b.HitPoints;

    [LuaMetamethod(LuaMetamethods.Sub)]
    public static int HpDifference(Monster a, Monster b) => a.HitPoints - b.HitPoints;

    [LuaMetamethod(LuaMetamethods.Len)]
    public static int Length(Monster m) => m.HitPoints;
}
