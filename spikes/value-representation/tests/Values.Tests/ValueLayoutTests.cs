using System.Runtime.CompilerServices;

namespace Looah.Spikes.Values.Tests;

/// <summary>The same checks for every layout; each layout gets a concrete subclass below.</summary>
public abstract class ValueLayoutTests<T>
    where T : struct, IValueOps<T>
{
    [Fact]
    public void Default_is_nil()
    {
        Assert.Equal(LuaType.Nil, T.TypeOf(default));
        Assert.True(default(T).Equals(T.Nil));
        Assert.False(T.IsTruthy(default));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.5)]
    [InlineData(-1e300)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(1023.0)]
    [InlineData(1024.0)]
    [InlineData(-129.0)]
    public void Numbers_round_trip(double d)
    {
        var v = T.FromNumber(d);
        Assert.True(T.IsNumber(v));
        Assert.Equal(LuaType.Number, T.TypeOf(v));
        Assert.Equal(BitConverter.DoubleToInt64Bits(d), BitConverter.DoubleToInt64Bits(T.AsNumber(v)));
        Assert.True(T.IsTruthy(v)); // 0 is truthy in Lua
        Assert.Null(T.AsRef(v));
    }

    [Fact]
    public void Negative_zero_keeps_its_sign()
    {
        var v = T.FromNumber(-0.0);
        Assert.True(T.IsNumber(v));
        Assert.True(double.IsNegative(T.AsNumber(v)));
    }

    [Fact]
    public void NaN_is_a_number_and_never_equal_to_itself()
    {
        var v = T.FromNumber(double.NaN);
        Assert.True(T.IsNumber(v));
        Assert.True(double.IsNaN(T.AsNumber(v)));
        Assert.False(v.Equals(v));
    }

    [Fact]
    public void Booleans()
    {
        Assert.Equal(LuaType.Boolean, T.TypeOf(T.FromBool(true)));
        Assert.Equal(LuaType.Boolean, T.TypeOf(T.FromBool(false)));
        Assert.True(T.IsTruthy(T.FromBool(true)));
        Assert.False(T.IsTruthy(T.FromBool(false)));
        Assert.False(T.IsNumber(T.FromBool(true)));
        Assert.True(T.FromBool(true).Equals(T.FromBool(true)));
        Assert.False(T.FromBool(true).Equals(T.FromBool(false)));
    }

    [Fact]
    public void References_keep_identity_and_type()
    {
        var table = new SpikeTable();
        var fn = new SpikeFunction();
        var ud = new SpikeUserdata();
        Assert.Equal(LuaType.String, T.TypeOf(T.FromRef("s")));
        Assert.Equal(LuaType.Table, T.TypeOf(T.FromRef(table)));
        Assert.Equal(LuaType.Function, T.TypeOf(T.FromRef(fn)));
        Assert.Equal(LuaType.Userdata, T.TypeOf(T.FromRef(ud)));
        Assert.Same(table, T.AsRef(T.FromRef(table)));
        Assert.True(T.IsTruthy(T.FromRef(table)));
        Assert.False(T.IsNumber(T.FromRef(table)));
        Assert.True(T.FromRef(table).Equals(T.FromRef(table)));
        Assert.False(T.FromRef(table).Equals(T.FromRef(new SpikeTable())));
    }

    [Fact]
    public void Strings_compare_by_content()
    {
        var a = T.FromRef(new string('x', 3));
        var b = T.FromRef(new string('x', 3));
        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Equality_and_hashing_as_table_keys()
    {
        Assert.True(T.FromNumber(0.0).Equals(T.FromNumber(-0.0)));
        Assert.Equal(T.FromNumber(0.0).GetHashCode(), T.FromNumber(-0.0).GetHashCode());
        Assert.False(T.FromNumber(1).Equals(T.FromRef("1")));
        Assert.False(T.FromNumber(1).Equals(T.FromBool(true)));
        Assert.False(T.Nil.Equals(T.FromBool(false)));

        var dict = new Dictionary<T, int> { [T.FromNumber(1)] = 1, [T.FromRef("k")] = 2, [T.FromBool(true)] = 3 };
        Assert.Equal(1, dict[T.FromNumber(1.0)]);
        Assert.Equal(2, dict[T.FromRef("k")]);
        Assert.Equal(3, dict[T.FromBool(true)]);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    [InlineData(0x7FF8_0000_0000_0001L)] // bit pattern of a NaN when read as a double
    public void Integer_subtype_fits_for_5_4_readiness(long l)
    {
        var v = T.FromInt64(l);
        Assert.True(T.IsInt64(v));
        Assert.Equal(LuaType.Integer, T.TypeOf(v));
        Assert.Equal(l, T.AsInt64(v));
        Assert.True(v.Equals(T.FromInt64(l)));
        Assert.False(v.Equals(T.FromInt64(l ^ 1)));
    }

    [Fact]
    public void Workloads_agree_across_layouts()
    {
        Assert.Equal(Ops<ValueA>.Synthetic(20_000, 42), Ops<T>.Synthetic(20_000, 42));
        Assert.Equal(Ops<ValueA>.Arith(Ops<ValueA>.Numbers(64, 1), 3), Ops<T>.Arith(Ops<T>.Numbers(64, 1), 3));
        Assert.Equal(Ops<ValueA>.Dispatch(Ops<ValueA>.Mixed(500, 2)), Ops<T>.Dispatch(Ops<T>.Mixed(500, 2)));
        Assert.Equal(Ops<ValueA>.Truthy(Ops<ValueA>.Mixed(500, 3)), Ops<T>.Truthy(Ops<T>.Mixed(500, 3)));
        var (ta, ka) = Ops<ValueA>.HashSetup(500, 4);
        var (tt, kt) = Ops<T>.HashSetup(500, 4);
        Assert.Equal(Ops<ValueA>.Hashing(ta, ka), Ops<T>.Hashing(tt, kt));
    }
}

public sealed class LayoutATests : ValueLayoutTests<ValueA>
{
    [Fact]
    public void Size() => Assert.Equal(16, Unsafe.SizeOf<ValueA>());
}

public sealed class LayoutBTests : ValueLayoutTests<ValueB>
{
    [Fact]
    public void Size() => Assert.Equal(24, Unsafe.SizeOf<ValueB>());
}

public sealed class LayoutCTests : ValueLayoutTests<ValueC>
{
    [Fact]
    public void Size() => Assert.Equal(16, Unsafe.SizeOf<ValueC>());
}

public sealed class LayoutDTests : ValueLayoutTests<ValueD>
{
    [Fact]
    public void Size() => Assert.Equal(8, Unsafe.SizeOf<ValueD>());
}
