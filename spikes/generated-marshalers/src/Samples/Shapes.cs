using Looah.Spikes.Interop;

namespace Looah.Spikes.Samples;

public enum Difficulty
{
    Easy,
    Normal,
    Hard,
}

/// <summary>A class shape with every supported member kind.</summary>
[LuaTable]
public partial class PlayerConfig
{
    public string Name { get; set; } = "";

    public int Level { get; set; }

    public double Speed { get; set; }

    public bool Hardcore { get; set; }

    public Difficulty Difficulty { get; set; }

    public string? Title { get; set; }

    public int? Score { get; set; }

    public Stats Stats { get; set; }

    public List<Item> Inventory { get; set; } = [];

    public string[] Tags { get; set; } = [];

    public Dictionary<string, int> Counters { get; set; } = [];
}

/// <summary>A struct shape, nested inside <see cref="PlayerConfig"/>.</summary>
[LuaTable]
public partial struct Stats
{
    public int Strength { get; set; }

    public int Agility { get; set; }
}

/// <summary>A positional record shape with an extra init-only member.</summary>
[LuaTable]
public partial record Item(string Id, int Count)
{
    public double Weight { get; init; }
}

/// <summary><c>required</c> and <c>init</c> members: missing required keys are errors.</summary>
[LuaTable]
public partial class Spawn
{
    public required string Kind { get; init; }

    public required double X { get; init; }

    public double Y { get; init; }
}

/// <summary>Rejects keys it doesn't declare.</summary>
[LuaTable(UnknownKeys = UnknownKeys.Error)]
public partial class StrictOptions
{
    public bool Vsync { get; set; }

    public int Fps { get; set; }
}

/// <summary>Keeps keys it doesn't declare.</summary>
[LuaTable(UnknownKeys = UnknownKeys.Capture)]
public partial class ModManifest
{
    public string Name { get; set; } = "";

    [LuaExtra]
    public LuaTable? Extra { get; set; }
}

/// <summary>Naming policy plus a per-member override.</summary>
[LuaTable(Naming = LuaNaming.SnakeCase)]
public partial class RenderSettings
{
    public int ShadowQuality { get; set; }

    [LuaName("aa")]
    public bool AntiAliasing { get; set; }
}

/// <summary>A live view over a player-config table: reads and writes go straight to the table.</summary>
[LuaTableView]
public partial struct PlayerConfigView
{
    public partial string Name { get; set; }

    public partial int Level { get; set; }

    public partial double Speed { get; set; }

    public partial string? Title { get; set; }

    public partial StatsView Stats { get; }
}

[LuaTableView]
public partial struct StatsView
{
    public partial int Strength { get; set; }

    public partial int Agility { get; set; }
}
