namespace MiniVm.Tests;

public class ConformanceTests
{
    public static TheoryData<Variant, string> Cases()
    {
        var d = new TheoryData<Variant, string>();
        foreach (var v in Enum.GetValues<Variant>())
            foreach (var name in Corpus.Conformance())
                d.Add(v, (string)name.Data);
        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Corpus_output_matches_expected(Variant variant, string name) =>
        Assert.Equal(Corpus.Expected(name), Corpus.Run(variant, Corpus.Read("conformance", name)));

    public static TheoryData<Variant> Variants() => new(Enum.GetValues<Variant>());

    [Theory]
    [MemberData(nameof(Variants))]
    public void Host_can_call_a_Lua_function_repeatedly(Variant variant)
    {
        var e = new LuaEngine(variant);
        e.Run("function add(a, b) return a + b end");
        var add = (LuaFunction)e.Globals["add"].Ref!;
        for (var i = 0; i < 100; i++) Assert.Equal(i + 1.0, e.Call(add, i, 1).Number);
    }

    [Theory]
    [MemberData(nameof(Variants))]
    public void Runtime_errors_surface_as_LuaException(Variant variant)
    {
        var e = new LuaEngine(variant);
        Assert.Contains("attempt to call a nil value", Assert.Throws<LuaException>(() => e.Run("undefinedFn()")).Message);
        Assert.Contains("arithmetic on a table", Assert.Throws<LuaException>(() => e.Run("local x = {} + 1")).Message);
        Assert.Contains("compare number with string", Assert.Throws<LuaException>(() => e.Run("local x = 1 < 'a'")).Message);
        // The engine stays usable after an error.
        Assert.Equal(3.0, e.Run("return 1 + 2").Number);
    }
}
