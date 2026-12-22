namespace Looah;

/// <summary>
/// <c>os.clock</c>, <c>date</c>, <c>difftime</c>, <c>time</c> and <c>setlocale</c> (§5.8) on the host's clock and its
/// time zone (add-host-libraries D5). Results and messages are PUC-Rio 5.1.5's on glibc: <c>time</c> normalises as
/// glibc's <c>mktime</c> does (<see cref="OsTimeZone"/>), <c>date</c> formats as its <c>strftime</c> in the C locale
/// (<c>OsTimeLibrary.Format.cs</c>). <c>os.clock</c> is the clock's elapsed time since the piece was opened, not the
/// process's CPU time.
/// </summary>
internal sealed partial class OsTimeLibrary : OsPiece
{
    private readonly TimeProvider _clock;

    public OsTimeLibrary(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os)
    {
        // One state per engine, captured by its functions; nothing is static (engine R9).
        var state = new State(engine, _clock);
        void Set(string name, LuaHostFunction body) => os[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("clock", (ref LuaCallContext c) =>
            c.Return((double)(state.Clock.GetTimestamp() - state.Opened) / state.Clock.TimestampFrequency));
        Set("date", (ref LuaCallContext c) => Date(ref c, state));
        Set("difftime", Difftime);
        Set("setlocale", SetLocale);
        Set("time", (ref LuaCallContext c) => Time(ref c, state));
    }

    /// <summary>What one engine's clock functions share.</summary>
    private sealed class State(LuaEngine engine, TimeProvider clock)
    {
        public TimeProvider Clock { get; } = clock;

        public long Opened { get; } = clock.GetTimestamp();

        public OsTimeZone Zone { get; } = new(clock);

        public StringState Text { get; } = new(engine);

        public LuaString[] Fields { get; } =
            [.. new[] { "sec", "min", "hour", "day", "month", "year", "wday", "yday", "isdst" }.Select(engine.CreateString)];

        /// <summary>C's <c>time(NULL)</c>: whole seconds since 1970, rounded down.</summary>
        public long Now() => Clock.GetUtcNow().ToUnixTimeSeconds();
    }

    private const int Sec = 0, Min = 1, Hour = 2, Day = 3, Month = 4, Year = 5, WeekDay = 6, YearDay = 7, IsDst = 8;

    private static int Time(ref LuaCallContext c, State state)
    {
        if (c[0].IsNil)
        {
            return c.Return(state.Now());
        }

        var table = c.CheckTable(0);

        // loslib reads the fields in this order, so the first missing one is the one named.
        var second = Field(ref c, state, table, Sec, 0);
        var minute = Field(ref c, state, table, Min, 0);
        var hour = Field(ref c, state, table, Hour, 12);
        var day = Field(ref c, state, table, Day, -1);
        var month = unchecked(Field(ref c, state, table, Month, -1) - 1);
        var year = unchecked(Field(ref c, state, table, Year, -1) - 1900);
        var dst = c.Index(table, state.Fields[IsDst]);
        var daylight = dst.IsNil ? -1 : dst.IsTruthy ? 1 : 0;
        var t = state.Zone.MakeTime(year, month, day, hour, minute, second, daylight);
        return t is { } seconds ? c.Return(seconds) : c.Return(LuaValue.Nil);
    }

    // loslib's getfield: a number or numeric string, as a C int (lua_tointeger, then int); else the default, or an
    // error where there is none.
    private static int Field(ref LuaCallContext c, State state, LuaTable table, int field, int @default)
    {
        var value = c.Index(table, state.Fields[field]);
        if (value.TryGetNumber(out var number) || (value.TryGetString(out var s) && s.TryParseNumber(out number)))
        {
            return ToCInt(number);
        }

        if (@default < 0)
        {
            c.Error($"field '{state.Fields[field]}' missing in date table");
        }

        return @default;
    }

    // (int)(ptrdiff_t)d on x86-64: NaN, infinities and anything out of 64-bit range become the smallest 64-bit value,
    // whose low 32 bits are 0.
    private static int ToCInt(double d) => unchecked((int)ToTime(d));

    // (time_t)d on x86-64.
    private static long ToTime(double d) =>
        d is >= -9223372036854775808.0 and < 9223372036854775808.0 ? (long)d : long.MinValue;

    private static int Date(ref LuaCallContext c, State state)
    {
        var format = c[0].IsNil ? "%c"u8 : c.CheckString(0).AsSpan();
        var t = c[1].IsNil ? state.Now() : ToTime(c.CheckNumber(1));

        // The format is a C string: it ends at the first zero byte.
        var zero = format.IndexOf((byte)0);
        if (zero >= 0)
        {
            format = format[..zero];
        }

        OsDate date;
        bool converted;
        if (format.Length > 0 && format[0] == '!')
        {
            converted = OsTimeZone.Universal(t, out date);
            format = format[1..];
        }
        else
        {
            converted = state.Zone.Local(t, out date);
        }

        if (!converted)
        {
            return c.Return(LuaValue.Nil);
        }

        if (format.SequenceEqual("*t"u8))
        {
            var table = c.Engine.CreateTable(0, 9);
            var f = state.Fields;
            table[f[Sec]] = date.Second;
            table[f[Min]] = date.Minute;
            table[f[Hour]] = date.Hour;
            table[f[Day]] = date.Day;
            table[f[Month]] = date.Month + 1;
            table[f[Year]] = date.FullYear;
            table[f[WeekDay]] = date.WeekDay + 1;
            table[f[YearDay]] = date.YearDay + 1;
            table[f[IsDst]] = date.IsDaylight;
            return c.Return(table);
        }

        return c.Return(Format(state, format, date));
    }

    private static int Difftime(ref LuaCallContext c)
    {
        // Both arguments go to one C call, which gcc evaluates right to left, so the second is checked first.
        var b = ToTime(c.OptionalNumber(1, 0));
        var a = ToTime(c.CheckNumber(0));
        // Exact where the difference fits 64 bits, as glibc's difftime is; else in doubles.
        var difference = unchecked(a - b);
        return c.Return(((a ^ b) & (a ^ difference)) < 0 ? (double)a - b : difference);
    }

    private static readonly string[] Categories = ["all", "collate", "ctype", "monetary", "numeric", "time"];

    // Only the C locale exists: "C", "POSIX" (glibc's other name for it) and "" (the environment's locale, which is C
    // here) select it, a query returns it, and any other name fails as a locale the C library lacks.
    private static int SetLocale(ref LuaCallContext c)
    {
        var locale = c[0].IsNil ? null : c.CheckString(0);
        if (!c[1].IsNil)
        {
            var category = c.CheckString(1).ToString();
            if (Array.IndexOf(Categories, category) < 0)
            {
                c.ArgumentError(1, $"invalid option '{category}'");
            }
        }

        var accepted = locale is null || locale.Length == 0 || locale.AsSpan().SequenceEqual("C"u8) || locale.AsSpan().SequenceEqual("POSIX"u8);
        return c.Return(accepted ? c.Engine.CreateString("C") : LuaValue.Nil);
    }
}
