namespace Looah.StdLib.Tests;

/// <summary>
/// Every <c>math</c> function, and <c>random</c> in each form, allocates nothing on a warm engine
/// (add-table-and-math-libraries "Math calls allocate nothing", D8, engine R5, testing R5). Each chunk returns the loop
/// to measure, which makes 10,000 calls.
/// </summary>
public sealed class MathAllocationTests
{
    [Theory]
    [InlineData("abs", "math.abs(-x)")]
    [InlineData("acos", "math.acos(x / 1e4)")]
    [InlineData("asin", "math.asin(x / 1e4)")]
    [InlineData("atan", "math.atan(x)")]
    [InlineData("atan2", "math.atan2(x, 3)")]
    [InlineData("ceil", "math.ceil(x + 0.5)")]
    [InlineData("cos", "math.cos(x)")]
    [InlineData("cosh", "math.cosh(x / 1e3)")]
    [InlineData("deg", "math.deg(x)")]
    [InlineData("exp", "math.exp(x / 1e3)")]
    [InlineData("floor", "math.floor(x + 0.5)")]
    [InlineData("fmod", "math.fmod(x, 7)")]
    [InlineData("mod", "math.mod(x, 7)")]
    [InlineData("frexp", "math.frexp(x)")]
    [InlineData("ldexp", "math.ldexp(x, 3)")]
    [InlineData("log", "math.log(x)")]
    [InlineData("log10", "math.log10(x)")]
    [InlineData("max", "math.max(x, 5, -x, 2)")]
    [InlineData("min", "math.min(x, 5, -x, 2)")]
    [InlineData("modf", "math.modf(x + 0.25)")]
    [InlineData("pow", "math.pow(x, 0.5)")]
    [InlineData("rad", "math.rad(x)")]
    [InlineData("sin", "math.sin(x)")]
    [InlineData("sinh", "math.sinh(x / 1e3)")]
    [InlineData("sqrt", "math.sqrt(x)")]
    [InlineData("tan", "math.tan(x)")]
    [InlineData("tanh", "math.tanh(x)")]
    [InlineData("numeric string", "math.floor('2.5')")]
    [InlineData("random", "math.random()")]
    [InlineData("random(m)", "math.random(x)")]
    [InlineData("random(m, n)", "math.random(-x, x)")]
    [InlineData("randomseed", "math.randomseed(x)")]
    public void Allocates_nothing_when_warm(string name, string call)
    {
        _ = name;
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Math);
        var loop = lua.Engine.Call(lua.Compile($"return function() for x = 1, 10000 do {call} end end"));
        lua.Engine.Call(loop);
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
