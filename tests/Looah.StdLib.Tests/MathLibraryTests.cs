namespace Looah.StdLib.Tests;

/// <summary>The math-library spec's scenarios that the conformance corpus can't show: seeds, engines and saved state.</summary>
public sealed class MathLibraryTests
{
    private static Lua WithMath(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        lua.Engine.Open(LuaLibraries.Math);
        return lua;
    }

    private const string Draw100 = "for _ = 1, 100 do print(string.format('%.17g', math.random())) end";

    [Fact]
    public void Edge_values()
    {
        var output = WithMath().Run("""
            print(math.floor(-0.5), math.ceil(-0.5), math.fmod(-7, 3), math.frexp(8))
            print(math.ldexp(0.5, 4), math.huge)
            """);
        Assert.Equal("-1\t-0\t-1\t0.5\t4\n8\tinf\n", output);
    }

    [Fact]
    public void Host_seed_fixes_the_sequence()
    {
        var a = WithMath(new LuaEngineOptions { RandomSeed = 42 }).Run(Draw100);
        var b = WithMath(new LuaEngineOptions { RandomSeed = 42 }).Run(Draw100);
        Assert.Equal(a, b);
        Assert.Equal(WithMath().Run("math.randomseed(42) " + Draw100), a);
        Assert.NotEqual(WithMath().Run(Draw100), a);
    }

    [Fact]
    public void Default_seed_repeats() => Assert.Equal(WithMath().Run(Draw100), WithMath().Run(Draw100));

    [Fact]
    public void Script_and_host_share_the_engine_generator()
    {
        var lua = WithMath();
        var expected = new LuaRandom(0);
        expected.NextDouble();
        lua.Run("math.random()");
        Assert.Equal(expected.NextDouble(), lua.Engine.Random.NextDouble());
        Assert.Equal(expected.NextDouble(), (double)lua.Engine.Call(lua.Compile("return math.random()")).AsNumber());
    }

    [Fact]
    public void Two_engines_do_not_share_draws()
    {
        var alone = WithMath().Run(Draw100);
        var a = WithMath();
        var b = WithMath();
        var drawOne = a.Compile("print(string.format('%.17g', math.random()))");
        var disturb = b.Compile("math.random() math.randomseed(3) math.random(5)");
        var interleaved = "";
        for (var i = 0; i < 100; i++)
        {
            var before = a.Output.Length;
            a.Engine.Call(drawOne);
            b.Engine.Call(disturb);
            interleaved += a.Output[before..];
        }

        Assert.Equal(alone, interleaved);
    }

    [Fact]
    public void Save_and_restore_around_script_draws()
    {
        var lua = WithMath(new LuaEngineOptions { RandomSeed = 9 });
        var state = new byte[LuaRandom.StateSize];
        lua.Engine.Random.SaveState(state);
        const string Draw10 = "for _ = 1, 10 do print(math.random(1000)) end";
        var first = lua.Run(Draw10);
        lua.Engine.Random.RestoreState(state);
        Assert.Equal(first, lua.Run(Draw10));
    }

    [Theory]
    [InlineData("math.random(3, 1)", "bad argument #2 to 'random' (interval is empty)")]
    [InlineData("math.random(1, 2, 3)", "wrong number of arguments")]
    [InlineData("math.randomseed()", "bad argument #1 to 'randomseed' (number expected, got no value)")]
    [InlineData("math.max()", "bad argument #1 to 'max' (number expected, got no value)")]
    public void Errors(string call, string message)
    {
        var lua = WithMath();
        var e = Assert.Throws<LuaException>(() => lua.Run(call));
        Assert.Equal("test:1: " + message, e.Message);
    }

    [Fact]
    public void In_the_safe_set()
    {
        Assert.Contains(LuaLibraries.Math, LuaLibraries.Safe);
        Assert.Contains(LuaLibraries.Table, LuaLibraries.Safe);
    }
}
