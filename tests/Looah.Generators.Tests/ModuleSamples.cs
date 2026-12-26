namespace Looah.Generators.Tests;

// Modules, which GeneratedModuleTests opens and uses from scripts.

[LuaModule("game")]
public partial class GameModule(string world)
{
    [LuaMember]
    public const int MaxPlayers = 8;

    [LuaMember]
    public static readonly string[] Modes = ["duel", "raid"];

    [LuaMember]
    public readonly string World = world;

    [LuaMember]
    public event Action<string>? Spawned;

    [LuaMember]
    public static event EventHandler? Saved;

    public List<string> Log { get; } = [];

    public int SpawnedHandlers => Spawned?.GetInvocationList().Length ?? 0;

    [LuaMember]
    public Beacon Spawn(string kind, int count = 1)
    {
        Log.Add($"{kind} {count}");
        Spawned?.Invoke(kind);
        return new Beacon { Name = kind };
    }

    [LuaMember]
    public static double Add(double a, double b) => a + b;

    [LuaMember]
    public double Scale(double x) => x * Log.Capacity;

    // Overloads, of which one needs the module.
    [LuaMember]
    public static string Say(int x) => "number " + x;

    [LuaMember]
    public string Say(string x) => World + ": " + x;

    [LuaMember]
    public static bool TryParse(string text, out int value) => int.TryParse(text, out value);

    [LuaMember, LuaGeneric(typeof(int)), LuaGeneric(typeof(string))]
    public static string Kind<T>() => typeof(T).Name;

    [LuaMember]
    public static int Sum(params ReadOnlySpan<int> all)
    {
        var sum = 0;
        foreach (var x in all)
        {
            sum += x;
        }

        return sum;
    }

    [LuaMember]
    public void Each(Action<string> action) => Log.ForEach(action);

    [LuaMember]
    public int Count(ref LuaCallContext c) => c.Return(c.ArgumentCount + Log.Count);

    [LuaMember]
    public static void Fail() => throw new InvalidOperationException("failed");

    public static string Hidden() => "";

    public static void Save(object sender) => Saved?.Invoke(sender, EventArgs.Empty);

    partial void OnInstall(LuaEngine engine, LuaTable table)
    {
        table[engine.CreateString("Beacon")] = engine.Binding<Beacon.LuaBinding>().ClassObject;
        table[engine.CreateString("installed")] = table[engine.CreateString("max_players")];
    }
}

/// <summary>The functions of a static class the host doesn't own, and one of its own.</summary>
[LuaModule(Type = typeof(MathF))]
[LuaInclude("Log")]
[LuaInclude("PI")]
[LuaInclude("Sqrt", "root")]
public partial class FloatMath
{
    [LuaMember]
    private static float Half(float x) => x / 2;
}

[LuaModule(Global = true)]
public partial class Shortcuts
{
    [LuaMember]
    public const string Version = "1.0";

    [LuaMember]
    public static string Shout(string text) => text.ToUpperInvariant();
}
