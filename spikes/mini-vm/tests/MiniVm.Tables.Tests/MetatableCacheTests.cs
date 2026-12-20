namespace MiniVm.Tables.Tests;

/// <summary>Design D3: the metamethod cache must never be observable.</summary>
public class MetatableCacheTests
{
    public static TheoryData<TableLayout, bool> Cases()
    {
        var d = new TheoryData<TableLayout, bool>();
        foreach (var l in Support.Layouts)
        {
            d.Add(l, true);
            d.Add(l, false);
        }

        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Adding_index_after_a_cached_miss_is_observed(TableLayout layout, bool cache)
    {
        Ops.MetaCacheEnabled = cache;
        try
        {
            var output = Support.Run(layout, """
                local mt = {}
                local obj = setmetatable({}, mt)
                for i = 1, 3 do print(obj.foo) end
                mt.__index = {foo = 1}
                print(obj.foo)
                rawset(mt, "__index", {foo = 2})
                print(obj.foo)
                mt.__index = nil
                print(obj.foo)
                """);
            Assert.Equal("nil\nnil\nnil\n1\n2\nnil\n", output);
        }
        finally
        {
            Ops.MetaCacheEnabled = true;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Metatable_script_gives_the_same_output_with_and_without_the_cache(TableLayout layout, bool cache)
    {
        Ops.MetaCacheEnabled = cache;
        try
        {
            Assert.Equal(Support.Expected("tables", "metatables"), Support.Run(layout, Support.Read("tables", "metatables")));
        }
        finally
        {
            Ops.MetaCacheEnabled = true;
        }
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Writing_a_metatable_from_the_host_clears_its_cache(TableLayout layout)
    {
        var e = new LuaEngine(Variant.SwitchPacked, layout: layout);
        e.Run("mt = {} obj = setmetatable({}, mt) function probe() return obj.foo end");
        var probe = (LuaFunction)e.Globals["probe"].Ref!;
        Assert.True(e.Call(probe).IsNil);
        var mt = (LuaTable)e.Globals["mt"].Ref!;
        var index = e.NewTable();
        index["foo"] = 42;
        mt["__index"] = index;
        Assert.Equal(42.0, e.Call(probe).Number);
    }
}
