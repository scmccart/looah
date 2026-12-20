namespace MiniVm.Interop.Tests;

internal static class Lua
{
    public static LuaEngine New(StringWriter? output = null) => new(Variant.Resumable, output);

    public static LuaFunction Fn(this LuaEngine e, string name) => (LuaFunction)e.Globals[name].Ref!;

    /// <summary>Runs <paramref name="source"/> and returns what it printed.</summary>
    public static string Output(string source, Action<LuaEngine>? setup = null)
    {
        var sw = new StringWriter();
        var e = New(sw);
        setup?.Invoke(e);
        e.Run(source);
        return sw.ToString().ReplaceLineEndings("\n");
    }
}
