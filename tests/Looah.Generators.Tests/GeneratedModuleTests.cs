using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts against the modules of ModuleSamples.cs (generated-modules, D-094).</summary>
public sealed class GeneratedModuleTests : IDisposable
{
    private readonly GameModule _game = new("Oz");
    private readonly Lua _lua = new();

    public GeneratedModuleTests() => _lua.Engine.Open(_game, new FloatMath(), new Shortcuts());

    // GameModule.Saved is static, and other tests of this class must not see this one's handlers.
    public void Dispose() => _lua.Engine.Dispose();

    private void AssertGives(string expected, string expression) => _lua.AssertGives(expected, expression);

    private void AssertFails(string expected, string code) => _lua.AssertFails(expected, code);

    [Fact]
    public void Methods_are_functions_of_the_module_object()
    {
        AssertGives("orc\tnil", "game.spawn('orc', 3).name, game.hidden");
        _lua.Run("game.spawn('elf')");
        Assert.Equal(["orc 3", "elf 1"], _game.Log);
        AssertGives("5\t6\ttrue\t12", "game.add(2, 3), game.sum(1, 2, 3), game.try_parse('12')");
        AssertGives("4", "game.count(1, 2)");
    }

    [Fact]
    public void Overloads_mix_static_ones_and_others()
    {
        AssertGives("number 1\tOz: 1", "game.say(1), game.say('1')");
        AssertGives("Int32\tString", "game.kind('int'), game.kind('string')");
        AssertFails("no overload of 'say' takes (boolean): expected (integer) or (string)", "game.say(true)");
    }

    [Fact]
    public void Constants_are_values()
    {
        AssertGives("8\tOz\t2\traid", "game.max_players, game.world, #game.modes, game.modes[2]");
        AssertGives("1.0", "version");
    }

    [Fact]
    public void The_host_adds_what_is_not_generated() => AssertGives("userdata\t8", "type(game.Beacon), game.installed");

    [Fact]
    public void The_functions_of_a_class_of_others()
    {
        AssertGives("0\t3\t2\t1.5", "float_math.log(1), float_math.log(8, 2), float_math.root(4), float_math.half(3)");
        AssertGives("true\tnil", "math.abs(float_math.pi - math.pi) < 1e-6, float_math.sin");
    }

    [Fact]
    public void Global_modules_have_no_table() => AssertGives("HI\tnil", "shout('hi'), shortcuts");

    [Fact]
    public void Callbacks_and_events()
    {
        _lua.Run("function f(kind) print('spawned', kind) end game.add_spawned(f) game.spawn('orc') game.each(function(x) print(x) end)");
        Assert.Equal("spawned\torc\norc 1\n", _lua.Output);
        _lua.Run("game.remove_spawned(f)");
        Assert.Equal(0, _game.SpawnedHandlers);

        // Scripts have no object for the module, so there is no sender.
        _lua.Run("game.add_spawned(f) game.add_saved(function(...) print(select('#', ...), (...)) end)");
        GameModule.Save(_game);
        Assert.EndsWith("\n1\tnil\n", _lua.Output, StringComparison.Ordinal);
        _lua.Engine.Dispose();
        Assert.Equal(0, _game.SpawnedHandlers);
    }

    [Theory]
    [InlineData("game.spawn({})", "bad argument #1 to 'spawn' (string expected, got table)")]
    [InlineData("game.spawn()", "bad argument #1 to 'spawn' (string expected, got no value)")]
    [InlineData("game.spawn('a', 1.5)", "bad argument #2 to 'spawn' (whole number that fits int expected, got number)")]
    public void Errors_name_the_function(string code, string expected) => AssertFails(expected, code);

    [Fact]
    public void Exceptions_reach_the_host() =>
        Assert.IsType<InvalidOperationException>(Assert.Throws<LuaException>(() => _lua.Run("game.fail()")).InnerException);

    [Fact]
    public void Two_engines_share_one_module()
    {
        var other = new Lua();
        other.Engine.Open(_game);
        other.Run("game.max_players = 1 b = game.spawn('orc') game.add_spawned(function(kind) print('other', kind) end)");
        AssertGives("8\telf", "game.max_players, game.spawn('elf').name");
        Assert.Equal("other\telf\n", other.Output);
        other.Engine.Dispose();
        Assert.Equal(0, _game.SpawnedHandlers);
    }

    [Fact]
    public void Opened_again_it_is_as_new()
    {
        _lua.Run("old = game game.add = nil game.extra = 1");
        _lua.Engine.Open(_game);
        AssertGives("false\t3\tnil", "old == game, game.add(1, 2), game.extra");
    }

    [Fact]
    public void Names_are_the_librarys()
    {
        Assert.Equal("game", _game.Name);
        Assert.Equal("float_math", new FloatMath().Name);
        Assert.Equal("shortcuts", new Shortcuts().Name);
    }

    [Theory]
    [InlineData("local add = game.add return function() local n = 0 for i = 1, 1000 do n = add(n, i) end end")]
    [InlineData("return function() for i = 1, 1000 do game.scale(i) game.sum(i, 2, 3) end end")]
    public void Warm_calls_allocate_nothing(string source) => _lua.AssertWarmLoopAllocatesNothing(source);
}
