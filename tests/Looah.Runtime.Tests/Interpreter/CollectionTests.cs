namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// A collection asked for by a running script reclaims what the script dropped, including what the interpreter's loop
/// last touched (D-065): the loop leaves the .NET stack before the collection runs.
/// </summary>
[Collection(nameof(ProcessMemory))]
public sealed class CollectionTests
{
    [Theory]
    [InlineData("local function f() keep({}) end f() collect() check()")]
    [InlineData("local function f() local k = {} keep(k) end f() collect() check()")]
    [InlineData("local function f() keep(function() end) end f() collect() check()")]
    [InlineData("local function f() local up = 1 keep(function() return up end) end f() collect() check()")]
    [InlineData("local weak = setmetatable({}, { __mode = 'k' }) local function f() local k = {} keep(k) weak[k] = true end f() collect() check()")]
    [InlineData("local weak = setmetatable({}, { __mode = 'k' }) weak[keep({})] = true collect() check() assert(next(weak) == nil)")]
    [InlineData("local t = {} t[keep({})] = 1 t = nil collect() check()")]
    [InlineData("local t = {} t[keep({})] = 1 t = nil local x = pcall(collect) check()")]
    [InlineData("for i = 1, 3 do keep({}) end return (function() collect() check() end)()")]
    public void A_dropped_object_is_collected_during_the_script(string source)
    {
        var engine = TestLua.Engine();
        WeakReference? target = null;
        var checks = 0;
        engine.Globals[engine.CreateString("keep")] = engine.CreateFunction("keep", (ref LuaCallContext c) =>
        {
            target = new WeakReference(c[0].AsObject());
            return c.Return(c[0]);
        });
        engine.Globals[engine.CreateString("collect")] = engine.CreateFunction("collect", (ref LuaCallContext c) =>
        {
            c.Engine.Collect();
            return 0;
        });
        engine.Globals[engine.CreateString("check")] = engine.CreateFunction("check", (ref LuaCallContext c) =>
        {
            Assert.False(target!.IsAlive);
            checks++;
            return 0;
        });
        engine.RunAll(source);
        Assert.Equal(1, checks);
    }

    [Fact]
    public void A_script_continues_where_it_was_after_the_collection()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("collect")] = engine.CreateFunction("collect", (ref LuaCallContext c) =>
        {
            c.Engine.Collect();
            return c.Return(c[0]);
        });
        Assert.Equal("6\t3", engine.Eval("local s = 0 for i = 1, 3 do s = s + collect(i) end local function t() return collect(3) end return s * 1, t()"));
    }
}
