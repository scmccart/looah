using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts against the class objects, enums and generic methods of ClassSamples.cs (class-objects, D-092).</summary>
public sealed class GeneratedClassTests
{
    private readonly Lua _lua = new();

    public GeneratedClassTests() => Expose(_lua);

    private static void Expose(Lua lua)
    {
        var engine = lua.Engine;
        lua.Set("Unit", engine.Binding<Unit.LuaBinding>().ClassObject);
        lua.Set("Hero", engine.Binding<HeroUnit.LuaBinding>().ClassObject);
        lua.Set("Settings", engine.Binding<SettingsBinding>().ClassObject);
        lua.Set("Wheel", engine.Binding<Wheel.LuaBinding>().ClassObject);
        lua.Set("Engine", engine.Binding<Engine2Binding>().ClassObject);
        lua.Set("Car", engine.Binding<Car.LuaBinding>().ClassObject);
        lua.Set("Vault", engine.Binding<Vault.LuaBinding>().ClassObject);
        lua.Set("Element", ElementLua.CreateTable(engine));
        lua.Set("car", engine.Binding<Car.LuaBinding>().ToLua(new Car()));
        lua.Set("hero", engine.Binding<HeroUnit.LuaBinding>().ToLua(new HeroUnit()));
    }

    private void AssertGives(string expected, string expression) => Assert.Equal(expected + "\n", _lua.Run($"print({expression})"));

    private void AssertFails(string expected, string code) =>
        Assert.Equal("test:1: " + expected + "\n", _lua.Run($"print(select(2, pcall(function() {code} end)))"));

    [Fact]
    public void Static_members_are_on_the_class_object()
    {
        AssertGives("60\tonwards\t7", "Unit.max_level, Unit.s_motto, Unit.count");
        AssertGives("hi a and 0\thi a and 2", "Unit.greet('a'), Unit.greet('a', 'b', 'c')");
        AssertGives("true\t12", "Unit.try_parse('12')");
        AssertGives("0\t3", "Unit.count_arguments(), Unit.count_arguments(1, nil, nil)");
        AssertGives("nil\tnil\tnil", "Unit.unmarked, Unit.name, Unit.level");
    }

    [Fact]
    public void Objects_and_the_class_have_names_of_their_own()
    {
        AssertGives("1\t7", "Unit.new().count, Unit.count");
        AssertGives("nil\tnil", "Unit.new().max_level, Unit.new().new");
        AssertGives("object\tclass 3", "Settings.new('abc'):describe(), Settings.describe(3)");
    }

    [Fact]
    public void Constructors_are_overloads_of_new()
    {
        AssertGives("nobody\ta\t1\t9", "Unit.new().name, Unit.new('a').name, Unit.new('a').level, Unit.new('a', 9).level");
        AssertGives("a II", "Unit.new(Unit.new('a')).name");
        AssertGives("true\tUnit", "Unit.new() ~= Unit.new(), getmetatable(Unit.new())");
        AssertGives("x", "getmetatable(Vault.new('x')) == 'Vault' and 'x'");
    }

    [Fact]
    public void Static_members_arent_inherited()
    {
        AssertGives("nil\tnil\tnil", "Hero.new, Hero.count, Hero.max_level");
        AssertGives("nobody\thero\t1", "hero.name, hero.title, hero.count");
    }

    [Fact]
    public void A_binding_class_includes_and_adds_static_members()
    {
        AssertGives("8\t6\t10\t4", "Settings.new(4):double(), Settings.new('abc'):double(), Settings.default():double(), Settings.default(2):double()");
        AssertGives("1.2\tnil", "Settings.version, Settings.hidden");
        _lua.Run("Settings.volume = 0.5 Settings.s_table = {Settings.volume}");
        AssertGives("0.5\t0.5", "Settings.volume, Settings.s_table[1]");
        _lua.Run("Settings.s_table = nil");
    }

    [Theory]
    [InlineData("Unit.new = print", "'new' of class Unit can't be assigned to")]
    [InlineData("Unit.max_level = 1", "'max_level' of class Unit can't be assigned to")]
    [InlineData("Unit.count = 1", "'count' of class Unit can't be assigned to")]
    [InlineData("Unit.other = 1", "class Unit has no member 'other'")]
    [InlineData("Settings.volume = 'x'", "'volume' of class Settings can't be a string: a number was expected")]
    [InlineData("Unit.new({})", "no overload of 'new' takes (table): expected (), (string [, integer]) or (Unit)")]
    [InlineData("Unit.new(1.5)", "no overload of 'new' takes (number): expected (), (string [, integer]) or (Unit)")]
    [InlineData("Unit.greet()", "bad argument #1 to 'greet' (string expected, got no value)")]
    [InlineData("Unit.new():element(Unit)", "bad argument #1 to 'element' (whole number that fits Element expected, got userdata)")]
    [InlineData("hero.new()", "attempt to call field 'new' (a nil value)")]
    [InlineData("Unit.new(Unit)", "no overload of 'new' takes (userdata): expected (), (string [, integer]) or (Unit)")]
    [InlineData("Settings.double(Settings)", "attempt to call field 'double' (a nil value)")]
    [InlineData("local x = #Unit", "attempt to get length of global 'Unit' (a userdata value)")]
    [InlineData("setmetatable(Unit, {})", "bad argument #1 to 'setmetatable' (table expected, got userdata)")]
    [InlineData("rawset(Unit, 'new', print)", "bad argument #1 to 'rawset' (table expected, got userdata)")]
    public void Scripts_cant_change_or_misuse_a_class_object(string code, string expected)
    {
        AssertFails(expected, code);
        AssertGives("nobody", "Unit.new().name");
    }

    [Fact]
    public void An_exception_of_a_static_method_is_a_Lua_error() =>
        Assert.Equal("no luck", Assert.Throws<LuaException>(() => _lua.Run("Unit.fail()")).InnerException?.Message);

    [Fact]
    public void A_class_object_is_one_value_that_names_its_class()
    {
        var binding = _lua.Engine.Binding<Unit.LuaBinding>();
        Assert.Equal(binding.ClassObject, binding.ClassObject);
        Assert.NotEqual(binding.ClassObject, new Lua().Engine.Binding<Unit.LuaBinding>().ClassObject);
        AssertGives("userdata\tclass Unit\tclass Hero", "type(Unit), getmetatable(Unit), getmetatable(Hero)");
    }

    [Fact]
    public void An_enum_is_a_table_of_names_and_values()
    {
        AssertGives("0\t3\t4\t200\tnil\tnil", "Element.none, Element.fire, Element.H2O, Element.dark_matter, Element.secret, Element.water");
        AssertGives("4", "Unit.new():element(Element.H2O)");
        AssertGives("4", "(function() local n = 0 for k, v in pairs(Element) do n = n + 1 end return n end)()");
        _lua.Set("f", Cabinet.Table(_lua.Engine));
        AssertGives("1\ttrue", "f.a, f.high == 2^40");
        Assert.NotSame(ElementLua.CreateTable(_lua.Engine), ElementLua.CreateTable(_lua.Engine));
    }

    [Theory]
    [InlineData("car:get(Wheel).label", "wheel")]
    [InlineData("car:get('Wheel').label", "wheel")]
    [InlineData("car:get(Engine).label", "engine")]
    [InlineData("car:get('Engine').label", "engine")]
    [InlineData("car:get('int')", "42")]
    [InlineData("car:get('int[]')", "nil")]
    [InlineData("car:get('Unit')", "by name Unit")]
    [InlineData("car:get(Wheel) == car:get(Wheel)", "true")]
    [InlineData("car:only(Wheel, 2)", "wheelwheel")]
    [InlineData("Car.pair('string', 'int', 'a', 1)", "String a, Int32 1")]
    [InlineData("Car.pair('int', 'string', 1, 'a')", "Int32 1, String a")]
    [InlineData("car:count('IPart')", "2")]
    [InlineData("Settings.new(3):get('int')", "3")]
    [InlineData("Settings.new(3):get('string', 'x')", "x")]
    public void A_type_argument_picks_the_closed_method(string expression, string expected) => AssertGives(expected, expression);

    [Theory]
    [InlineData("car:get(Unit)", "no overload of 'get' takes (userdata): expected (type Wheel), (type Engine2), (type int), (type int[]) or (string)")]
    [InlineData("car:get(car:get(Wheel))", "no overload of 'get' takes (userdata): expected (type Wheel), (type Engine2), (type int), (type int[]) or (string)")]
    [InlineData("car:only('int', 1)", "bad argument #1 to 'only' (type Wheel expected, got string)")]
    [InlineData("car:only(Engine, 1)", "bad argument #1 to 'only' (type Wheel expected, got userdata)")]
    [InlineData("car:only()", "bad argument #1 to 'only' (type Wheel expected, got no value)")]
    [InlineData("car:only(Wheel, 'x')", "bad argument #2 to 'only' (whole number that fits int expected, got string)")]
    [InlineData("car:count(car)", "bad argument #1 to 'count' (type IPart expected, got userdata)")]
    public void Another_type_argument_is_an_error(string code, string expected) => AssertFails(expected, code);

    [Theory]
    [InlineData("return function() for i = 1, 100 do local x = Unit.max_level + Unit.count end end")]
    [InlineData("return function() for i = 1, 100 do Settings.volume = i end end")]
    [InlineData("return function() for i = 1, 100 do Unit.count_arguments(i, i) end end")]
    [InlineData("local s = Settings.new(3) return function() for i = 1, 100 do s:get('int') s:get('string') end end")]
    [InlineData("return function() for i = 1, 100 do local x = Settings.describe end end")]
    public void Warm_uses_allocate_nothing(string source) => _lua.AssertWarmLoopAllocatesNothing(source);

    // Each object counts, though not for what it holds, and what a script passes to a constructor does.
    [Theory]
    [InlineData("local t = {} for i = 1, 1e6 do t[i] = Unit.new() end")]
    [InlineData("local t = {} for i = 1, 100 do t[i] = Unit.new(('x'):rep(1e6)) end")]
    public void What_scripts_make_counts(string source)
    {
        var lua = new Lua(new LuaEngineOptions { MaxMemory = 8 << 20 });
        Expose(lua);
        Assert.Contains("not enough memory", Assert.Throws<LuaException>(() => lua.Run(source)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_class_object_survives_measuring_and_collections()
    {
        _lua.Engine.MeasureMemory();
        GC.Collect();
        _lua.Run("collectgarbage()");
        AssertGives("nobody\t60", "Unit.new().name, Unit.max_level");
    }
}
