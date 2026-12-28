using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>Helpers: an engine with the safe libraries whose output is captured, and running chunks on it.</summary>
internal sealed class Lua
{
    private readonly MemoryStream _output = new();

    public Lua(LuaEngineOptions? options = null)
    {
        Engine = new LuaEngine(TestTier.With(options) with { Output = new LuaStreamOutput(_output) });
        Engine.Open(LuaLibraries.Safe);
    }

    public LuaEngine Engine { get; }

    /// <summary>Sets a global variable.</summary>
    public void Set(string name, LuaValue value) => Engine.Globals[Engine.CreateString(name)] = value;

    /// <summary>What <c>print</c> has written so far.</summary>
    public string Output => Encoding.UTF8.GetString(_output.ToArray());

    public LuaFunction Compile(string source, string chunkName = "=test") => Engine.Load(source, chunkName) switch
    {
        LuaLoadResult.Loaded loaded => loaded.Function,
        LuaLoadResult.Rejected rejected => throw new InvalidOperationException("compile error: " + rejected.Message),
        _ => throw new InvalidOperationException(),
    };

    /// <summary>
    /// Runs a chunk that returns a loop, so its setup isn't counted, and asserts that the loop's third call allocates
    /// nothing (testing R5).
    /// </summary>
    public void AssertWarmLoopAllocatesNothing(string source)
    {
        var loop = Engine.Call(Compile(source));
        for (var i = 0; i < 4; i++)
        {
            Engine.Call(loop);   // until a compiler has compiled it (TestTier)
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>Runs a chunk and returns what it printed.</summary>
    public string Run(string source)
    {
        var before = _output.Length;
        Engine.Call(Compile(source));
        return Encoding.UTF8.GetString(_output.ToArray().AsSpan((int)before));
    }

    /// <summary>Asserts what an expression, or several, prints as.</summary>
    public void AssertGives(string expected, string expression) => Assert.Equal(expected + "\n", Run($"print({expression})"));

    /// <summary>Asserts the error of a line of code, without its position.</summary>
    public void AssertFails(string expected, string code) =>
        Assert.Equal("test:1: " + expected + "\n", Run($"print(select(2, pcall(function() {code} end)))"));
}
