using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>The lua-values spec, except text, which <see cref="NumberFormatTests"/> and <see cref="ToNumberTests"/> cover.</summary>
public class LuaValueTests
{
    private sealed class NativeFunction : LuaFunction;

    public static TheoryData<string, string> Kinds => new()
    {
        { "nil", "nil" },
        { "boolean", "boolean" },
        { "number", "number" },
        { "string", "string" },
        { "table", "table" },
        { "function", "function" },
        { "thread", "thread" },
        { "userdata", "userdata" },
    };

    private static LuaValue Make(string kind) => kind switch
    {
        "nil" => LuaValue.Nil,
        "boolean" => false,
        "number" => 1.5,
        "string" => LuaString.FromString("s"),
        "table" => new LuaTable(),
        "function" => new NativeFunction(),
        "thread" => new LuaThread(),
        "userdata" => new LuaUserdata(new object()),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Fact]
    public void A_value_is_16_bytes() => Assert.Equal(16, Unsafe.SizeOf<LuaValue>());

    [Theory, MemberData(nameof(Kinds))]
    public void Every_type_reports_its_name(string kind, string name)
    {
        var value = Make(kind);
        Assert.Equal(name, value.TypeName);
        Assert.Equal(name, value.Type.Name());
    }

    [Theory, MemberData(nameof(Kinds))]
    public void A_value_made_from_its_object_has_the_same_type(string kind, string name)
    {
        _ = name;
        var value = Make(kind);
        if (value.AsObject() is { } obj)
        {
            var generic = new LuaValue(obj);
            Assert.Equal(value.Type, generic.Type);
            Assert.True(LuaValue.RawEquals(value, generic));
        }
    }

    [Fact]
    public void The_default_value_is_nil()
    {
        LuaValue value = default;
        Assert.True(value.IsNil);
        Assert.Equal(LuaType.Nil, value.Type);
        Assert.Null(value.AsObject());
        Assert.Equal(LuaValue.Nil, value);
    }

    [Fact]
    public void Null_references_become_nil()
    {
        Assert.True(((LuaValue)(LuaTable?)null).IsNil);
        Assert.True(((LuaValue)(LuaString?)null).IsNil);
        Assert.True(new LuaValue((LuaObject?)null).IsNil);
    }

    [Theory]
    [InlineData(0x8000_0000_0000_0000UL)]   // -0
    [InlineData(0x7FF0_0000_0000_0000UL)]   // +inf
    [InlineData(0xFFF0_0000_0000_0000UL)]   // -inf
    [InlineData(0x0000_0000_0000_0001UL)]   // smallest subnormal
    [InlineData(0x8000_0000_0000_0001UL)]   // its negative
    [InlineData(0x7FEF_FFFF_FFFF_FFFFUL)]   // largest finite
    [InlineData(0xFFEF_FFFF_FFFF_FFFFUL)]
    [InlineData(0x3FF0_0000_0000_0000UL)]   // 1
    public void Every_double_keeps_its_bits(ulong bits)
    {
        var value = new LuaValue(BitConverter.UInt64BitsToDouble(bits));
        Assert.True(value.IsNumber);
        Assert.Equal(LuaType.Number, value.Type);
        Assert.Equal(bits, BitConverter.DoubleToUInt64Bits(value.AsNumber()));
    }

    [Theory]
    [InlineData(0x7FF8_0000_0000_0000UL)]
    [InlineData(0xFFF8_0000_0000_0000UL)]
    [InlineData(0x7FF0_0000_0000_0001UL)]   // signalling
    [InlineData(0xFFF8_0000_0000_0001UL)]   // the nil tag's pattern, as a number
    [InlineData(0xFFF8_0000_0000_0002UL)]
    [InlineData(0xFFF8_0000_0000_0004UL)]   // a reference tag's pattern
    [InlineData(0xFFFF_FFFF_FFFF_FFFFUL)]
    public void Every_NaN_is_a_NaN_and_never_another_type(ulong bits)
    {
        var value = new LuaValue(BitConverter.UInt64BitsToDouble(bits));
        Assert.True(value.IsNumber);
        Assert.Equal(LuaType.Number, value.Type);
        Assert.False(value.IsNil);
        Assert.True(value.IsTruthy);
        Assert.Null(value.AsObject());
        Assert.True(double.IsNaN(value.AsNumber()));
    }

    [Fact]
    public void Numbers_compare_by_value()
    {
        Assert.True(new LuaValue(0.0) == new LuaValue(-0.0));
        Assert.False(new LuaValue(double.NaN) == new LuaValue(double.NaN));
        Assert.True(new LuaValue(double.NaN) != new LuaValue(double.NaN));
        Assert.False(new LuaValue(1) == LuaString.FromString("1"));
        Assert.True(new LuaValue(2.5) == new LuaValue(2.5));
    }

    [Fact]
    public void NaN_equals_itself_only_for_dotnet_equality()
    {
        LuaValue nan = double.NaN;
        Assert.True(nan.Equals(nan));
        Assert.False(LuaValue.RawEquals(nan, nan));
        var set = new HashSet<LuaValue> { nan };
        Assert.Contains(nan, set);
    }

    [Fact]
    public void References_compare_by_identity_and_strings_by_content()
    {
        var t = new LuaTable();
        Assert.True((LuaValue)t == t);
        Assert.False((LuaValue)t == new LuaTable());
        var f = new NativeFunction();
        Assert.False((LuaValue)f == new NativeFunction());
        var payload = new object();
        Assert.False((LuaValue)new LuaUserdata(payload) == new LuaUserdata(payload));
        Assert.True((LuaValue)LuaString.FromString("abc") == LuaString.FromString("abc"));
        Assert.False((LuaValue)LuaString.FromString("abc") == LuaString.FromString("abd"));
    }

    [Fact]
    public void Values_of_different_types_are_never_equal()
    {
        var values = new LuaValue[] { LuaValue.Nil, false, true, 0, 1, LuaString.Empty, new LuaTable(), new NativeFunction(), new LuaThread(), new LuaUserdata(1) };
        for (var i = 0; i < values.Length; i++)
        {
            for (var j = 0; j < values.Length; j++)
            {
                Assert.Equal(i == j, LuaValue.RawEquals(values[i], values[j]));
            }
        }
    }

    [Fact]
    public void Equal_values_have_equal_hashes()
    {
        Assert.Equal(new LuaValue(0.0).GetHashCode(), new LuaValue(-0.0).GetHashCode());
        Assert.Equal(new LuaValue(LuaString.FromString("key")).GetHashCode(), new LuaValue(LuaString.Create("key"u8)).GetHashCode());
        Assert.Equal(new LuaValue(double.NaN).GetHashCode(), new LuaValue(-double.NaN).GetHashCode());
        Assert.Equal(LuaValue.True.GetHashCode(), new LuaValue(true).GetHashCode());
        var t = new LuaTable();
        Assert.Equal(new LuaValue(t).GetHashCode(), new LuaValue((LuaObject)t).GetHashCode());
    }

    [Fact]
    public void Only_nil_and_false_are_false()
    {
        Assert.False(LuaValue.Nil.IsTruthy);
        Assert.False(LuaValue.False.IsTruthy);
        Assert.True(LuaValue.Nil.IsFalsy);
        Assert.True(LuaValue.False.IsFalsy);
        Assert.True(LuaValue.True.IsTruthy);
        Assert.True(new LuaValue(0).IsTruthy);
        Assert.True(new LuaValue(-0.0).IsTruthy);
        Assert.True(new LuaValue(LuaString.Empty).IsTruthy);
        Assert.True(new LuaValue(new LuaTable()).IsTruthy);
    }

    [Fact]
    public void Reading_the_wrong_type_is_host_misuse()
    {
        LuaValue table = new LuaTable();
        Assert.Throws<InvalidOperationException>(() => table.AsNumber());
        Assert.Throws<InvalidOperationException>(() => table.AsString());
        Assert.Throws<InvalidOperationException>(() => LuaValue.Nil.AsTable());
        Assert.Throws<InvalidOperationException>(() => new LuaValue(1).AsBoolean());
        Assert.Throws<InvalidOperationException>(() => LuaValue.True.AsFunction());
        Assert.Throws<InvalidOperationException>(() => LuaValue.True.AsThread());
        Assert.Throws<InvalidOperationException>(() => LuaValue.True.AsUserdata());
        Assert.False(table.TryGetNumber(out _));
        Assert.False(table.TryGetString(out _));
        Assert.True(table.TryGetTable(out var t));
        Assert.Same(table.AsTable(), t);
        Assert.True(LuaValue.False.TryGetBoolean(out var b));
        Assert.False(b);
        Assert.True(new LuaValue(3).TryGetNumber(out var n));
        Assert.Equal(3, n);
    }

    [Fact]
    public void Scalars_read_back()
    {
        Assert.True(LuaValue.True.AsBoolean());
        Assert.False(LuaValue.False.AsBoolean());
        Assert.Equal(-2.5, new LuaValue(-2.5).AsNumber());
        var s = LuaString.FromString("x");
        Assert.Same(s, new LuaValue(s).AsString());
        var u = new LuaUserdata("payload");
        Assert.Equal("payload", new LuaValue(u).AsUserdata().Value);
    }

    [Fact]
    public void Text_follows_tostring()
    {
        Assert.Equal("nil", LuaValue.Nil.ToString());
        Assert.Equal("true", LuaValue.True.ToString());
        Assert.Equal("false", LuaValue.False.ToString());
        Assert.Equal("0.1", new LuaValue(0.1).ToString());
        Assert.Equal("héllo", new LuaValue(LuaString.FromString("héllo")).ToString());
        Assert.StartsWith("table: 0x", new LuaValue(new LuaTable()).ToString());
        Assert.StartsWith("function: 0x", new LuaValue(new NativeFunction()).ToString());
    }
}
