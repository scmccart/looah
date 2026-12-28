namespace Looah.Runtime.Tests.Interpreter;

internal static partial class TestLua
{
    /// <summary>Runs a chunk that should fail, and returns the error message.</summary>
    public static string Fail(this LuaEngine engine, string source, string chunkName = "=test")
    {
        var e = Assert.Throws<LuaException>(() => engine.RunAll(source, chunkName));
        return e.Message;
    }
}
