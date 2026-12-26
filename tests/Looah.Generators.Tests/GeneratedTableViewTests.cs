using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>What a host sees through a <c>[LuaTableView]</c> type (table-views; D-089).</summary>
public sealed class GeneratedTableViewTests
{
    private readonly Lua _lua = new();

    private LuaEngine Engine => _lua.Engine;

    // A view of T, which scripts have too.
    private UnitView View(string source) => new(Engine, Run<LuaTable>("T = " + source + " return T"));

    private T Run<T>(string source) => Engine.Invoke<T>(_lua.Compile(source));

    [Fact]
    public void Properties_read_and_write_entries()
    {
        var unit = View("{ name = 'ann', level = 7, hp = 1.5, mood = 1, home = '1,2', stats = { strength = 12 } }");
        Assert.Equal(("ann", 7, 1.5, Mood.Angry, new Point(1, 2), 12), (unit.Name, unit.Level, unit.Health, unit.Mood, unit.Home, unit.Stats.Strength));
        unit.Name = "bob";
        unit.Level++;
        unit.Health = 2;
        unit.Home = new(3, 4);
        unit.Secret = 5;
        Assert.True(Run<bool>("return T.name == 'bob' and T.level == 8 and T.hp == 2 and T.home == '3,4' and T.secret == 5"));
    }

    [Fact]
    public void Changes_by_a_script_are_seen()
    {
        var unit = View("{ level = 1, stats = { strength = 1 } }");
        var stats = unit.Stats;
        _lua.Run("T.level = 2 T.stats.strength = 3");
        Assert.Equal((2, 3), (unit.Level, stats.Strength));
        _lua.Run("T.stats = { strength = 4 }");
        Assert.Equal((4, 3), (unit.Stats.Strength, stats.Strength));
    }

    [Fact]
    public void Nested_views_change_the_nested_table()
    {
        var unit = View("{ stats = { strength = 1 }, mount = { level = 1 } }");
        var stats = unit.Stats;
        stats.Strength = 2;
        unit.Mount!.Level = 3; // C# allows this only as the type is a class
        Assert.True(Run<bool>("return T.stats.strength == 2 and T.mount.level == 3"));
        unit.Spare = stats;
        Assert.True(Run<bool>("return T.spare == T.stats"));
        Assert.Equal(stats, unit.Spare);
        unit.Spare = null;
        unit.Mount = null;
        Assert.True(Run<bool>("return T.spare == nil and T.mount == nil"));
        Assert.Null(unit.Mount);
    }

    [Fact]
    public void A_missing_entry_is_null_and_null_removes_one()
    {
        var unit = View("{ title = 'sir', rank = 2 }");
        Assert.Equal(("sir", 2), (unit.Title, unit.Rank));
        unit.Title = null;
        unit.Rank = null;
        Assert.Equal((null, null, null), (unit.Title, unit.Rank, unit.Spare));
        Assert.True(Run<bool>("return next(T) == nil"));
    }

    [Fact]
    public void Metamethods_are_ignored()
    {
        var unit = View("setmetatable({}, { __index = function() error('ran') end, __newindex = function() error('ran') end })");
        Assert.Null(unit.Title);
        unit.Title = "x";
        Assert.True(Run<bool>("return rawget(T, 'title') == 'x'"));
    }

    [Fact]
    public void Collections_and_shapes_are_copied()
    {
        var unit = View("{ scores = { 1, 2 }, held = { name = 'rope' } }");
        unit.Scores.Add(3);
        Assert.Equal([1, 2], unit.Scores);
        unit.Scores = [4];
        Assert.Equal(new Item("rope"), unit.Held);
        unit.Held = new("lamp", 2);
        Assert.True(Run<bool>("return #T.scores == 1 and T.scores[1] == 4 and T.held.count == 2"));
    }

    [Theory]
    [InlineData("{ }", "'UnitView.level' is nil: a whole number that fits int was expected")]
    [InlineData("{ level = 'x' }", "'UnitView.level' is a string: a whole number that fits int was expected")]
    [InlineData("{ level = 1.5 }", "'UnitView.level' is the number 1.5: a whole number that fits int was expected")]
    public void A_wrong_entry_is_a_lua_error(string source, string expected)
    {
        var unit = View(source);
        Assert.Equal(expected, Assert.Throws<LuaException>(() => unit.Level).Message);
    }

    [Fact]
    public void Errors_name_the_place()
    {
        var unit = View("{ stats = 1, scores = { 1, 'x' }, held = { name = 'a', cuont = 1 } }");
        Assert.Equal("'UnitView.stats' is the number 1: a table was expected", Assert.Throws<LuaException>(() => unit.Stats).Message);
        Assert.StartsWith("'UnitView.scores[2]' is a string: ", Assert.Throws<LuaException>(() => unit.Scores).Message, StringComparison.Ordinal);
        Assert.Equal("unknown key 'cuont' (in 'UnitView.held')", Assert.Throws<LuaException>(() => unit.Held).Message);
    }

    [Fact]
    public void A_default_view_says_so()
    {
        var none = default(UnitView);
        Assert.Throws<InvalidOperationException>(() => none.Level);
        Assert.Throws<InvalidOperationException>(() => none.Level = 1);
        Assert.Throws<InvalidOperationException>(() => UnitView.LuaView.ToLua(Engine, none));
        Assert.Throws<ArgumentNullException>(() => new UnitView(Engine, null!));
        Assert.Throws<ArgumentNullException>(() => new UnitView(null!, Engine.CreateTable()));
    }

    [Fact]
    public void Bindings_take_and_give_views()
    {
        Engine.Globals[Engine.CreateString("guild")] = Engine.Binding<Guild.LuaBinding>().ToLua(new Guild());
        Assert.True(Run<bool>("local t = { level = 1 } return guild:promote(t) == t and t.level == 2"));
        Assert.True(Run<bool>("return guild:promote(nil) == nil and guild.leader == nil"));
        Assert.True(Run<bool>("local t = { level = 1 } guild.leader = t return guild.leader == t"));
        Assert.Equal(3, Run<int>("return guild:total({ { level = 1 }, { level = 2 } })"));
        Assert.Equal(
            "'UnitView.level' is a string: a whole number that fits int was expected",
            Run<string>("local ok, e = pcall(guild.promote, guild, { level = 'x' }) return (e:gsub('^test:1: ', ''))"));
        Assert.Equal(
            "test:1: 'leader' of Guild can't be the number 1: a table or nil was expected",
            Assert.Throws<LuaException>(() => _lua.Run("guild.leader = 1")).Message);
    }

    [Fact]
    public void Shapes_and_calls_have_views()
    {
        Engine.RegisterMarshaler<UnitView, UnitView.LuaView>();
        Engine.RegisterMarshaler<Party, Party.LuaShape>();
        var party = Run<Party>("T = { level = 1 } return { first = T, others = { a = T } }");
        var first = party.First;
        first.Level = 5;
        Assert.Equal(5, party.Others["a"].Level);
        Assert.Equal(5, Engine.Invoke<UnitView, int>(_lua.Compile("local u = ... return u == T and u.level"), first));
    }

    // Its default would be useless, and the host would see that only when it reads an entry.
    [Fact]
    public void A_shape_needs_its_struct_views()
    {
        Engine.RegisterMarshaler<Camera, Camera.LuaShape>();
        Assert.Equal("result #1 of main chunk test: 'target' is nil: a table was expected", Assert.Throws<LuaException>(() => Run<Camera>("return {}")).Message);
        var camera = Run<Camera>("return { target = { level = 3 } }");
        Assert.Equal((3, null, null), (camera.Target.Level, camera.Previous, camera.Mount));
    }

    [Fact]
    public void A_view_stays_in_its_engine()
    {
        var other = new LuaEngine();
        var unit = View("{}");
        Assert.Throws<InvalidOperationException>(() => unit.Spare = new StatsView(other, other.CreateTable()));
        Assert.Null(unit.Spare);
    }

    // 1,000 times the same 1,000 tables, each of which makes an object.
    [Fact]
    public void Views_that_are_objects_count_in_a_conversion()
    {
        var lua = new Lua(new() { MaxMemory = 16 << 20 });
        lua.Engine.Globals[lua.Engine.CreateString("guild")] = lua.Engine.Binding<Guild.LuaBinding>().ToLua(new Guild());
        const string source = "local t, l, o = { level = 1 }, {}, {} for i = 1, 1000 do l[i] = t end for i = 1, N do o[i] = l end print(guild:total_of(o))";
        Assert.Equal("10000\n", lua.Run(source.Replace("N", "10", StringComparison.Ordinal)));
        Assert.Contains("table too large to convert", Assert.Throws<LuaException>(() => lua.Run(source.Replace("N", "1000", StringComparison.Ordinal))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("for i = 1, 1e7 do guild.mounts:insert({ level = 1, name = ('x'):rep(1000) .. i }) end")]
    [InlineData("local keep = {} for i = 1, 1e7 do guild.mounts = { { level = i } } keep[i] = guild.mounts end")]
    public void Views_in_a_hosts_list_count(string source)
    {
        var lua = new Lua(new() { MaxMemory = 8 << 20 });
        lua.Engine.Globals[lua.Engine.CreateString("guild")] = lua.Engine.Binding<Guild.LuaBinding>().ToLua(new Guild());
        Assert.Equal("not enough memory", Assert.Throws<LuaException>(() => lua.Run(source)).Message);
    }

    // A struct with a Lua value in it can't be marked where it is, so a limited engine refuses to add one (D-088).
    [Fact]
    public void Scripts_cant_hide_tables_in_a_hosts_list_of_views()
    {
        var lua = new Lua(new() { MaxMemory = 8 << 20 });
        var guild = new Guild();
        lua.Engine.Globals[lua.Engine.CreateString("guild")] = lua.Engine.Binding<Guild.LuaBinding>().ToLua(guild);
        Assert.Throws<LuaException>(() => lua.Run("for i = 1, 1e7 do guild.members:insert({ level = 1, name = ('x'):rep(1000) .. i }) end"));
        Assert.True(guild.Members.Count < 10_000, $"{guild.Members.Count} are kept");
    }

    [Fact]
    public void Numbers_and_nested_structs_allocate_nothing()
    {
        var unit = View("{ level = 7, hp = 1.5, stats = { strength = 12 } }");
        static double Use(UnitView unit)
        {
            var sum = 0.0;
            for (var i = 0; i < 100; i++)
            {
                unit.Level = i;
                var stats = unit.Stats;
                stats.Strength = i;
                sum += unit.Level + unit.Health + unit.Stats.Strength + (unit.Rank ?? 0);
            }

            return sum;
        }

        Use(unit);
        Use(unit);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Use(unit);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

[LuaTableView]
public readonly partial struct UnitView
{
    public partial string Name { get; set; }

    public partial int Level { get; set; }

    [LuaMember("hp")]
    public partial double Health { get; set; }

    public partial Mood Mood { get; }

    public partial Point Home { get; set; }

    public partial string? Title { get; set; }

    public partial int? Rank { get; set; }

    public partial StatsView Stats { get; }

    public partial StatsView? Spare { get; set; }

    public partial MountView? Mount { get; set; }

    public partial List<int> Scores { get; set; }

    public partial Item Held { get; set; }

    internal partial int Secret { set; }

    public string Label => $"{Name} ({Level})";
}

[LuaTableView]
public partial struct StatsView
{
    public partial int Strength { get; set; }
}

[LuaTableView]
public sealed partial class MountView
{
    public partial int Level { get; set; }
}

[LuaTable]
public partial class Party
{
    public required UnitView First { get; set; }

    public Dictionary<string, UnitView> Others { get; set; } = [];
}

[LuaTable]
public partial class Camera
{
    public UnitView Target { get; set; }

    public UnitView? Previous { get; set; }

    public MountView? Mount { get; set; }
}

[LuaObject]
public partial class Guild
{
    [LuaMember]
    public IList<MountView> Mounts { get; set; } = new List<MountView>();

    [LuaMember]
    public int TotalOf(List<List<MountView>> all) => all.Sum(l => l.Sum(m => m.Level));

    [LuaMember]
    public UnitView? Leader { get; set; }

    [LuaMember]
    public IList<UnitView> Members { get; } = new List<UnitView>();

    [LuaMember]
    public UnitView? Promote(UnitView? unit)
    {
        if (unit is { } some)
        {
            some.Level++;
        }

        return unit;
    }

    [LuaMember]
    public int Total(List<MountView> all) => all.Sum(m => m.Level);
}
