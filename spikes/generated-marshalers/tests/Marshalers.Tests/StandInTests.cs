using Looah.Spikes.Interop;

namespace Looah.Spikes.Tests;

/// <summary>Task 2.1/2.2: the stand-in substrate behaves like Lua where the marshalers depend on it.</summary>
public class StandInTests
{
    [Fact]
    public void Values_compare_and_hash_as_table_keys()
    {
        Assert.Equal(LuaValue.FromNumber(1), LuaValue.FromNumber(1.0));
        Assert.Equal(LuaValue.FromNumber(0.0).GetHashCode(), LuaValue.FromNumber(-0.0).GetHashCode());
        Assert.Equal(LuaValue.FromString("k"), LuaValue.FromString(new string(['k'])));
        Assert.NotEqual(LuaValue.FromNumber(1), LuaValue.FromString("1"));
        Assert.NotEqual(LuaValue.FromBool(false), LuaValue.Nil);
        var t = new LuaTable();
        t["k"] = 1;
        Assert.Equal(1, t.Get(new string(['k'])).AsNumber);
    }

    [Fact]
    public void Sequential_integer_keys_go_to_the_array_part()
    {
        var t = new LuaTable();
        t.Set(1, 10);
        t.Set(2, 20);
        t["x"] = 1;
        t.Set(LuaValue.FromNumber(3), 30);
        Assert.Equal(3, t.Length);
        Assert.Equal(1, t.HashCount);
        Assert.Equal(30, t[3].AsNumber);
    }

    [Fact]
    public void Nil_and_NaN_keys_are_errors()
    {
        var t = new LuaTable();
        Assert.Throws<LuaRuntimeException>(() => t.Set(LuaValue.Nil, 1));
        Assert.Throws<LuaRuntimeException>(() => t.Set(LuaValue.FromNumber(double.NaN), 1));
    }

    [Fact]
    public void MarshalError_formats_the_key_path_outermost_first()
    {
        var e = default(MarshalError);
        Assert.False(e.Fail("expected number, got string") || e.AtKey("count") || e.AtIndex(3) || e.AtKey("items"));
        Assert.Equal("items[3].count", e.Path);
        Assert.Equal("items[3].count: expected number, got string", e.ToString());
    }
}
