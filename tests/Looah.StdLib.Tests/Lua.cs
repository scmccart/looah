using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>Helpers: an engine with the safe libraries whose output is captured, and running chunks on it.</summary>
internal sealed class Lua
{
    private readonly MemoryStream _output = new();

    public Lua(LuaEngineOptions? options = null)
    {
        Engine = new LuaEngine((options ?? new LuaEngineOptions()) with { Output = new ConsoleOutput(_output) });
        Engine.Open(LuaLibraries.Safe);
    }

    public LuaEngine Engine { get; }

    /// <summary>What <c>print</c> has written so far.</summary>
    public string Output => Encoding.UTF8.GetString(_output.ToArray());

    public LuaFunction Compile(string source, string chunkName = "=test") => Engine.Load(source, chunkName) switch
    {
        LuaLoadResult.Loaded loaded => loaded.Function,
        LuaLoadResult.Rejected rejected => throw new InvalidOperationException("compile error: " + rejected.Message),
        _ => throw new InvalidOperationException(),
    };

    /// <summary>Runs a chunk and returns what it printed.</summary>
    public string Run(string source)
    {
        var before = _output.Length;
        Engine.Call(Compile(source));
        return Encoding.UTF8.GetString(_output.ToArray().AsSpan((int)before));
    }
}
