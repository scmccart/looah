namespace Looah.Generators.Tests;

/// <summary>What scripts and hosts see of the shapes and collections in Samples.cs (table-conversions, host-calls; D-087).</summary>
public sealed class GeneratedTableTests
{
    private readonly LuaEngine _engine = new();

    public GeneratedTableTests()
    {
        _engine.RegisterMarshaler<Hero, Hero.LuaShape>();
        _engine.RegisterMarshaler<Item, Item.LuaShape>();
        _engine.Globals[_engine.CreateString("shop")] = _engine.Binding<Shop.LuaBinding>().ToLua(Shop);
        _engine.Globals[_engine.CreateString("player")] = _engine.Binding<Player.LuaBinding>().ToLua(Player);
    }

    private Shop Shop { get; } = new();

    private Player Player { get; } = new();

    private LuaFunction Load(string source) => ((LuaLoadResult.Loaded)_engine.Load(source, "=test")).Function;

    private T Run<T>(string source) => _engine.Invoke<T>(Load(source));

    private string Error(string source) => Assert.Throws<LuaException>(() => _engine.Call(Load(source))).Message;

    private string ResultError<T>(string source) => Assert.Throws<LuaException>(() => Run<T>(source)).Message;

    [Fact]
    public void Missing_keys_keep_defaults()
    {
        var hero = Run<Hero>("return { name = 'ann' }");
        Assert.Equal(("ann", null, 5, 1, null, Mood.Angry), (hero.Name, hero.Title, hero.Level, hero.Strength, hero.Speed, hero.Mood));
        Assert.Equal([new Item("knife")], hero.Items);
        Assert.Null(hero.Rest);
    }

    // C# can't skip an init member in an initializer, whether its default comes from there, a constructor or a base class.
    [Fact]
    public void Init_members_keep_defaults_too()
    {
        _engine.RegisterMarshaler<Fish, Fish.LuaShape>();
        _engine.RegisterMarshaler<Step, Step.LuaShape>();
        var fish = Run<Fish>("return { name = 'f' }");
        Assert.Equal(("f", 3, 5, "cod"), (fish.Name, fish.Health, fish.Speed, fish.Kind));
        fish = Run<Fish>("return { name = 'f', hp = 1, speed = 2, kind = '[eel]', knots = 'ignored' }");
        Assert.Equal(("f", 1, 2, "eel"), (fish.Name, fish.Health, fish.Speed, fish.Kind));
        Assert.Equal(new Step(7) { Times = 2 }, Run<Step>("return {}"));
        Assert.Equal(new Step(1) { Times = 4 }, Run<Step>("return { length = 1, times = 4 }"));
    }

    [Fact]
    public void A_collection_the_host_binds_is_live()
    {
        Assert.Equal(1, Run<int>("return shop.shoal.count"));
        Shop.Shoal.Add(Shop.Shoal[0]);
        Assert.Equal(2, Run<int>("return shop.shoal.count"));
    }

    [Fact]
    public void Every_kind_of_member_is_read()
    {
        var hero = Run<Hero>("""
            return {
              name = 'ann', title = 'sir', level = 2, strength = 3, speed = 1.5, mood = 0, tag = 't', power = 99,
              items = { { name = 'a' }, { name = 'b', count = 4 } },
              scores = { x = { 1, 2 }, y = {} },
              base = { strength = 8 }, home = '1,2', owner = player, notes = { 'p', nil, 'q' },
              other = 'o', [1] = 'one',
            }
            """);
        Assert.Equal(("ann", "sir", 2, 3, 1.5, Mood.Calm, "t", 6), (hero.Name, hero.Title, hero.Level, hero.Strength, hero.Speed, hero.Mood, hero.Tag, hero.Power));
        Assert.Equal([new("a"), new Item("b", 4)], hero.Items);
        Assert.Equal([1, 2], hero.Scores!["x"]);
        Assert.Empty(hero.Scores["y"]);
        Assert.Equal((8, new Point(1, 2), Player), (hero.Base!.Strength, hero.Home, hero.Owner));
        Assert.Equal(["p", null, "q"], hero.Notes);
        Assert.Equal(2, hero.Rest!.Count());
    }

    [Fact]
    public void A_round_trip_keeps_members_and_the_other_keys()
    {
        var hero = Run<Hero>("return { name = 'ann', items = { { name = 'b', count = 4 } }, home = '1,2', other = 'o', tag = 't' }");
        var again = _engine.Invoke<Hero, Hero>(Load("local h = ... if h.power == 5 and h.unmarked == nil and h.cache == nil then return h end"), hero);
        Assert.NotSame(hero, again);
        Assert.Equal((hero.Name, hero.Home, hero.Tag, hero.Mood), (again.Name, again.Home, again.Tag, again.Mood));
        Assert.Equal(hero.Items, again.Items);
        Assert.Equal("o", again.Rest![_engine.CreateString("other")].ToString());
    }

    [Fact]
    public void A_script_changes_a_copy()
    {
        _engine.Call(Load("shop.stock[1].count = 9 shop.stock[2] = { name = 'x' }"));
        Assert.Equal([new Item("rope", 2)], Shop.Stock);
        _engine.Call(Load("local s = shop.stock s[1].count = 9 s[2] = { name = 'x' } shop.stock = s"));
        Assert.Equal([new Item("rope", 9), new Item("x")], Shop.Stock);
    }

    [Fact]
    public void Bindings_take_and_give_tables()
    {
        Assert.Equal(6, Run<int>("return shop:count_all({ { name = 'a', count = 2 }, { name = 'b' } }, { [0] = 1, [1] = 2 })"));
        Assert.Equal(0, Run<int>("return shop:count_all({}, nil)"));
        Assert.True(Run<bool>("local p = shop:players(player, player) return #p == 2 and p[1] == player and p[1] == p[2]"));
        Assert.True(Run<bool>("return shop.featured == nil and shop.owner == nil"));
        _engine.Call(Load("shop.featured = { name = 'f' } shop.owner = { name = 'o' }"));
        Assert.Equal((new Item("f"), "o"), (Shop.Featured, Shop.Owner!.Name));
        _engine.Call(Load("shop.featured = nil shop.owner = nil"));
        Assert.Equal((null, null), (Shop.Featured, Shop.Owner));
    }

    [Theory]
    [InlineData("shop.stock = 1", "test:1: 'stock' of Shop can't be the number 1: a list was expected")]
    [InlineData("shop.stock = { { name = 'a' }, { name = 'b' }, { name = 'c', count = 'x' } }", "test:1: 'stock[3].count' of Shop can't be a string: a whole number that fits int or nil was expected")]
    [InlineData("shop.stock = { { count = 1 } }", "test:1: 'stock[1].name' of Shop can't be nil: a string was expected")]
    [InlineData("shop.featured = { name = 'a', cuont = 1 }", "test:1: 'featured' of Shop can't be assigned: unknown key 'cuont'")]
    [InlineData("shop.stock = { { name = 'a', cuont = 1 } }", "test:1: 'stock' of Shop can't be assigned: unknown key 'cuont' (in 'stock[1]')")]
    [InlineData("shop.owner = { name = 'a', owner = shop }", "test:1: 'owner.owner' of Shop can't be a userdata: a Player was expected")]
    [InlineData("shop:count_all({ {} })", "test:1: bad argument #1 to 'count_all' ('[1].name' is nil: a string was expected)")]
    [InlineData("shop:count_all({ name = 1 })", "test:1: bad argument #1 to 'count_all' (table without an entry [1] is not a list)")]
    public void Errors_name_the_place(string source, string expected) => Assert.Equal(expected, Error(source));

    [Theory]
    [InlineData("return {}", "result #1 of main chunk test: 'name' is nil: a string was expected")]
    [InlineData("return { name = 'a', items = { { name = 'b' }, { name = 2 } } }", "result #1 of main chunk test: 'items[2].name' is the number 2: a string was expected")]
    public void Errors_of_a_result_name_the_place(string source, string expected) => Assert.Equal(expected, ResultError<Hero>(source));

    [Fact]
    public void A_failed_assignment_changes_nothing()
    {
        Error("shop.stock = { { name = 'a' }, {} }");
        Assert.Equal([new Item("rope", 2)], Shop.Stock);
    }

    [Fact]
    public void Each_engine_has_its_own_keys()
    {
        var other = new LuaEngine();
        other.RegisterMarshaler<Item, Item.LuaShape>();
        var load = (LuaLoadResult.Loaded)other.Load("return { name = 'a', count = 3 }", "=test");
        Assert.Equal(new Item("a", 3), other.Invoke<Item>(load.Function));
        Assert.Equal(new Item("a", 3), Run<Item>("return { name = 'a', count = 3 }"));
    }

    [Fact]
    public void Reading_a_struct_of_numbers_allocates_nothing()
    {
        _engine.RegisterMarshaler<Pair, Pair.LuaShape>();
        var function = Load("return PAIR");
        _engine.Globals[_engine.CreateString("PAIR")] = LuaConvert<Pair>.ToLua(_engine, new(1, 2));
        Assert.Equal(new Pair(1, 2), _engine.Invoke<Pair>(function));
        _engine.Invoke<Pair>(function);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            _engine.Invoke<Pair>(function);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

[LuaTable]
public readonly partial record struct Pair(double X, double Y);
