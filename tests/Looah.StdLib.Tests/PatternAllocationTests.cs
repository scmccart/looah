namespace Looah.StdLib.Tests;

/// <summary>
/// Plain <c>find</c>, and <c>find</c> and <c>match</c> without captures, allocate nothing on a warm engine beyond their
/// results, which here are numbers or strings of 40 bytes or less from the cache (add-string-library "Common string
/// calls allocate nothing", engine R5, testing R5). Each chunk returns the loop to measure.
/// </summary>
public sealed class PatternAllocationTests
{
    [Theory]
    [InlineData("plain find", "local s = ('abc '):rep(50) .. 'needle' return function() for i = 1, 100 do string.find(s, 'needle') end end")]
    [InlineData("plain find flag", "local s = ('a.c '):rep(50) return function() for i = 1, 100 do string.find(s, 'c .', 1, true) end end")]
    [InlineData("plain find miss", "local s = ('abc '):rep(50) return function() for i = 1, 100 do string.find(s, 'xyz') end end")]
    [InlineData("find", "local s = ('abc '):rep(50) .. 'key=42' return function() for i = 1, 100 do string.find(s, '%a+=%d+') end end")]
    [InlineData("find backtracking", "local s = ('abc '):rep(50) return function() for i = 1, 100 do string.find(s, 'a.-c%s*$') string.find(s, '^a?b?c+[^x]') end end")]
    [InlineData("find init", "local s = 'hello world' return function() for i = 1, 100 do string.find(s, 'o', 6) string.find(s, '%f[%w]%w+', -5) end end")]
    [InlineData("match", "local s = ('abc '):rep(50) .. 'key=42' return function() for i = 1, 100 do string.match(s, '%a+=%d+') end end")]
    [InlineData("match method", "local s = 'x = 10' return function() for i = 1, 100 do s:match('%d+') s:match('%b==') end end")]
    [InlineData("match miss", "local s = ('abc '):rep(50) return function() for i = 1, 100 do string.match(s, '%d') end end")]
    public void Allocates_nothing_when_warm(string name, string source)
    {
        _ = name;
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.String);
        var loop = lua.Engine.Call(lua.Compile(source));
        lua.Engine.Call(loop);
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
