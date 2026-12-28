using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts against the bindings the build generated for Samples.cs (generated-bindings, D-086).</summary>
public sealed class GeneratedObjectTests
{
    private readonly Lua _lua = new();

    private void Set(string name, LuaValue value) => _lua.Set(name, value);

    private Player AddPlayer()
    {
        var player = new Player();
        Set("p", _lua.Engine.Binding<Player.LuaBinding>().ToLua(player));
        return player;
    }

    private Mage AddMage()
    {
        var mage = new Mage { Name = "mia" };
        Set("m", _lua.Engine.Binding<Mage.LuaBinding>().ToLua(mage));
        return mage;
    }

    private void AssertPrints(string expected, string source) => Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", _lua.Run(source));

    [Fact]
    public void Marked_members_are_read_assigned_and_called()
    {
        var player = AddPlayer();
        AssertPrints("8", "p.health = 5 p:heal(3) print(p.health)");
        Assert.Equal(8, player.Health);
        AssertPrints("100\t7\t5\t3", "print(p.max_health, p.id, p.score, p.secret_level)");
        AssertPrints("1", "p.mood = 1 print(p.mood)");
        Assert.Equal(Mood.Angry, player.Mood);
        AssertPrints("nil\t4", "local a = p.class p.class = 4 print(a, p.class)");
        AssertPrints("bob", "p.password = 'bob' print(p.name)");
        AssertPrints("2", "print(p:count_arguments(true))");
    }

    [Theory]
    [InlineData("return p.hidden or p.Health or p.FindFriend", "nil")]
    [InlineData("return select(2, pcall(function() p.hidden = 1 end))", "test:1: Player has no member 'hidden'")]
    [InlineData("return select(2, pcall(function() p.id = 1 end))", "test:1: 'id' of Player can't be assigned to")]
    [InlineData("return select(2, pcall(function() p.max_health = 1 end))", "test:1: 'max_health' of Player can't be assigned to")]
    [InlineData("return select(2, pcall(function() p.score = 1 end))", "test:1: 'score' of Player can't be assigned to")]
    [InlineData("return select(2, pcall(function() return p.password end))", "test:1: 'password' of Player can't be read")]
    [InlineData("return select(2, pcall(function() p.name = nil end))", "test:1: 'name' of Player can't be nil: a string was expected")]
    [InlineData("return select(2, pcall(function() p.friend = 1 end))", "test:1: 'friend' of Player can't be the number 1: a Player was expected")]
    [InlineData("return select(2, pcall(function() p.position = 1 end))", "test:1: 'position' of Player can't be the number 1: a point was expected")]
    [InlineData("return select(2, pcall(function() p:heal('3') end))", "test:1: bad argument #1 to 'heal' (number expected, got string)")]
    [InlineData("return select(2, pcall(function() p:greet() end))", "test:1: bad argument #1 to 'greet' (Player expected, got no value)")]
    [InlineData("return select(2, pcall(function() p:move(1) end))", "test:1: bad argument #1 to 'move' (point expected, got number)")]
    public void What_a_script_gets_wrong_is_an_error(string source, string expected)
    {
        AddPlayer();
        AssertPrints(expected, $"print((function() {source} end)())");
    }

    [Fact]
    public void Nil_is_null_only_where_the_type_allows_it()
    {
        var player = AddPlayer();
        AssertPrints("nil\tsir\tnil", "local a = p.title p.title = 'sir' local b = p.title p.title = nil print(a, b, p.title)");
        Assert.Null(player.Nickname);
        AssertPrints("nil\ttrue", "print(p:find_friend(), (function() p.friend = p return p:find_friend() == p end)())");
        AssertPrints("ann greets ann with nothing\tann greets ann with tea", "print(p:greet(p), p:greet(p, 'tea'))");
        AssertPrints("nil", "p.friend = nil print(p.friend)");
    }

    [Fact]
    public void Marshalers_convert_for_the_assembly_and_for_a_member()
    {
        var player = AddPlayer();
        AssertPrints("1,2\tnil", "p.position = '1,2' print(p.position, p.home)");
        AssertPrints("3,4\tnil", "p.home = '3,4' local home = p.home p.home = nil print(home, p.home)");
        AssertPrints("2,3\t13,23", "print(p:move('1,1'), p:move('1,0', '10,20'))");
        Assert.Equal(new Point(13, 23), player.Position);
        AssertPrints("nil\t[x]\t[y!]", "local a = p.tag p.tag = '[x]' print(a, p.tag, p:quote('[y]'))");
        Assert.Equal("x", player.Tag);
        AssertPrints("test:1: bad argument #1 to 'quote' (string in brackets expected, got string)", "print(select(2, pcall(function() p:quote('y') end)))");
    }

    [Fact]
    public void Metamethods_are_static_methods()
    {
        AddPlayer();
        Set("q", _lua.Engine.Binding<Player.LuaBinding>().ToLua(new Player { Health = 1 }));
        AssertPrints("Player(ann)\t15\t3\tann: hey!\ttrue\tfalse", "print(tostring(p), p + 5, #p, p('hey'), q < p, p < q)");
        AssertPrints("4\t-10", "print(p - 6, -p)");
        AssertPrints("Player", "print(getmetatable(p))");
    }

    [Fact]
    public void A_derived_class_adds_to_its_base()
    {
        AddPlayer();
        AddMage();
        AssertPrints("10\t7\tmia\t3", "print(m.health, m.mana, m.name, m.secret_level)");
        AssertPrints("13\tPlayer(mia)\t7\tMage", "m:heal(3) print(m.health, tostring(m), #m, getmetatable(m))");
        AssertPrints("ann greets mia with nothing\ttrue", "p.friend = m print(p:greet(m), p < m)");
        AssertPrints("nil\tfalse", "print(p.mana, (pcall(m.as_mage, p)))");
    }

    [Fact]
    public void An_object_is_one_value_whatever_type_a_member_declares()
    {
        AddPlayer().Friend = AddMage();
        AssertPrints("true\ttrue\ttrue\t7", "print(rawequal(m, m:as_player()), rawequal(m, m:as_mage()), rawequal(m, p.friend), p.friend.mana)");
    }

    [Fact]
    public void A_derived_class_without_the_attribute_is_its_base()
    {
        AddPlayer().Friend = new Rogue { Name = "rob" };
        AssertPrints("Player\trob\ttrue", "print(getmetatable(p.friend), p.friend.name, rawequal(p.friend, p.friend))");
    }

    [Fact]
    public void A_class_the_host_doesnt_own_has_the_members_its_binding_picks()
    {
        var monster = new Monster();
        AddPlayer().Target = monster;
        AssertPrints("orc\t20\tnil\tfalse", "t = p.target print(t.species, t.hp, t.secret, t.enraged)");
        AssertPrints("15\torcorc\t3", "t:take_damage(5) print(t.hp, t:roar(2), t:raw(1, 2))");
        AssertPrints("1\ttrue", "t.enraged = true print(t.hp, t.enraged)");
        AssertPrints("test:1: 'species' of Monster can't be assigned to", "print(select(2, pcall(function() t.species = 'elf' end)))");
    }

    [Fact]
    public void A_binding_can_extend_the_binding_of_a_base_class()
    {
        var boss = _lua.Engine.Binding<BossBinding>();
        var target = new Boss();
        Set("b", boss.ToLua(target));
        Set("again", boss.ToLua(target));
        AssertPrints("1\torc\tBigBoss\ttrue\tfalse", "print(b.phase, b.species, getmetatable(b), b == again, rawequal(b, again))");
        AddPlayer();
        AssertPrints("20", "p.target = b print(p.target.hp)");
    }

    [Fact]
    public void Objects_convert_without_registering_their_class()
    {
        var engine = _lua.Engine;
        var player = new Player();
        engine.SetGlobal("p", player);
        engine.SetGlobal<Player>("m", new Mage { Name = "mia" }); // its own binding, whatever the host declares
        engine.SetGlobal("r", new Rogue { Name = "rob" });
        engine.SetGlobal<Player?>("none", null);
        AssertPrints("Player\t7\tMage\tPlayer\tnil", "print(getmetatable(p), m.mana, getmetatable(m), getmetatable(r), none)");
        Assert.True(LuaValue.RawEquals(engine.Binding<Player.LuaBinding>().ToLua(player), engine.GetGlobal<LuaValue>("p")));

        Assert.Same(player, engine.GetGlobal<Player>("p"));
        Assert.IsType<Mage>(engine.GetGlobal<Player>("m"));
        Assert.IsType<Mage>(engine.GetGlobal<Mage>("m"));
        Assert.Equal("rob", engine.GetGlobal<Rogue>("r").Name);
        Assert.Equal("ann", engine.Invoke<Player, Player>(engine.LoadOrThrow("return ...", "=f"), player).Name);

        Assert.Equal("global 'p' is a userdata where a Mage was expected", Assert.Throws<LuaException>(() => engine.GetGlobal<Mage>("p")).Message);
        Assert.Equal("global 'none' is nil where a Player was expected", Assert.Throws<LuaException>(() => engine.GetGlobal<Player>("none")).Message);
    }

    [Fact]
    public void An_unregistered_class_takes_only_objects_its_binding_shows()
    {
        // This userdata offers scripts nothing, so it must not become one that offers the object's members.
        var player = new Player();
        _lua.Engine.SetGlobal("opaque", _lua.Engine.CreateUserdata(player));
        Assert.Throws<LuaException>(() => _lua.Engine.GetGlobal<Player>("opaque"));
        _lua.Engine.SetGlobal("p", player);
        Assert.Same(player, _lua.Engine.GetGlobal<Player>("p"));
    }

    [Fact]
    public void A_registration_replaces_the_binding_of_the_class()
    {
        _lua.Engine.SetGlobal("p", new Player());
        _lua.Engine.RegisterBinding<Player, Player.LuaBinding>();
        Assert.Equal("ann", _lua.Engine.GetGlobal<Player>("p").Name);
    }

    [Fact]
    public void A_nested_record_can_be_marked()
    {
        Set("n", _lua.Engine.Binding<Outer.Inner.LuaBinding>().ToLua(new Outer.Inner(4)));
        AssertPrints("4\tNested", "print(n.value, getmetatable(n))");
    }

    [Theory]
    [InlineData("return function() for i = 1, 100 do p.health = p.health + 1 p:heal(1) end end")]
    [InlineData("return function() for i = 1, 100 do local n = p.name, p.title end end")]
    [InlineData("return function() for i = 1, 100 do local f = p.friend p.friend = f f:heal(1) f.mana = f.mana + 1 end end")]
    [InlineData("return function() for i = 1, 100 do local n = p + 1, #p, p < m end end")]
    [InlineData("return function() for i = 1, 100 do t.hp = t.hp + 1 t:take_damage(1) t.enraged = t.enraged end end")]
    public void Warm_members_allocate_nothing(string source)
    {
        var player = AddPlayer();
        player.Friend = AddMage();
        player.Target = new Monster();
        _lua.Run("t = p.target");
        _lua.AssertWarmLoopAllocatesNothing(source);
    }
}
