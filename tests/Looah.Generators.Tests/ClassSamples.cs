using System.Diagnostics.CodeAnalysis;

namespace Looah.Generators.Tests;

// Classes with static members, constructors and generic methods, which GeneratedClassTests uses from scripts.

[LuaEnum]
public enum Element : byte
{
    None,
    Fire = 3,

    [LuaMember("H2O")]
    Water,

    [Obsolete("Gone", error: true)]
    DarkMatter = 200,

    [LuaIgnore]
    Secret,
}

internal static partial class Cabinet
{
    [LuaEnum]
    private enum Flags : ulong
    {
        A = 1,
        High = 1UL << 40,
    }

    public static LuaTable Table(LuaEngine engine) => FlagsLua.CreateTable(engine);
}

[LuaObject]
public partial class Unit
{
    [LuaMember]
    public const int MaxLevel = 60;

    [LuaMember]
    private static readonly string s_motto = "onwards";

    [LuaMember]
    public Unit()
        : this("nobody")
    {
    }

    [LuaMember]
    public Unit(string name, int level = 1)
    {
        Name = name;
        Level = level;
    }

    // Overloads of 'new' too, by their name.
    [LuaMember]
    public static Unit New(Unit parent) => new(parent.Name + " II", parent.Level);

    public Unit(double unmarked) => Name = unmarked.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [LuaMember]
    public string Name { get; }

    [LuaMember]
    public int Level { get; private set; }

    // The same name as a static member's, which is another member.
    [LuaMember("count")]
    public int OwnCount => 1;

    [LuaMember]
    public static int Count => 7;

    public static int Unmarked => 1;

    [LuaMember]
    public static string Greet(string name, params string[] others) => $"hi {name} and {others.Length}";

    [LuaMember]
    public static bool TryParse(string text, out int value) => int.TryParse(text, out value);

    [LuaMember]
    public static int CountArguments(ref LuaCallContext c) => c.Return(c.ArgumentCount);

    [LuaMember]
    public static void Fail() => throw new InvalidOperationException("no luck");

    [LuaMember]
    public Element Element(Element element) => element;
}

[LuaObject("Hero")]
public partial class HeroUnit : Unit
{
    [LuaMember]
    public string Title => "hero";
}

// What each engine's test changes, as static state is shared between tests.
[LuaBinding(typeof(Settings))]
[LuaInclude("new")]
[LuaInclude(nameof(Settings.Version))]
[LuaInclude(nameof(Settings.Describe))]
[LuaInclude(nameof(Settings.Get), TypeArguments = new[] { typeof(int) })]
[LuaInclude(nameof(Settings.Get), TypeArguments = new[] { typeof(string) }, Parameters = new[] { typeof(string) })]
public partial class SettingsBinding
{
    [ThreadStatic]
    private static double s_volume;

    [ThreadStatic]
    [LuaMember]
    private static LuaTable? s_table;

    [LuaMember]
    public static double Volume
    {
        get => s_volume;
        set => s_volume = value;
    }

    [LuaMember(Static = true)]
    public static Settings Default(int size = 5) => new(size);

    [LuaMember]
    public static int Double(Settings settings) => settings.Size * 2;
}

public class SettingsBase
{
    public static string Version => "1.2";

    public virtual T? Get<T>(T? otherwise = default) => otherwise;
}

public class Settings(int size) : SettingsBase
{
    private Settings()
        : this(0)
    {
    }

    public Settings(string size)
        : this(size.Length)
    {
    }

    public int Size => size;

    // One name for a method of objects and one of the class.
    public string Describe() => "object";

    public static string Describe(int x) => "class " + x;

    public override T? Get<T>(T? otherwise = default)
        where T : default => typeof(T) == typeof(int) ? (T)(object)size : otherwise;

    public static Settings Hidden() => new();
}

public interface IPart
{
    string Label { get; }
}

[LuaObject]
public partial class Wheel : IPart
{
    [LuaMember]
    public string Label => "wheel";
}

// A class of the host's that isn't marked, but has a binding.
public class Engine2 : IPart
{
    public string Label => "engine";
}

[LuaBinding(typeof(Engine2), "Engine")]
[LuaInclude(nameof(Engine2.Label))]
public partial class Engine2Binding;

[LuaObject]
public partial class Car
{
    private readonly List<object> _parts = [new Wheel(), new Engine2(), 42, "note"];

    [LuaMember]
    [LuaGeneric(typeof(Wheel))]
    [LuaGeneric(typeof(Engine2))]
    [LuaGeneric(typeof(int))]
    [LuaGeneric(typeof(int[]))]
    public T? Get<T>() => _parts.OfType<T>().FirstOrDefault();

    // Beside a generic method, one with a parameter that takes its types' names too.
    [LuaMember]
    public string Get(string name) => "by name " + name;

    [LuaMember]
    [LuaGeneric(typeof(Wheel))]
    public string Only<T>(int times)
        where T : class, IPart, new() => string.Concat(Enumerable.Repeat(new T().Label, times));

    [LuaMember]
    [LuaGeneric(typeof(string), typeof(int))]
    [LuaGeneric(typeof(int), typeof(string))]
    public static string Pair<TKey, TValue>(TKey key, TValue value)
        where TKey : IComparable<TKey> => $"{typeof(TKey).Name} {key}, {typeof(TValue).Name} {value}";

    [LuaMember]
    [LuaGeneric(typeof(IPart))]
    public int Count<T>() => _parts.OfType<T>().Count();
}

[LuaObject]
public partial class Vault
{
    [method: SetsRequiredMembers]
    [LuaMember]
    public Vault(string content) => Content = content;

    public required string Content { get; init; }
}
