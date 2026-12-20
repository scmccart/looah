using Looah.Spikes.Interop;

namespace Looah.Spikes.Samples.HandWritten;

// Hand-written baselines (task 3.1): what an expert would write against the stand-in
// API, with no generator. Same types, same rules (LuaConvert) as the generated code.

public static class HandStats
{
    private static readonly LuaValue KStrength = "Strength";
    private static readonly LuaValue KAgility = "Agility";

    public static LuaValue ToLua(Stats v)
    {
        var t = new LuaTable(0, 2);
        t.Set(KStrength, v.Strength);
        t.Set(KAgility, v.Agility);
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out Stats result, ref MarshalError e)
    {
        result = default;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        int strength = 0, agility = 0;
        var v = t.Get(KStrength);
        if (!v.IsNil && !LuaConvert.TryToInt32(v, out strength, ref e)) return e.AtKey("Strength");
        v = t.Get(KAgility);
        if (!v.IsNil && !LuaConvert.TryToInt32(v, out agility, ref e)) return e.AtKey("Agility");
        result = new Stats { Strength = strength, Agility = agility };
        return true;
    }
}

public static class HandItem
{
    private static readonly LuaValue KId = "Id";
    private static readonly LuaValue KCount = "Count";
    private static readonly LuaValue KWeight = "Weight";

    public static LuaValue ToLua(Item v)
    {
        if (v is null) return default;
        var t = new LuaTable(0, 3);
        t.Set(KId, v.Id);
        t.Set(KCount, v.Count);
        t.Set(KWeight, v.Weight);
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out Item result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var v = t.Get(KId);
        if (v.IsNil) return e.Fail("missing required key") || e.AtKey("Id");
        if (!LuaConvert.TryToString(v, out var id, ref e)) return e.AtKey("Id");
        v = t.Get(KCount);
        if (v.IsNil) return e.Fail("missing required key") || e.AtKey("Count");
        if (!LuaConvert.TryToInt32(v, out var count, ref e)) return e.AtKey("Count");
        double weight = 0;
        v = t.Get(KWeight);
        if (!v.IsNil && !LuaConvert.TryToDouble(v, out weight, ref e)) return e.AtKey("Weight");
        result = new Item(id, count) { Weight = weight };
        return true;
    }
}

public static class HandPlayerConfig
{
    private static readonly LuaValue KName = "Name";
    private static readonly LuaValue KLevel = "Level";
    private static readonly LuaValue KSpeed = "Speed";
    private static readonly LuaValue KHardcore = "Hardcore";
    private static readonly LuaValue KDifficulty = "Difficulty";
    private static readonly LuaValue KTitle = "Title";
    private static readonly LuaValue KScore = "Score";
    private static readonly LuaValue KStats = "Stats";
    private static readonly LuaValue KInventory = "Inventory";
    private static readonly LuaValue KTags = "Tags";
    private static readonly LuaValue KCounters = "Counters";

    public static LuaValue ToLua(PlayerConfig v)
    {
        if (v is null) return default;
        var t = new LuaTable(0, 11);
        t.Set(KName, v.Name);
        t.Set(KLevel, v.Level);
        t.Set(KSpeed, v.Speed);
        t.Set(KHardcore, v.Hardcore);
        t.Set(KDifficulty, (double)(int)v.Difficulty);
        if (v.Title is not null) t.Set(KTitle, v.Title);
        if (v.Score is { } score) t.Set(KScore, score);
        t.Set(KStats, HandStats.ToLua(v.Stats));
        if (v.Inventory is not null)
        {
            var inv = new LuaTable(v.Inventory.Count);
            foreach (var item in v.Inventory) inv.Add(HandItem.ToLua(item));
            t.Set(KInventory, inv);
        }

        if (v.Tags is not null)
        {
            var tags = new LuaTable(v.Tags.Length);
            foreach (var tag in v.Tags) tags.Add(tag);
            t.Set(KTags, tags);
        }

        if (v.Counters is not null)
        {
            var counters = new LuaTable(0, v.Counters.Count);
            foreach (var kv in v.Counters) counters[kv.Key] = kv.Value;
            t.Set(KCounters, counters);
        }

        return t;
    }

    public static bool TryFromLua(in LuaValue value, out PlayerConfig result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var r = new PlayerConfig();
        var v = t.Get(KName);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToString(v, out var name, ref e)) return e.AtKey("Name");
            r.Name = name;
        }

        v = t.Get(KLevel);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToInt32(v, out var level, ref e)) return e.AtKey("Level");
            r.Level = level;
        }

        v = t.Get(KSpeed);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToDouble(v, out var speed, ref e)) return e.AtKey("Speed");
            r.Speed = speed;
        }

        v = t.Get(KHardcore);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToBoolean(v, out var hc, ref e)) return e.AtKey("Hardcore");
            r.Hardcore = hc;
        }

        v = t.Get(KDifficulty);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToInt32(v, out var d, ref e)) return e.AtKey("Difficulty");
            if (d is < 0 or > 2) return e.Fail($"{d} is not a Difficulty") || e.AtKey("Difficulty");
            r.Difficulty = (Difficulty)d;
        }

        v = t.Get(KTitle);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToString(v, out var title, ref e)) return e.AtKey("Title");
            r.Title = title;
        }

        v = t.Get(KScore);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToInt32(v, out var score, ref e)) return e.AtKey("Score");
            r.Score = score;
        }

        v = t.Get(KStats);
        if (!v.IsNil)
        {
            if (!HandStats.TryFromLua(v, out var stats, ref e)) return e.AtKey("Stats");
            r.Stats = stats;
        }

        v = t.Get(KInventory);
        if (!v.IsNil)
        {
            if (!v.TryGetTable(out var inv)) return e.Mismatch("table", v) || e.AtKey("Inventory");
            var arr = inv.ArrayPart;
            var list = new List<Item>(arr.Length);
            for (var i = 0; i < arr.Length; i++)
            {
                if (!HandItem.TryFromLua(arr[i], out var item, ref e)) return e.AtIndex(i + 1) || e.AtKey("Inventory");
                list.Add(item);
            }

            r.Inventory = list;
        }

        v = t.Get(KTags);
        if (!v.IsNil)
        {
            if (!v.TryGetTable(out var tags)) return e.Mismatch("table", v) || e.AtKey("Tags");
            var arr = tags.ArrayPart;
            var result2 = new string[arr.Length];
            for (var i = 0; i < arr.Length; i++)
                if (!LuaConvert.TryToString(arr[i], out result2[i], ref e)) return e.AtIndex(i + 1) || e.AtKey("Tags");
            r.Tags = result2;
        }

        v = t.Get(KCounters);
        if (!v.IsNil)
        {
            if (!v.TryGetTable(out var counters)) return e.Mismatch("table", v) || e.AtKey("Counters");
            var dict = new Dictionary<string, int>(counters.HashCount);
            var en = counters.HashEntries();
            while (en.MoveNext())
            {
                var (k, val) = en.Current;
                if (!k.TryGetString(out var key)) return e.Mismatch("string key", k) || e.AtKey("Counters");
                if (!LuaConvert.TryToInt32(val, out var n, ref e)) return e.AtKey(key) || e.AtKey("Counters");
                dict[key] = n;
            }

            r.Counters = dict;
        }

        result = r;
        return true;
    }
}

public static class HandSpawn
{
    private static readonly LuaValue KKind = "Kind";
    private static readonly LuaValue KX = "X";
    private static readonly LuaValue KY = "Y";

    public static LuaValue ToLua(Spawn v)
    {
        if (v is null) return default;
        var t = new LuaTable(0, 3);
        t.Set(KKind, v.Kind);
        t.Set(KX, v.X);
        t.Set(KY, v.Y);
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out Spawn result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var v = t.Get(KKind);
        if (v.IsNil) return e.Fail("missing required key") || e.AtKey("Kind");
        if (!LuaConvert.TryToString(v, out var kind, ref e)) return e.AtKey("Kind");
        v = t.Get(KX);
        if (v.IsNil) return e.Fail("missing required key") || e.AtKey("X");
        if (!LuaConvert.TryToDouble(v, out var x, ref e)) return e.AtKey("X");
        double y = 0;
        v = t.Get(KY);
        if (!v.IsNil && !LuaConvert.TryToDouble(v, out y, ref e)) return e.AtKey("Y");
        result = new Spawn { Kind = kind, X = x, Y = y };
        return true;
    }
}

public static class HandStrictOptions
{
    private static readonly LuaValue KVsync = "Vsync";
    private static readonly LuaValue KFps = "Fps";

    public static LuaValue ToLua(StrictOptions v)
    {
        if (v is null) return default;
        var t = new LuaTable(0, 2);
        t.Set(KVsync, v.Vsync);
        t.Set(KFps, v.Fps);
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out StrictOptions result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        if (t.Length > 0) return e.Fail("unknown key '1'");
        var en = t.HashEntries();
        while (en.MoveNext())
        {
            var k = en.Current.Key;
            if (!k.TryGetString(out var s) || (s != "Vsync" && s != "Fps")) return e.Fail($"unknown key '{k}'");
        }

        var r = new StrictOptions();
        var v = t.Get(KVsync);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToBoolean(v, out var vs, ref e)) return e.AtKey("Vsync");
            r.Vsync = vs;
        }

        v = t.Get(KFps);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToInt32(v, out var fps, ref e)) return e.AtKey("Fps");
            r.Fps = fps;
        }

        result = r;
        return true;
    }
}

public static class HandModManifest
{
    private static readonly LuaValue KName = "Name";

    public static LuaValue ToLua(ModManifest v)
    {
        if (v is null) return default;
        var t = new LuaTable(0, 1 + (v.Extra?.HashCount ?? 0));
        if (v.Extra is not null)
            foreach (var kv in v.Extra.Pairs())
                t.Set(kv.Key, kv.Value);
        t.Set(KName, v.Name);
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out ModManifest result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var r = new ModManifest();
        LuaTable? extra = null;
        foreach (var kv in t.Pairs())
        {
            if (kv.Key.TryGetString(out var s) && s == "Name") continue;
            (extra ??= new LuaTable()).Set(kv.Key, kv.Value);
        }

        var v = t.Get(KName);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToString(v, out var name, ref e)) return e.AtKey("Name");
            r.Name = name;
        }

        r.Extra = extra;
        result = r;
        return true;
    }
}

public static class HandRenderSettings
{
    private static readonly LuaValue KShadow = "shadow_quality";
    private static readonly LuaValue KAa = "aa";

    public static LuaValue ToLua(RenderSettings v)
    {
        if (v is null) return default;
        var t = new LuaTable(0, 2);
        t.Set(KShadow, v.ShadowQuality);
        t.Set(KAa, v.AntiAliasing);
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out RenderSettings result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var r = new RenderSettings();
        var v = t.Get(KShadow);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToInt32(v, out var q, ref e)) return e.AtKey("shadow_quality");
            r.ShadowQuality = q;
        }

        v = t.Get(KAa);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToBoolean(v, out var aa, ref e)) return e.AtKey("aa");
            r.AntiAliasing = aa;
        }

        result = r;
        return true;
    }
}

/// <summary>Hand-written live view (task 3.1).</summary>
public readonly struct HandPlayerConfigView(LuaTable table)
{
    private static readonly LuaValue KName = "Name";
    private static readonly LuaValue KLevel = "Level";
    private static readonly LuaValue KSpeed = "Speed";
    private static readonly LuaValue KTitle = "Title";
    private static readonly LuaValue KStats = "Stats";

    public LuaTable Table { get; } = table;

    public string Name
    {
        get
        {
            var e = default(MarshalError);
            return LuaConvert.TryToString(Table.Get(KName), out var s, ref e) ? s : throw new LuaMarshalException("Name: " + e);
        }
        set => Table.Set(KName, value);
    }

    public int Level
    {
        get
        {
            var e = default(MarshalError);
            return LuaConvert.TryToInt32(Table.Get(KLevel), out var i, ref e) ? i : throw new LuaMarshalException("Level: " + e);
        }
        set => Table.Set(KLevel, value);
    }

    public double Speed
    {
        get
        {
            var e = default(MarshalError);
            return LuaConvert.TryToDouble(Table.Get(KSpeed), out var d, ref e) ? d : throw new LuaMarshalException("Speed: " + e);
        }
        set => Table.Set(KSpeed, value);
    }

    public string? Title
    {
        get
        {
            var v = Table.Get(KTitle);
            if (v.IsNil) return null;
            var e = default(MarshalError);
            return LuaConvert.TryToString(v, out var s, ref e) ? s : throw new LuaMarshalException("Title: " + e);
        }
        set => Table.Set(KTitle, value);
    }

    public HandStatsView Stats =>
        Table.Get(KStats).TryGetTable(out var t) ? new HandStatsView(t) : throw new LuaMarshalException("Stats: expected table");
}

public readonly struct HandStatsView(LuaTable table)
{
    private static readonly LuaValue KStrength = "Strength";
    private static readonly LuaValue KAgility = "Agility";

    public LuaTable Table { get; } = table;

    public int Strength
    {
        get
        {
            var e = default(MarshalError);
            return LuaConvert.TryToInt32(Table.Get(KStrength), out var i, ref e) ? i : throw new LuaMarshalException("Strength: " + e);
        }
        set => Table.Set(KStrength, value);
    }

    public int Agility
    {
        get
        {
            var e = default(MarshalError);
            return LuaConvert.TryToInt32(Table.Get(KAgility), out var i, ref e) ? i : throw new LuaMarshalException("Agility: " + e);
        }
        set => Table.Set(KAgility, value);
    }
}
