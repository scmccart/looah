namespace Looah.StdLib.Tests;

/// <summary>
/// The table library as a host opens it (add-table-and-math-libraries task 1.2), and what the conformance scripts
/// can't show: yields refused inside callbacks (D3) and the capped <c>concat</c> (D4). The corpus
/// (<c>tests/conformance/table</c>) covers the functions as PUC-Rio runs them.
/// </summary>
public sealed class TableLibraryTests
{
    private const string Boundary = "attempt to yield across a .NET call boundary";

    private static Lua WithTable(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        lua.Engine.Open(LuaLibraries.Table);
        return lua;
    }

    [Fact]
    public void The_table_library_installs_on_its_own()
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Table);
        var table = engine.Globals[engine.CreateString("table")].AsTable();
        Assert.Single(engine.Globals);
        string[] names = ["concat", "foreach", "foreachi", "getn", "insert", "maxn", "remove", "setn", "sort"];
        Assert.Equal(names, table.Select(entry => entry.Key.AsString().ToString()).Order(StringComparer.Ordinal));
        Assert.All(table, entry => Assert.True(entry.Value.IsFunction));

        var t = engine.CreateTable();
        engine.Call(table[engine.CreateString("insert")], t, engine.CreateString("x"));
        Assert.Equal(1, engine.Call(table[engine.CreateString("getn")], t).AsNumber());
    }

    [Fact]
    public void A_second_engine_gets_its_own_table()
    {
        var first = WithTable();
        var second = WithTable();
        first.Run("table.insert = nil table.extra = 1");
        Assert.Equal("function\tnil\n", second.Run("print(type(table.insert), table.extra)"));
        Assert.NotSame(
            first.Engine.Globals[first.Engine.CreateString("table")].AsTable(),
            second.Engine.Globals[second.Engine.CreateString("table")].AsTable());
    }

    [Fact]
    public void Reopening_the_library_restores_it()
    {
        var lua = WithTable();
        lua.Run("table.sort = nil");
        lua.Engine.Open(LuaLibraries.Table);
        Assert.Equal("1 2 3\n", lua.Run("local t = {3, 1, 2} table.sort(t) print(table.concat(t, ' '))"));
    }

    [Theory]
    [InlineData("table.sort({3, 1, 2}, function(a, b) coroutine.yield() return a < b end)")]
    [InlineData("table.foreach({1}, function() coroutine.yield() end)")]
    [InlineData("table.foreachi({1}, function() coroutine.yield() end)")]
    public void A_yield_inside_a_callback_is_refused_and_pcall_catches_it(string call)
    {
        var lua = WithTable();
        Assert.Equal($"false\t{Boundary}\ntrue\tafter\n", lua.Run($$"""
            local co = coroutine.create(function()
              print(pcall(function() {{call}} end))
              return "after"
            end)
            print(coroutine.resume(co))
            """));
    }

    [Fact]
    public void A_yield_inside_an_lt_metamethod_during_sort_is_refused()
    {
        var lua = WithTable();
        Assert.Equal($"false\t{Boundary}\n", lua.Run("""
            local mt = {__lt = function(a, b) coroutine.yield() return a.v < b.v end}
            local co = coroutine.wrap(function()
              return pcall(table.sort, {setmetatable({v = 2}, mt), setmetatable({v = 1}, mt)})
            end)
            print(co())
            """));
    }

    [Fact]
    public void A_huge_join_is_refused_before_it_is_built_and_the_engine_stays_usable()
    {
        var lua = WithTable(new LuaEngineOptions { MaxStringLength = 256 * 1024 * 1024 });
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("false\tstring length overflow\n", lua.Run("""
            local big = string.rep("x", 1024 * 1024)
            local t = {}
            for i = 1, 10000 do t[i] = big end
            print(pcall(table.concat, t))
            """));
        // The 1 MB string and the table, not the 10 GB result.
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024 * 1024);
        Assert.Equal("a,b\n", lua.Run("print(table.concat({'a', 'b'}, ','))"));
    }

    [Fact]
    public void A_join_just_within_the_limit_is_built()
    {
        var lua = WithTable(new LuaEngineOptions { MaxStringLength = 1000 });
        Assert.Equal("1000\nfalse\tstring length overflow\n", lua.Run("""
            local t = {}
            for i = 1, 100 do t[i] = "123456789" end
            t[101] = ""
            print(#table.concat(t, ","))
            t[102] = ""
            print(pcall(table.concat, t, ","))
            """));
    }

    [Fact]
    public void Insert_past_the_border_moves_nothing()
    {
        Assert.Equal("9\t3\n", WithTable().Run("local t = {5, 3, 1} table.insert(t, 10, 9) print(t[10], #t)"));
    }

    // PUC-Rio shifts one key at a time from 0 down to -2^31 + 1: two billion steps in one call, which a host can't
    // interrupt. looah moves only the keys present, with the same result as lua5.1 gives at -100 (the corpus checks
    // small positions). A regression shows as a test taking tens of seconds.
    [Fact]
    public void Insert_at_a_hugely_negative_position_costs_the_tables_size()
    {
        Assert.Equal(
            "7\tnil\ty\tnil\tnil\t5\t3\n",
            WithTable().Run("local t = {5, 3, [-2] = 'y'} table.insert(t, -2^31, 7) print(t[-2^31], t[-2], t[-1], t[0], t[1], t[2], t[3])"));
    }
}
