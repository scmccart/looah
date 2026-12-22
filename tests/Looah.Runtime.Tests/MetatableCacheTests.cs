namespace Looah.Runtime.Tests;

/// <summary>The metamethod cache on tables used as metatables (add-tables design D4, D-023).</summary>
public class MetatableCacheTests
{
    private static LuaValue S(string s) => LuaString.FromString(s);

    public static TheoryData<bool> Shapes => Tables.Shapes;

    [Theory, MemberData(nameof(Shapes))]
    public void A_present_metamethod_is_found(bool shapes)
    {
        var mt = Tables.New(shapes);
        var handler = new LuaTable();
        mt[S("__index")] = handler;
        Assert.Same(handler, mt.GetMetamethod(MetaMethod.Index).AsTable());
        Assert.Same(handler, mt.GetMetamethod(MetaMethod.Index).AsTable());
    }

    [Theory, MemberData(nameof(Shapes))]
    public void An_absent_metamethod_is_nil(bool shapes)
    {
        var mt = Tables.New(shapes);
        Assert.True(mt.GetMetamethod(MetaMethod.Add).IsNil);
        Assert.True(mt.GetMetamethod(MetaMethod.Add).IsNil);
    }

    [Theory, MemberData(nameof(Shapes))]
    public void A_metamethod_added_later_is_seen(bool shapes)
    {
        var mt = Tables.New(shapes);
        Assert.True(mt.GetMetamethod(MetaMethod.Index).IsNil);
        mt[S("__index")] = 1;
        Assert.Equal(1, mt.GetMetamethod(MetaMethod.Index).AsNumber());
    }

    [Theory, MemberData(nameof(Shapes))]
    public void A_replaced_metamethod_is_seen(bool shapes)
    {
        var mt = Tables.New(shapes);
        mt[S("__len")] = 1;
        Assert.Equal(1, mt.GetMetamethod(MetaMethod.Len).AsNumber());
        mt[S("__len")] = 2;
        Assert.Equal(2, mt.GetMetamethod(MetaMethod.Len).AsNumber());
    }

    [Theory, MemberData(nameof(Shapes))]
    public void A_removed_metamethod_is_gone(bool shapes)
    {
        var mt = Tables.New(shapes);
        mt[S("__call")] = 1;
        Assert.False(mt.GetMetamethod(MetaMethod.Call).IsNil);
        mt[S("__call")] = LuaValue.Nil;
        Assert.True(mt.GetMetamethod(MetaMethod.Call).IsNil);
    }

    [Theory, MemberData(nameof(Shapes))]
    public void Any_raw_write_clears_the_cache(bool shapes)
    {
        var mt = Tables.New(shapes);
        Assert.True(mt.GetMetamethod(MetaMethod.NewIndex).IsNil);
        Assert.NotEqual(0u, mt.CachedMetamethods);
        mt[1] = 1;   // unrelated key: still clears, then the lookup repeats
        Assert.Equal(0u, mt.CachedMetamethods);
        Assert.True(mt.GetMetamethod(MetaMethod.Index).IsNil);
        mt[S("x")] = 1;   // a string key, on the shaped path when shapes are on
        Assert.Equal(0u, mt.CachedMetamethods);
        mt[S("__newindex")] = 5;
        Assert.Equal(5, mt.GetMetamethod(MetaMethod.NewIndex).AsNumber());
    }

    [Fact]
    public void Every_event_has_its_name()
    {
        Assert.Equal(MetaCache.Count, MetaCache.Names.Length);
        Assert.Equal("__index", MetaCache.Names[(int)MetaMethod.Index].ToString());
        Assert.Equal("__call", MetaCache.Names[(int)MetaMethod.Call].ToString());
        Assert.Equal("__concat", MetaCache.Names[(int)MetaMethod.Concat].ToString());
    }

    [Fact]
    public void A_table_without_a_metatable_has_none() => Assert.Null(new LuaTable().Metatable);
}
