using System.Numerics;
using Looah.Spikes.Interop;
using Looah.Spikes.Samples;
using Looah.Spikes.Samples.HandWritten;

namespace Looah.Spikes.Tests;

/// <summary>The default numeric rules (design D4), shared by every implementation through <see cref="LuaConvert"/>.</summary>
public class NumericRuleTests
{
    private static bool Int32(LuaValue v, out int i)
    {
        var e = default(MarshalError);
        return LuaConvert.TryToInt32(v, out i, ref e);
    }

    private static bool Int64(LuaValue v, out long l)
    {
        var e = default(MarshalError);
        return LuaConvert.TryToInt64(v, out l, ref e);
    }

    [Theory]
    [InlineData(3.0, true)]
    [InlineData(-7.0, true)]
    [InlineData(1.5, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(3e9, false)]
    public void Int32_accepts_only_exact_integers_in_range(double d, bool ok) => Assert.Equal(ok, Int32(d, out _));

    [Fact]
    public void Int64_is_exact_only_up_to_2_pow_53()
    {
        Assert.True(Int64(9007199254740992.0, out var max));
        Assert.Equal(1L << 53, max);
        Assert.False(Int64(9007199254740994.0, out _));
        Assert.Throws<LuaMarshalException>(() => LuaConvert.FromInt64((1L << 53) + 1));
        Assert.Equal(-(1L << 53), LuaConvert.FromInt64(-(1L << 53)).AsNumber);
    }

    [Fact]
    public void Narrow_types_range_check()
    {
        var e = default(MarshalError);
        Assert.True(LuaConvert.TryToByte(255, out _, ref e));
        Assert.False(LuaConvert.TryToByte(256, out _, ref e));
        Assert.False(LuaConvert.TryToInt16(40000, out _, ref e));
    }

    [Fact]
    public void Strings_are_not_coerced_to_numbers()
    {
        var e = default(MarshalError);
        Assert.False(LuaConvert.TryToDouble("10", out _, ref e));
        Assert.Contains("expected number, got string", e.ToString());
    }
}

/// <summary>Precise marshalers (task 3.2/5.1), run against every implementation.</summary>
public abstract class MarshalerTests
{
    protected abstract Codec<Transaction> Codec { get; }

    public static Transaction Sample() => new()
    {
        Amount = 12345.6789m,
        Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
        At = new DateTime(2026, 12, 20, 10, 30, 0, DateTimeKind.Utc),
        AccountId = long.MaxValue,
        Sequence = 1L << 52,
        Quantity = 3,
        Rarity = Rarity.Epic,
        Position = new Vector3(1, 2.5f, -3),
    };

    [Fact]
    public void Round_trips_exactly()
    {
        var back = Codec.RoundTrip(Sample());
        var s = Sample();
        Assert.Equal(s.Amount, back.Amount);
        Assert.Equal(s.Id, back.Id);
        Assert.Equal(s.At, back.At);
        Assert.Equal(DateTimeKind.Utc, back.At.Kind);
        Assert.Equal(s.AccountId, back.AccountId);
        Assert.Equal(s.Sequence, back.Sequence);
        Assert.Equal(s.Rarity, back.Rarity);
        Assert.Equal(s.Position, back.Position);
    }

    [Fact]
    public void Writes_the_documented_Lua_forms()
    {
        Assert.True(Codec.To(Sample()).TryGetTable(out var t));
        Assert.Equal("12345.6789", t["Amount"].ToString());
        Assert.Equal("0f8fad5b-d9cb-469f-a165-70867728950e", t["Id"].ToString());
        Assert.Equal("2026-12-20T10:30:00.0000000Z", t["At"].ToString());
        Assert.Equal("9223372036854775807", t["AccountId"].ToString());
        Assert.Equal("Epic", t["Rarity"].ToString());
        Assert.True(t["Position"].TryGetTable(out var pos));
        Assert.Equal(2.5, pos["y"].AsNumber);
    }

    [Fact]
    public void Long_beyond_2_pow_53_is_refused_as_a_number()
    {
        var s = Sample();
        s.Sequence = (1L << 53) + 1;
        Assert.ThrowsAny<Exception>(() => Codec.To(s));
        Assert.Equal("Sequence", Codec.Fail(Lua.Table(("Sequence", 18014398509481984.0 * 2))).Path);
    }

    [Theory]
    [InlineData("Quantity", 1.5)]
    [InlineData("Rarity", "Legendary")]
    [InlineData("Id", "not-a-guid")]
    [InlineData("At", "yesterday")]
    [InlineData("Amount", true)]
    [InlineData("AccountId", "12x")]
    public void Rejects_bad_values_at_their_key(string key, object bad)
    {
        LuaValue v = bad switch
        {
            double d => d,
            string s => s,
            bool b => b,
            _ => throw new ArgumentException(nameof(bad)),
        };
        Assert.Equal(key, Codec.Fail(Lua.Table((key, v))).Path);
    }

    [Fact]
    public void Decimal_also_accepts_a_finite_number()
    {
        Assert.Equal(2.5m, Codec.Read(Lua.Table(("Amount", 2.5))).Amount);
    }

    [Fact]
    public void Vector_errors_name_the_component()
    {
        Assert.Equal("Position.z", Codec.Fail(Lua.Table(("Position", Lua.Table(("x", 1), ("y", 2))))).Path);
    }
}

public sealed class HandWrittenMarshalerTests : MarshalerTests
{
    protected override Codec<Transaction> Codec => new(HandTransaction.ToLua, HandTransaction.TryFromLua);
}

public sealed class GeneratedMarshalerTests : MarshalerTests
{
    protected override Codec<Transaction> Codec => Codecs.Generated<Transaction>();
}

public sealed class ReflectionMarshalerTests : MarshalerTests
{
    protected override Codec<Transaction> Codec => Codecs.Reflection<Transaction>();
}
