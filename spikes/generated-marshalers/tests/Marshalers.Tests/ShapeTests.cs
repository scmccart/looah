using Looah.Spikes.Interop;
using Looah.Spikes.Reflection;
using Looah.Spikes.Samples;
using Looah.Spikes.Samples.HandWritten;

namespace Looah.Spikes.Tests;

/// <summary>Table-shape cases (task 3.1), run against every implementation.</summary>
public abstract class ShapeTests
{
    protected abstract Codec<PlayerConfig> Config { get; }

    protected abstract Codec<Stats> StatsCodec { get; }

    protected abstract Codec<Item> ItemCodec { get; }

    protected abstract Codec<Spawn> SpawnCodec { get; }

    protected abstract Codec<StrictOptions> Strict { get; }

    protected abstract Codec<ModManifest> Manifest { get; }

    protected abstract Codec<RenderSettings> Render { get; }

    public static PlayerConfig SampleConfig() => new()
    {
        Name = "Ada",
        Level = 7,
        Speed = 1.5,
        Hardcore = true,
        Difficulty = Difficulty.Hard,
        Title = "the Brave",
        Score = 1200,
        Stats = new Stats { Strength = 12, Agility = 9 },
        Inventory = [new Item("sword", 1) { Weight = 3.5 }, new Item("potion", 4)],
        Tags = ["melee", "night"],
        Counters = new() { ["kills"] = 3, ["deaths"] = 1 },
    };

    [Fact]
    public void Config_round_trips()
    {
        var back = Config.RoundTrip(SampleConfig());
        var expected = SampleConfig();
        Assert.Equal(expected.Name, back.Name);
        Assert.Equal(expected.Level, back.Level);
        Assert.Equal(expected.Speed, back.Speed);
        Assert.Equal(expected.Hardcore, back.Hardcore);
        Assert.Equal(expected.Difficulty, back.Difficulty);
        Assert.Equal(expected.Title, back.Title);
        Assert.Equal(expected.Score, back.Score);
        Assert.Equal(expected.Stats, back.Stats);
        Assert.Equal(expected.Inventory, back.Inventory);
        Assert.Equal(expected.Tags, back.Tags);
        Assert.Equal(expected.Counters, back.Counters);
    }

    [Fact]
    public void Config_writes_the_expected_table()
    {
        Assert.True(Config.To(SampleConfig()).TryGetTable(out var t));
        Assert.Equal("Ada", t["Name"].ToString());
        Assert.Equal(7, t["Level"].AsNumber);
        Assert.Equal((double)Difficulty.Hard, t["Difficulty"].AsNumber);
        Assert.True(t["Stats"].TryGetTable(out var stats));
        Assert.Equal(12, stats["Strength"].AsNumber);
        Assert.True(t["Inventory"].TryGetTable(out var inv));
        Assert.Equal(2, inv.Length);
        Assert.True(inv[1].TryGetTable(out var sword));
        Assert.Equal("sword", sword["Id"].ToString());
        Assert.True(t["Tags"].TryGetTable(out var tags));
        Assert.Equal("night", tags[2].ToString());
        Assert.True(t["Counters"].TryGetTable(out var counters));
        Assert.Equal(3, counters["kills"].AsNumber);
    }

    [Fact]
    public void Null_and_missing_optionals_are_nil_and_defaults()
    {
        var c = SampleConfig();
        c.Title = null;
        c.Score = null;
        Assert.True(Config.To(c).TryGetTable(out var t));
        Assert.True(t["Title"].IsNil);
        Assert.True(t["Score"].IsNil);

        var read = Config.Read(Lua.Table(("Level", 3)));
        Assert.Equal(3, read.Level);
        Assert.Equal("", read.Name); // initializer kept
        Assert.Empty(read.Inventory);
        Assert.Null(read.Title);
        Assert.Null(read.Score);
    }

    [Fact]
    public void Type_errors_report_the_key_path()
    {
        Assert.Equal("Level", Config.Fail(Lua.Table(("Level", 1.5))).Path);
        Assert.Equal("Name", Config.Fail(Lua.Table(("Name", 5))).Path);
        Assert.Equal("Difficulty", Config.Fail(Lua.Table(("Difficulty", 9))).Path);
        Assert.Equal("Stats.Agility", Config.Fail(Lua.Table(("Stats", Lua.Table(("Agility", "fast"))))).Path);
        var inv = Lua.Array(Lua.Table(("Id", "a"), ("Count", 1)), Lua.Table(("Id", "b"), ("Count", "x")));
        Assert.Equal("Inventory[2].Count", Config.Fail(Lua.Table(("Inventory", inv))).Path);
        Assert.Equal("Tags[1]", Config.Fail(Lua.Table(("Tags", Lua.Array(true)))).Path);
        Assert.Equal("Counters.kills", Config.Fail(Lua.Table(("Counters", Lua.Table(("kills", "many"))))).Path);
        Assert.Contains("expected table", Config.Fail(5).ToString());
    }

    [Fact]
    public void Struct_shape_round_trips()
    {
        var s = new Stats { Strength = 1, Agility = 2 };
        Assert.Equal(s, StatsCodec.RoundTrip(s));
    }

    [Fact]
    public void Positional_record_uses_its_constructor()
    {
        var item = new Item("gem", 2) { Weight = 0.25 };
        Assert.Equal(item, ItemCodec.RoundTrip(item));
        Assert.Equal(new Item("gem", 2), ItemCodec.Read(Lua.Table(("Id", "gem"), ("Count", 2))));
        Assert.Equal("Count", ItemCodec.Fail(Lua.Table(("Id", "gem"))).Path);
    }

    [Fact]
    public void Required_members_must_be_present()
    {
        var spawn = SpawnCodec.Read(Lua.Table(("Kind", "orc"), ("X", 4)));
        Assert.Equal(("orc", 4.0, 0.0), (spawn.Kind, spawn.X, spawn.Y));
        var e = SpawnCodec.Fail(Lua.Table(("Kind", "orc")));
        Assert.Equal("X", e.Path);
        Assert.Contains("missing", e.Message);
    }

    [Fact]
    public void Unknown_keys_error_when_strict()
    {
        Assert.Equal(60, Strict.Read(Lua.Table(("Fps", 60))).Fps);
        Assert.Contains("unknown key 'Vsnyc'", Strict.Fail(Lua.Table(("Vsnyc", true))).ToString());
    }

    [Fact]
    public void Unknown_keys_are_captured_and_written_back()
    {
        var m = Manifest.Read(Lua.Table(("Name", "mod"), ("version", "1.2"), ("author", "me")));
        Assert.Equal("mod", m.Name);
        Assert.NotNull(m.Extra);
        Assert.Equal("1.2", m.Extra["version"].ToString());
        Assert.True(m.Extra["Name"].IsNil);
        Assert.True(Manifest.To(m).TryGetTable(out var t));
        Assert.Equal("me", t["author"].ToString());
        Assert.Equal("mod", t["Name"].ToString());
    }

    [Fact]
    public void Naming_policy_and_overrides_apply()
    {
        Assert.True(Render.To(new RenderSettings { ShadowQuality = 2, AntiAliasing = true }).TryGetTable(out var t));
        Assert.Equal(2, t["shadow_quality"].AsNumber);
        Assert.True(t["aa"].IsTruthy);
        Assert.True(t["ShadowQuality"].IsNil);
        Assert.Equal(3, Render.Read(Lua.Table(("shadow_quality", 3))).ShadowQuality);
    }
}

public sealed class HandWrittenShapeTests : ShapeTests
{
    protected override Codec<PlayerConfig> Config => new(HandPlayerConfig.ToLua, HandPlayerConfig.TryFromLua);

    protected override Codec<Stats> StatsCodec => new(HandStats.ToLua, HandStats.TryFromLua);

    protected override Codec<Item> ItemCodec => new(HandItem.ToLua, HandItem.TryFromLua);

    protected override Codec<Spawn> SpawnCodec => new(HandSpawn.ToLua, HandSpawn.TryFromLua);

    protected override Codec<StrictOptions> Strict => new(HandStrictOptions.ToLua, HandStrictOptions.TryFromLua);

    protected override Codec<ModManifest> Manifest => new(HandModManifest.ToLua, HandModManifest.TryFromLua);

    protected override Codec<RenderSettings> Render => new(HandRenderSettings.ToLua, HandRenderSettings.TryFromLua);
}

public sealed class GeneratedShapeTests : ShapeTests
{
    protected override Codec<PlayerConfig> Config => Codecs.Generated<PlayerConfig>();

    protected override Codec<Stats> StatsCodec => Codecs.Generated<Stats>();

    protected override Codec<Item> ItemCodec => Codecs.Generated<Item>();

    protected override Codec<Spawn> SpawnCodec => Codecs.Generated<Spawn>();

    protected override Codec<StrictOptions> Strict => Codecs.Generated<StrictOptions>();

    protected override Codec<ModManifest> Manifest => Codecs.Generated<ModManifest>();

    protected override Codec<RenderSettings> Render => Codecs.Generated<RenderSettings>();
}

public sealed class ReflectionShapeTests : ShapeTests
{
    protected override Codec<PlayerConfig> Config => Codecs.Reflection<PlayerConfig>();

    protected override Codec<Stats> StatsCodec => Codecs.Reflection<Stats>();

    protected override Codec<Item> ItemCodec => Codecs.Reflection<Item>();

    protected override Codec<Spawn> SpawnCodec => Codecs.Reflection<Spawn>();

    protected override Codec<StrictOptions> Strict => Codecs.Reflection<StrictOptions>();

    protected override Codec<ModManifest> Manifest => Codecs.Reflection<ModManifest>();

    protected override Codec<RenderSettings> Render => Codecs.Reflection<RenderSettings>();
}

/// <summary>Table views (task 3.1/4.2): reads and writes go straight to the table.</summary>
public class TableViewTests
{
    private static LuaTable Table() => Lua.Table(("Name", "Ada"), ("Level", 7), ("Speed", 1.5), ("Stats", Lua.Table(("Strength", 12), ("Agility", 9))));

    [Fact]
    public void Generated_view_reads_and_writes_through()
    {
        var t = Table();
        var v = new PlayerConfigView(t);
        Assert.Equal(("Ada", 7, 1.5, (string?)null), (v.Name, v.Level, v.Speed, v.Title));
        Assert.Equal(12, v.Stats.Strength);
        v.Level = 8;
        v.Title = "Sir";
        var sv = v.Stats;
        sv.Agility = 10;
        Assert.Equal(8, t["Level"].AsNumber);
        Assert.Equal("Sir", t["Title"].ToString());
        Assert.True(t["Stats"].TryGetTable(out var stats));
        Assert.Equal(10, stats["Agility"].AsNumber);
        v.Title = null;
        Assert.True(t["Title"].IsNil);
    }

    [Fact]
    public void Generated_view_throws_on_a_bad_field()
    {
        var t = Table();
        t["Level"] = "high";
        var ex = Assert.Throws<LuaMarshalException>(() => new PlayerConfigView(t).Level);
        Assert.Contains("Level", ex.Message);
    }

    [Fact]
    public void Hand_written_view_matches()
    {
        var t = Table();
        var v = new HandPlayerConfigView(t);
        Assert.Equal(("Ada", 7, 1.5, (string?)null), (v.Name, v.Level, v.Speed, v.Title));
        Assert.Equal(12, v.Stats.Strength);
        v.Level = 8;
        Assert.Equal(8, t["Level"].AsNumber);
    }

    [Fact]
    public void Reflection_view_matches()
    {
        var t = Table();
        var v = new ReflectionTableView(t, typeof(PlayerConfig));
        Assert.Equal("Ada", v.Get<string>("Name"));
        Assert.Equal(7, v.Get<int>("Level"));
        v.Set("Level", 8);
        Assert.Equal(8, t["Level"].AsNumber);
    }
}
