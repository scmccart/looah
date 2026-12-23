namespace Looah.StdLib.Tests;

/// <summary>The string library's install, its metatable and its limits (add-string-library D2, D3, D9).</summary>
public sealed class StringLibraryTests
{
    private static Lua WithString(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        lua.Engine.Open(LuaLibraries.String);
        return lua;
    }

    [Fact]
    public void The_string_library_installs_with_its_metatable()
    {
        var lua = WithString();
        Assert.Equal("table\ttrue\txxx\tABC\n", lua.Run("print(type(string), getmetatable('').__index == string, ('x'):rep(3), ('abc'):upper())"));
    }

    [Fact]
    public void Each_engine_gets_its_own_string_table_and_metatable()
    {
        var first = WithString();
        var second = WithString();
        first.Run("string.rep = nil; getmetatable('').__index = { upper = function() return 'changed' end }");
        Assert.Equal("changed\n", first.Run("print(('a'):upper())"));
        Assert.Equal("aa\tA\n", second.Run("print(string.rep('a', 2), ('a'):upper())"));
    }

    [Fact]
    public void Opening_it_again_replaces_the_table_and_the_metatable()
    {
        var lua = WithString();
        lua.Run("string = nil; getmetatable('').__index = {}");
        lua.Engine.Open(LuaLibraries.String);
        Assert.Equal("true\tAB\n", lua.Run("print(getmetatable('').__index == string, ('ab'):upper())"));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void A_non_positive_pattern_budget_is_host_misuse(long steps)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuaEngine(new LuaEngineOptions { MaxPatternSteps = steps }));
    }

    [Fact]
    public void Rep_past_the_string_limit_fails_before_building_anything()
    {
        var lua = WithString();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("false\tstring length overflow\n", lua.Run("print(pcall(string.rep, 'x', 1e10))"));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1 << 20);
        Assert.Equal("false\tstring length overflow\n", lua.Run("print(pcall(string.rep, 'abcd', 2^30))"));
    }

    [Theory]
    [InlineData("rep", "local s = ('x'):rep(1024)")]
    [InlineData("reverse", "local s = src:reverse()")]
    [InlineData("upper", "local s = src:upper()")]
    [InlineData("char", "local s = string.char(unpack(codes))")]
    [InlineData("gsub", "local s = src:gsub('(a)a', '%1b')")]
    public void A_long_result_is_built_once(string name, string body)
    {
        // The result is built in the scratch buffer and copied once into the string (D4, D5): about 1 KB, not 2.
        _ = name;
        var lua = WithString();
        var loop = lua.Engine.Call(lua.Compile($$"""
            local src = ('a'):rep(1024) local codes = {} for i = 1, 200 do codes[i] = 97 end
            return function() {{body}} end
            """));
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 1, 1500);
    }

    [Fact]
    public void Rep_wraps_a_count_past_int_as_PUC_Rio_does()
    {
        // luaL_checkint keeps the low 32 bits: 2^31 is negative, so the result is empty (D3, checked against 5.1.5).
        Assert.Equal("0\n", WithString().Run("print(#string.rep('x', 2^31))"));
    }

    [Fact]
    public void Rep_counts_the_separators_against_the_limit_before_building()
    {
        // n copies and n - 1 separators (add-luajit-extensions D4): 10 + 9 * 10 = 100 bytes, the limit.
        var lua = WithString(new LuaEngineOptions { MaxStringLength = 100 });
        Assert.Equal("100\t100\tfalse\tfalse\tstring length overflow\n", lua.Run(
            "print(#string.rep('x', 10, '0123456789'), #string.rep('', 101, 'z'), pcall(string.rep, 'x', 11, '0123456789'), pcall(string.rep, '', 102, 'z'))"));

        var big = WithString();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("false\tstring length overflow\n", big.Run("print(pcall(string.rep, '', 2^30, 'ab'))"));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1 << 20);
    }

    [Fact]
    public void A_smaller_limit_applies_to_results()
    {
        var lua = WithString(new LuaEngineOptions { MaxStringLength = 1000 });
        Assert.Equal("1000\tfalse\tstring length overflow\n", lua.Run("print(#string.rep('x', 1000), pcall(string.rep, 'x', 1001))"));
    }
}
