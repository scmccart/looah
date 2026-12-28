using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>LuaConvert&lt;T&gt; (host-calls "Common .NET types convert", "Hosts can add conversions"; design D5).</summary>
public sealed class ConversionTests
{
    private readonly LuaEngine _engine = new();

    public enum Small : byte { A, B = 200 }

    public enum Signed : sbyte { Low = -100, High = 100 }

    public enum Medium : short { A = -1000 }

    public enum Wide : ushort { A = 60000 }

    public enum Colour { Red, Green, Blue }

    public enum Unsigned : uint { Big = 4_000_000_000 }

    public enum Huge : long { Min = long.MinValue }

    public enum Positive : ulong { A = 1UL << 60 }

    [Flags]
    public enum Access { None = 0, Read = 1, Write = 2 }

    public readonly record struct Point(double X, double Y);

    public sealed class Handle(int id)
    {
        public int Id { get; } = id;
    }

    // A point as a table { x, y }.
    internal readonly struct PointMarshaler: ILuaMarshaler<Point>
    {
        public static string Expected => "a point table";

        public static LuaValue ToLua(LuaEngine engine, Point value)
        {
            var t = engine.CreateTable(0, 2);
            t[engine.CreateString("x")] = value.X;
            t[engine.CreateString("y")] = value.Y;
            return t;
        }

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out Point result)
        {
            var engine = reading.Engine;
            result = default;
            if (!value.TryGetTable(out var t)
                || !t[engine.CreateString("x")].TryGetNumber(out var x)
                || !t[engine.CreateString("y")].TryGetNumber(out var y))
            {
                return false;
            }

            result = new Point(x, y);
            return true;
        }
    }

    // A handle as userdata.
    private readonly struct HandleMarshaler : ILuaMarshaler<Handle>
    {
        public static string Expected => "a handle";

        public static LuaValue ToLua(LuaEngine engine, Handle value) => engine.CreateUserdata(value);

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out Handle result)
        {
            if (value.TryGetUserdata(out var u) && u.Value is Handle h)
            {
                result = h;
                return true;
            }

            result = null!;
            return false;
        }
    }

    private T RoundTrip<T>(T value)
    {
        var lua = LuaConvert<T>.ToLua(_engine, value);
        Assert.True(LuaConvert<T>.TryFromLua(_engine, lua, out var back), $"{typeof(T).Name} {value} didn't convert back from {lua}");
        return back;
    }

    private bool From<T>(LuaValue value, out T result) => LuaConvert<T>.TryFromLua(_engine, value, out result!);

    [Fact]
    public void Every_built_in_type_converts_both_ways()
    {
        Assert.True(RoundTrip(true));
        Assert.False(RoundTrip(false));
        Assert.Equal(1.5, RoundTrip(1.5));
        Assert.Equal(-0.25f, RoundTrip(-0.25f));
        Assert.Equal(sbyte.MinValue, RoundTrip(sbyte.MinValue));
        Assert.Equal(byte.MaxValue, RoundTrip(byte.MaxValue));
        Assert.Equal(short.MinValue, RoundTrip(short.MinValue));
        Assert.Equal(ushort.MaxValue, RoundTrip(ushort.MaxValue));
        Assert.Equal(int.MinValue, RoundTrip(int.MinValue));
        Assert.Equal(int.MaxValue, RoundTrip(int.MaxValue));
        Assert.Equal(uint.MaxValue, RoundTrip(uint.MaxValue));
        Assert.Equal(long.MinValue, RoundTrip(long.MinValue));
        Assert.Equal(1L << 53, RoundTrip(1L << 53));
        Assert.Equal(1UL << 63, RoundTrip(1UL << 63));
        Assert.Equal((nint)(-12345), RoundTrip((nint)(-12345)));
        Assert.Equal((nuint)12345, RoundTrip((nuint)12345));
        Assert.Equal(0.1m, RoundTrip(0.1m));
        Assert.Equal(-12345678901234m, RoundTrip(-12345678901234m));
        Assert.Equal('x', RoundTrip('x'));
        Assert.Equal('€', RoundTrip('€'));
        Assert.Equal("héllo, wörld", RoundTrip("héllo, wörld"));
        Assert.Equal("", RoundTrip(""));
        Assert.Equal(LuaValue.True, RoundTrip(LuaValue.True));
        Assert.True(RoundTrip(LuaValue.Nil).IsNil);

        var s = _engine.CreateString("bytes");
        var t = _engine.CreateTable();
        var f = _engine.CreateFunction("f", static (ref LuaCallContext c) => 0);
        var th = _engine.CreateThread(f);
        var u = new LuaUserdata(new object());
        Assert.Same(s, RoundTrip(s));
        Assert.Same(t, RoundTrip(t));
        Assert.Same(f, RoundTrip(f));
        Assert.Same(th, RoundTrip(th));
        Assert.Same(u, RoundTrip(u));
        Assert.Same(t, RoundTrip<LuaObject>(t));
    }

    [Fact]
    public void Values_have_their_Lua_types()
    {
        Assert.Equal(LuaType.Number, LuaConvert<int>.ToLua(_engine, 3).Type);
        Assert.Equal(3.0, LuaConvert<byte>.ToLua(_engine, 3).AsNumber());
        Assert.Equal(LuaType.Boolean, LuaConvert<bool>.ToLua(_engine, true).Type);
        Assert.Equal("abc", LuaConvert<string>.ToLua(_engine, "abc").AsString().ToString());
        Assert.Equal("é", LuaConvert<char>.ToLua(_engine, 'é').AsString().ToString());
        Assert.Equal(2, LuaConvert<char>.ToLua(_engine, 'é').AsString().Length);
        Assert.Equal(LuaType.Table, LuaConvert<LuaTable>.ToLua(_engine, _engine.CreateTable()).Type);
        Assert.Equal(1.5, LuaConvert<decimal>.ToLua(_engine, 1.5m).AsNumber());
    }

    [Fact]
    public void Null_references_are_nil()
    {
        Assert.True(LuaConvert<string>.ToLua(_engine, null!).IsNil);
        Assert.True(LuaConvert<LuaTable>.ToLua(_engine, null!).IsNil);
        Assert.True(LuaConvert<LuaFunction>.ToLua(_engine, null!).IsNil);
    }

    [Theory]
    [InlineData(2147483647.0, true)]
    [InlineData(-2147483648.0, true)]
    [InlineData(2147483648.0, false)]
    [InlineData(-2147483649.0, false)]
    [InlineData(1.5, false)]
    [InlineData(-0.5, false)]
    [InlineData(1e300, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.NegativeInfinity, false)]
    [InlineData(double.NaN, false)]
    [InlineData(-0.0, true)]
    public void A_number_converts_to_int_only_if_whole_and_in_range(double number, bool converts)
    {
        Assert.Equal(converts, From<int>(number, out var result));
        Assert.Equal(converts ? (int)number : 0, result);
    }

    [Fact]
    public void Every_integer_type_checks_its_range()
    {
        Assert.True(From<sbyte>(-128, out _));
        Assert.False(From<sbyte>(128, out _));
        Assert.True(From<byte>(255, out _));
        Assert.False(From<byte>(256, out _));
        Assert.False(From<byte>(-1, out _));
        Assert.True(From<short>(-32768, out _));
        Assert.False(From<short>(32768, out _));
        Assert.True(From<ushort>(65535, out _));
        Assert.False(From<ushort>(-1, out _));
        Assert.True(From<uint>(4294967295.0, out _));
        Assert.False(From<uint>(4294967296.0, out _));
        Assert.False(From<uint>(-1, out _));
        Assert.True(From<long>(-9223372036854775808.0, out var min));
        Assert.Equal(long.MinValue, min);
        Assert.False(From<long>(9223372036854775808.0, out _)); // long.MaxValue rounds up to 2^63 as a double
        Assert.True(From<ulong>(18446744073709549568.0, out var big)); // the largest double below 2^64
        Assert.Equal(18446744073709549568UL, big);
        Assert.False(From<ulong>(18446744073709551616.0, out _));
        Assert.False(From<ulong>(-1, out _));
        Assert.True(From<nint>(-5, out _));
        Assert.False(From<nint>(0.5, out _));
        Assert.True(From<nuint>(5, out _));
        Assert.False(From<nuint>(-5, out _));
        Assert.False(From<long>(2.5, out _));
    }

    [Fact]
    public void Floats_and_decimals_round_but_stay_in_range()
    {
        Assert.True(From<float>(0.1, out var f));
        Assert.Equal(0.1f, f);
        Assert.False(From<float>(1e300, out _));
        Assert.True(From<float>(double.PositiveInfinity, out var inf));
        Assert.True(float.IsPositiveInfinity(inf));
        Assert.True(From<decimal>(0.1, out var m));
        Assert.Equal(0.1m, m);
        Assert.True(From<decimal>(1L << 60, out var exact));
        Assert.Equal(1L << 60, exact);
        Assert.False(From<decimal>(1e30, out _));
        Assert.False(From<decimal>(double.NaN, out _));
    }

    [Fact]
    public void Nothing_is_coerced()
    {
        Assert.False(From<int>(_engine.CreateString("10"), out _));
        Assert.False(From<double>(_engine.CreateString("1.5"), out _));
        Assert.False(From<string>(10, out _));
        Assert.False(From<bool>(0, out _));
        Assert.False(From<bool>(LuaValue.Nil, out _));
        Assert.False(From<LuaTable>(_engine.CreateString("t"), out _));
        Assert.False(From<LuaString>(_engine.CreateTable(), out _));
        Assert.False(From<LuaFunction>(_engine.CreateTable(), out _));
        Assert.False(From<LuaThread>(_engine.CreateTable(), out _));
        Assert.False(From<LuaUserdata>(_engine.CreateTable(), out _));
        Assert.False(From<LuaObject>(1, out _));
    }

    [Fact]
    public void Chars_are_strings_of_one_character()
    {
        Assert.True(From<char>(_engine.CreateString("é"), out var c));
        Assert.Equal('é', c);
        Assert.False(From<char>(_engine.CreateString(""), out _));
        Assert.False(From<char>(_engine.CreateString("ab"), out _));
        Assert.False(From<char>(_engine.CreateString("😀"), out _)); // two UTF-16 units
        Assert.False(From<char>(65, out _));
    }

    [Fact]
    public void Nil_is_null_for_nullable_types_and_fails_for_the_others()
    {
        Assert.True(From<int?>(LuaValue.Nil, out var i));
        Assert.Null(i);
        Assert.True(From<double?>(LuaValue.Nil, out var d));
        Assert.Null(d);
        Assert.True(From<bool?>(LuaValue.Nil, out var b));
        Assert.Null(b);
        Assert.True(From<char?>(LuaValue.Nil, out var c));
        Assert.Null(c);
        Assert.True(From<Colour?>(LuaValue.Nil, out var e));
        Assert.Null(e);
        Assert.True(From<LuaValue>(LuaValue.Nil, out var v));
        Assert.True(v.IsNil);

        Assert.False(From<int>(LuaValue.Nil, out _));
        Assert.False(From<double>(LuaValue.Nil, out _));
        Assert.False(From<Colour>(LuaValue.Nil, out _));
        Assert.False(From<string>(LuaValue.Nil, out _));
        Assert.False(From<LuaTable>(LuaValue.Nil, out _));
    }

    [Fact]
    public void Nullable_types_convert_their_values_both_ways()
    {
        Assert.True(LuaConvert<int?>.ToLua(_engine, null).IsNil);
        Assert.True(LuaConvert<Colour?>.ToLua(_engine, null).IsNil);
        Assert.True(LuaConvert<bool?>.ToLua(_engine, null).IsNil);
        Assert.Equal(5, RoundTrip<int?>(5));
        Assert.Equal(-2.5, RoundTrip<double?>(-2.5));
        Assert.Equal(true, RoundTrip<bool?>(true));
        Assert.Equal((byte)7, RoundTrip<byte?>(7));
        Assert.Equal(1L << 40, RoundTrip<long?>(1L << 40));
        Assert.Equal(1.5m, RoundTrip<decimal?>(1.5m));
        Assert.Equal('q', RoundTrip<char?>('q'));
        Assert.Equal(Colour.Blue, RoundTrip<Colour?>(Colour.Blue));
        Assert.Equal(Huge.Min, RoundTrip<Huge?>(Huge.Min));
        Assert.Equal(Small.B, RoundTrip<Small?>(Small.B));
        Assert.False(From<int?>(1.5, out _));
        Assert.False(From<int?>(_engine.CreateString("1"), out _));
        Assert.False(From<Small?>(256, out _));
    }

    [Fact]
    public void Enums_convert_as_numbers_of_their_underlying_type()
    {
        Assert.Equal(2.0, LuaConvert<Colour>.ToLua(_engine, Colour.Blue).AsNumber());
        Assert.Equal(200.0, LuaConvert<Small>.ToLua(_engine, Small.B).AsNumber());
        Assert.Equal(-100.0, LuaConvert<Signed>.ToLua(_engine, Signed.Low).AsNumber());
        Assert.Equal(4_000_000_000.0, LuaConvert<Unsigned>.ToLua(_engine, Unsigned.Big).AsNumber());
        Assert.Equal(3.0, LuaConvert<Access>.ToLua(_engine, Access.Read | Access.Write).AsNumber());

        Assert.Equal(Colour.Green, RoundTrip(Colour.Green));
        Assert.Equal(Small.B, RoundTrip(Small.B));
        Assert.Equal(Signed.Low, RoundTrip(Signed.Low));
        Assert.Equal(Medium.A, RoundTrip(Medium.A));
        Assert.Equal(Wide.A, RoundTrip(Wide.A));
        Assert.Equal(Unsigned.Big, RoundTrip(Unsigned.Big));
        Assert.Equal(Huge.Min, RoundTrip(Huge.Min));
        Assert.Equal(Positive.A, RoundTrip(Positive.A));
        Assert.Equal(Access.Read | Access.Write, RoundTrip(Access.Read | Access.Write));

        // Values the enum doesn't name convert, as flags need; values its underlying type can't hold don't.
        Assert.True(From<Colour>(42, out var unnamed));
        Assert.Equal((Colour)42, unnamed);
        Assert.False(From<Small>(256, out _));
        Assert.False(From<Small>(-1, out _));
        Assert.False(From<Signed>(128, out _));
        Assert.False(From<Colour>(1.5, out _));
        Assert.False(From<Colour>(_engine.CreateString("Red"), out _));
    }

    [Fact]
    public void A_type_without_a_conversion_throws_naming_it()
    {
        Assert.False(LuaConvert<Point>.IsSupported(_engine));
        var e = Assert.Throws<InvalidOperationException>(() => LuaConvert<Point>.ToLua(_engine, new Point(1, 2)));
        Assert.Contains(typeof(Point).FullName!, e.Message);
        Assert.Contains("RegisterMarshaler", e.Message);
        Assert.Throws<InvalidOperationException>(() => LuaConvert<Point>.TryFromLua(_engine, 1, out _));
        Assert.Throws<InvalidOperationException>(() => LuaConvert<Handle>.TryFromLua(_engine, 1, out _));
        Assert.Throws<InvalidOperationException>(() => LuaConvert<object>.ToLua(_engine, new object()));
        Assert.Throws<InvalidOperationException>(() => LuaConvert<DateTime>.ToLua(_engine, default));
    }

    [Fact]
    public void A_registered_conversion_is_used_both_ways()
    {
        _engine.RegisterMarshaler<Point, PointMarshaler>();
        _engine.RegisterMarshaler<Handle, HandleMarshaler>();
        Assert.True(LuaConvert<Point>.IsSupported(_engine));
        Assert.Equal(new Point(1, -2), RoundTrip(new Point(1, -2)));
        Assert.Equal(LuaType.Table, LuaConvert<Point>.ToLua(_engine, new Point(3, 4)).Type);
        Assert.False(From<Point>(5, out _));

        var handle = new Handle(7);
        Assert.Same(handle, RoundTrip(handle));
        Assert.True(LuaConvert<Handle>.ToLua(_engine, null!).IsNil);
        Assert.False(From<Handle>(LuaValue.Nil, out _));
    }

    [Fact]
    public void Registrations_belong_to_one_engine()
    {
        _engine.RegisterMarshaler<Point, PointMarshaler>();
        var other = new LuaEngine();
        Assert.True(LuaConvert<Point>.IsSupported(_engine));
        Assert.False(LuaConvert<Point>.IsSupported(other));
        Assert.Throws<InvalidOperationException>(() => LuaConvert<Point>.ToLua(other, default));
    }

    [Fact]
    public void Built_in_types_cannot_be_registered() =>
        Assert.Throws<ArgumentException>(() => _engine.RegisterMarshaler<int, IntMarshaler>());

    [Fact]
    public void Conversions_allocate_nothing_for_values()
    {
        var engine = TestLua.Engine();
        Work(engine);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var total = Work(engine);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(total > 0);

        static double Work(LuaEngine engine)
        {
            var total = 0.0;
            for (var i = 0; i < 1000; i++)
            {
                LuaConvert<int>.TryFromLua(engine, LuaConvert<int>.ToLua(engine, i), out var a);
                LuaConvert<Colour?>.TryFromLua(engine, LuaConvert<Colour?>.ToLua(engine, Colour.Blue), out var b);
                LuaConvert<long?>.TryFromLua(engine, LuaConvert<long?>.ToLua(engine, i), out var c);
                LuaConvert<bool>.TryFromLua(engine, LuaConvert<bool>.ToLua(engine, true), out var d);
                total += a + (int)b!.Value + c!.Value + (d ? 1 : 0);
            }

            return total;
        }
    }

    private readonly struct IntMarshaler : ILuaMarshaler<int>
    {
        public static string Expected => "an int";

        public static LuaValue ToLua(LuaEngine engine, int value) => value;

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out int result)
        {
            result = 0;
            return false;
        }
    }
}
