namespace Looah;

// os.date's formats (add-host-libraries D5): loslib 5.1.5 hands strftime one "%x" pair at a time, so each conversion
// stands alone, and glibc's flags and widths never reach a conversion: "%-d" is the bad conversion "%-" then "d". Each
// pair is laid out as glibc 2.43 does in the C locale, then appended to the result, which the engine's string limit
// caps.
internal sealed partial class OsTimeLibrary
{
    // Longer than any one conversion: "%c" of the most negative year is 31 bytes.
    private const int ItemSize = 64;

    private static readonly string[] WeekDays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    private static readonly string[] Months =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static LuaString Format(State state, ReadOnlySpan<byte> format, in OsDate date)
    {
        Span<byte> item = stackalloc byte[ItemSize];
        using var result = state.Text.Begin();
        for (var i = 0; i < format.Length; i++)
        {
            if (format[i] != '%' || i + 1 == format.Length)
            {
                result.Append(format[i]);
                continue;
            }

            var at = 0;
            Convert(state, format[++i], date, item, ref at);
            result.Append(item[..at]);
        }

        return result.ToLuaString();
    }

    private static void Convert(State state, byte conversion, in OsDate d, Span<byte> o, ref int at)
    {
        switch (conversion)
        {
            case (byte)'a':
                Text(o, ref at, WeekDays[d.WeekDay].AsSpan(0, 3));
                break;
            case (byte)'A':
                Text(o, ref at, WeekDays[d.WeekDay]);
                break;
            case (byte)'b' or (byte)'h':
                Text(o, ref at, Months[d.Month].AsSpan(0, 3));
                break;
            case (byte)'B':
                Text(o, ref at, Months[d.Month]);
                break;
            case (byte)'c':
                // The C locale's "%a %b %e %H:%M:%S %Y".
                Convert(state, (byte)'a', d, o, ref at);
                o[at++] = (byte)' ';
                Convert(state, (byte)'b', d, o, ref at);
                o[at++] = (byte)' ';
                Convert(state, (byte)'e', d, o, ref at);
                o[at++] = (byte)' ';
                Convert(state, (byte)'T', d, o, ref at);
                o[at++] = (byte)' ';
                Convert(state, (byte)'Y', d, o, ref at);
                break;
            case (byte)'C':
                // glibc 2.30 and later pad the year-like numbers only when asked to, which loslib's pairs never do.
                Number(o, ref at, OsCalendar.FloorDiv(PrintedYear(d), 100), 0, (byte)'0');
                break;
            case (byte)'d':
                Number(o, ref at, d.Day, 2, (byte)'0');
                break;
            case (byte)'D' or (byte)'x':
                Convert(state, (byte)'m', d, o, ref at);
                o[at++] = (byte)'/';
                Convert(state, (byte)'d', d, o, ref at);
                o[at++] = (byte)'/';
                Convert(state, (byte)'y', d, o, ref at);
                break;
            case (byte)'e':
                Number(o, ref at, d.Day, 2, (byte)' ');
                break;
            case (byte)'F':
                Convert(state, (byte)'Y', d, o, ref at);
                o[at++] = (byte)'-';
                Convert(state, (byte)'m', d, o, ref at);
                o[at++] = (byte)'-';
                Convert(state, (byte)'d', d, o, ref at);
                break;
            case (byte)'g':
                Number(o, ref at, OsCalendar.FloorMod(IsoYear(d, out _), 100), 2, (byte)'0');
                break;
            case (byte)'G':
                Number(o, ref at, IsoYear(d, out _), 0, (byte)'0');
                break;
            case (byte)'H':
                Number(o, ref at, d.Hour, 2, (byte)'0');
                break;
            case (byte)'I':
                Number(o, ref at, Hour12(d), 2, (byte)'0');
                break;
            case (byte)'j':
                Number(o, ref at, d.YearDay + 1, 3, (byte)'0');
                break;
            case (byte)'k':
                Number(o, ref at, d.Hour, 2, (byte)' ');
                break;
            case (byte)'l':
                Number(o, ref at, Hour12(d), 2, (byte)' ');
                break;
            case (byte)'m':
                Number(o, ref at, d.Month + 1, 2, (byte)'0');
                break;
            case (byte)'M':
                Number(o, ref at, d.Minute, 2, (byte)'0');
                break;
            case (byte)'n':
                o[at++] = (byte)'\n';
                break;
            case (byte)'p':
                Text(o, ref at, d.Hour < 12 ? "AM" : "PM");
                break;
            case (byte)'P':
                Text(o, ref at, d.Hour < 12 ? "am" : "pm");
                break;
            case (byte)'r':
                Convert(state, (byte)'I', d, o, ref at);
                o[at++] = (byte)':';
                Convert(state, (byte)'M', d, o, ref at);
                o[at++] = (byte)':';
                Convert(state, (byte)'S', d, o, ref at);
                o[at++] = (byte)' ';
                Convert(state, (byte)'p', d, o, ref at);
                break;
            case (byte)'R':
                Convert(state, (byte)'H', d, o, ref at);
                o[at++] = (byte)':';
                Convert(state, (byte)'M', d, o, ref at);
                break;
            case (byte)'s':
                // glibc's %s reads the fields back as local time with mktime, so "!%s" is off by the zone's standard
                // offset; mktime's failure makes the conversion empty.
                if (state.Zone.MakeTime(d.Year1900, d.Month, d.Day, d.Hour, d.Minute, d.Second, d.IsDaylight ? 1 : 0) is { } seconds)
                {
                    Number(o, ref at, seconds, 0, (byte)'0');
                }

                break;
            case (byte)'S':
                Number(o, ref at, d.Second, 2, (byte)'0');
                break;
            case (byte)'t':
                o[at++] = (byte)'\t';
                break;
            case (byte)'T' or (byte)'X':
                Convert(state, (byte)'H', d, o, ref at);
                o[at++] = (byte)':';
                Convert(state, (byte)'M', d, o, ref at);
                o[at++] = (byte)':';
                Convert(state, (byte)'S', d, o, ref at);
                break;
            case (byte)'u':
                Number(o, ref at, d.WeekDay == 0 ? 7 : d.WeekDay, 1, (byte)'0');
                break;
            case (byte)'U':
                Number(o, ref at, (d.YearDay + 7 - d.WeekDay) / 7, 2, (byte)'0');
                break;
            case (byte)'V':
                IsoYear(d, out var week);
                Number(o, ref at, week, 2, (byte)'0');
                break;
            case (byte)'w':
                Number(o, ref at, d.WeekDay, 1, (byte)'0');
                break;
            case (byte)'W':
                Number(o, ref at, (d.YearDay + 7 - ((d.WeekDay + 6) % 7)) / 7, 2, (byte)'0');
                break;
            case (byte)'y':
                // From tm_year, not the year: they differ only where tm_year + 1900 overflows an int.
                Number(o, ref at, ((d.Year1900 % 100) + 100) % 100, 2, (byte)'0');
                break;
            case (byte)'Y':
                Number(o, ref at, PrintedYear(d), 0, (byte)'0');
                break;
            case (byte)'z':
            {
                var minutes = Math.Abs(d.Offset) / 60;
                o[at++] = d.Offset < 0 ? (byte)'-' : (byte)'+';
                Number(o, ref at, (minutes / 60 * 100) + (minutes % 60), 4, (byte)'0');
                break;
            }

            case (byte)'Z':
            {
                var name = state.Zone.Abbreviation(d);
                if (name.IsEmpty)
                {
                    // A zone without a name: its offset, as tzdata writes numeric names (+03, -0330).
                    var minutes = Math.Abs(d.Offset) / 60;
                    o[at++] = d.Offset < 0 ? (byte)'-' : (byte)'+';
                    Number(o, ref at, minutes / 60, 2, (byte)'0');
                    if (minutes % 60 != 0)
                    {
                        Number(o, ref at, minutes % 60, 2, (byte)'0');
                    }
                }
                else
                {
                    name.CopyTo(o[at..]);
                    at += name.Length;
                }

                break;
            }

            case (byte)'%':
                o[at++] = (byte)'%';
                break;
            case >= (byte)'3' and <= (byte)'9':
                // A width with no conversion after it: glibc pads the bad conversion, "%5", to that width.
                o.Slice(at, conversion - '2').Fill((byte)' ');
                at += conversion - '2';
                goto default;
            default:
                // Anything else, including the flags and modifiers %E and %O, is a bad conversion, copied as it is.
                o[at++] = (byte)'%';
                o[at++] = conversion;
                break;
        }
    }

    // The year as glibc prints it: tm_year + 1900 in a C int, which wraps for the last 1900 years tm_year can hold.
    private static int PrintedYear(in OsDate d) => unchecked(d.Year1900 + 1900);

    private static int Hour12(in OsDate d) => d.Hour % 12 == 0 ? 12 : d.Hour % 12;

    // The ISO 8601 week-based year (as Year wraps it) and the week in it: weeks start on Monday, and week 1 is the one
    // with the year's first Thursday.
    private static int IsoYear(in OsDate d, out int week)
    {
        var isoWeekDay = d.WeekDay == 0 ? 7 : d.WeekDay;
        week = (d.YearDay + 1 - isoWeekDay + 10) / 7;
        var year = d.FullYear;
        var shift = 0;
        if (week < 1)
        {
            shift = -1;
            week = WeeksIn(year - 1);
        }
        else if (week > WeeksIn(year))
        {
            shift = 1;
            week = 1;
        }

        return unchecked(PrintedYear(d) + shift);
    }

    // 53 for a year that starts on a Thursday, or a leap year that starts on a Wednesday; else 52.
    private static int WeeksIn(long year)
    {
        static long DecemberLast(long y) => OsCalendar.FloorMod(y + OsCalendar.FloorDiv(y, 4) - OsCalendar.FloorDiv(y, 100) + OsCalendar.FloorDiv(y, 400), 7);
        return DecemberLast(year) == 4 || DecemberLast(year - 1) == 3 ? 53 : 52;
    }

    private static void Text(Span<byte> o, ref int at, ReadOnlySpan<char> text)
    {
        foreach (var ch in text)
        {
            o[at++] = (byte)ch;
        }
    }

    // The decimal digits of value, padded on the left with pad to width; a minus sign comes before the padding.
    private static void Number(Span<byte> o, ref int at, long value, int width, byte pad)
    {
        Span<byte> digits = stackalloc byte[20];
        var magnitude = value < 0 ? (ulong)-(value + 1) + 1 : (ulong)value;
        var count = 0;
        do
        {
            digits[^++count] = (byte)('0' + (int)(magnitude % 10));
            magnitude /= 10;
        }
        while (magnitude != 0);

        if (value < 0)
        {
            o[at++] = (byte)'-';
        }

        for (var i = count; i < width; i++)
        {
            o[at++] = pad;
        }

        digits[^count..].CopyTo(o[at..]);
        at += count;
    }
}
