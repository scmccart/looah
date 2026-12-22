namespace Looah.StdLib.Tests;

/// <summary>
/// Each item of manual §5.4.1, matched as PUC-Rio 5.1.5 matches it (add-string-library task 3.1). The expected
/// values are what <c>lua5.1</c> printed for each expression, recorded with its results joined by tabs (testing R1).
/// </summary>
public sealed class PatternTests
{
    [Theory]
    [InlineData("string.find(\"hello\", \"l\")", "3\t3")]
    [InlineData("string.match(\"hello\", \".\")", "h")]
    [InlineData("string.match(\"a%b\", \"%%\")", "%")]
    [InlineData("string.match(\"x.y\", \"%.\")", ".")]
    [InlineData("string.match(\" 1a!\", \"%a\")", "a")]
    [InlineData("string.match(\"a\\1b\", \"%c\")", "\u0001")]
    [InlineData("string.match(\"ab12\", \"%d+\")", "12")]
    [InlineData("string.match(\"ABcd\", \"%l+\")", "cd")]
    [InlineData("string.match(\"ab!?\", \"%p+\")", "!?")]
    [InlineData("string.match(\"a \\t\\nb\", \"%s+\")", " \t\n")]
    [InlineData("string.match(\"abCD\", \"%u+\")", "CD")]
    [InlineData("string.match(\"_ab1_\", \"%w+\")", "ab1")]
    [InlineData("string.match(\"xyFe0\", \"%x+\")", "Fe0")]
    [InlineData("#string.match(\"a\\0b\", \"%z\")", "1")]
    [InlineData("string.match(\"123abc\", \"%D+\")", "abc")]
    [InlineData("string.match(\"ABcd\", \"%U+\")", "cd")]
    [InlineData("string.match(\"\\200a\", \"%a\")", "a")]
    [InlineData("string.match(\"hello\", \"[lo]+\")", "llo")]
    [InlineData("string.match(\"hello\", \"[^he]+\")", "llo")]
    [InlineData("string.match(\"c-a\", \"[a-c]+\")", "c")]
    [InlineData("string.match(\"a]b\", \"[]]\")", "]")]
    [InlineData("string.match(\"a-b\", \"[%-]\")", "-")]
    [InlineData("string.match(\"1a2\", \"[%a]\")", "a")]
    [InlineData("string.match(\"aaab\", \"a*\")", "aaa")]
    [InlineData("string.match(\"aaab\", \"a+\")", "aaa")]
    [InlineData("string.match(\"aaab\", \"a-b\")", "aaab")]
    [InlineData("string.match(\"ab\", \"a?b\")", "ab")]
    [InlineData("string.match(\"b\", \"a?b\")", "b")]
    [InlineData("string.find(\"hello\", \"^h\")", "1\t1")]
    [InlineData("string.find(\"hello\", \"^e\")", "nil")]
    [InlineData("string.find(\"hello\", \"o$\")", "5\t5")]
    [InlineData("string.find(\"a$\", \"$\", 1, true)", "2\t2")]
    [InlineData("string.match(\"key=val\", \"(%w+)=(%w+)\")", "key\tval")]
    [InlineData("string.match(\"hello\", \"()ll()\")", "3\t5")]
    [InlineData("string.match(\"hello\", \"(h(e))\")", "he\te")]
    [InlineData("string.match(\"abab\", \"(ab)%1\")", "ab")]
    [InlineData("string.match(\"abac\", \"(ab)%1\")", "nil")]
    [InlineData("string.gsub(\"f(a(b)c)d\", \"%b()\", \"[]\")", "f[]d\t1")]
    [InlineData("string.gsub(\"THE (quick) fox\", \"%f[%a]%a+\", \"W\")", "W (W) W\t3")]
    [InlineData("string.gsub(\"abc\", \"\", \"-\")", "-a-b-c-\t4")]
    [InlineData("string.gsub(\"hello world\", \"%w+\", \"%0 %0\", 1)", "hello hello world\t1")]
    [InlineData("string.gsub(\"hello world\", \"(o)\", {o = \"0\"})", "hell0 w0rld\t2")]
    [InlineData("string.gsub(\"abc\", \"%w\", function(c) return c:upper() .. \".\" end)", "A.B.C.\t3")]
    [InlineData("string.gsub(\"abc\", \"%w\", function() end)", "abc\t3")]
    [InlineData("pcall(string.gsub, \"abc\", \"%w\", function() return {} end)", "false\tinvalid replacement value (a table)")]
    [InlineData("pcall(string.find, \"a\", \"[a\")", "false\tmalformed pattern (missing ']')")]
    [InlineData("pcall(string.gsub, \"abc\", \"%w\", \"%2\")", "false\tinvalid capture index")]
    [InlineData("pcall(string.find, \"a\", string.rep(\"(\", 40) .. \"a\" .. string.rep(\")\", 40))", "false\ttoo many captures")]
    [InlineData("pcall(string.find, \"a\", \"%\")", "false\tmalformed pattern (ends with '%')")]
    [InlineData("pcall(string.find, \"a\", \"%f\")", "false\tmissing '[' after '%f' in pattern")]
    [InlineData("pcall(string.find, \"a\", \"%b\")", "false\tunbalanced pattern")]
    [InlineData("pcall(string.match, \"a\", \")a\")", "false\tinvalid pattern capture")]
    [InlineData("pcall(string.match, \"a\", \"(a\")", "false\tunfinished capture")]
    public void Matches_as_PUC_Rio(string expression, string expected)
    {
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.String);
        Assert.Equal(expected + "\n", lua.Run("print(" + expression + ")"));
    }

    [Fact]
    public void Gfind_is_gmatch()
    {
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.String);
        Assert.Equal("true\ta\tb\n", lua.Run("local it = string.gfind('a b', '%a') print(string.gfind == string.gmatch, it(), it())"));
    }

    [Fact]
    public void Gmatch_treats_an_anchor_as_a_character()
    {
        // PUC-Rio 5.1.5 prints "^a" twice.
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.String);
        Assert.Equal("^a\n^a\n", lua.Run("for m in string.gmatch('^a^a', '^a') do print(m) end"));
    }
}
