namespace Looah;

/// <summary>
/// C's <c>struct tm</c> as glibc fills it: a broken-down time, with the year counted from 1900 in a C <c>int</c>
/// (add-host-libraries D5).
/// </summary>
internal struct OsDate
{
    /// <summary><c>tm_year</c>: the year minus 1900, which must fit in a C <c>int</c>.</summary>
    public int Year1900;

    /// <summary><c>tm_mon</c>: 0 to 11.</summary>
    public int Month;

    /// <summary><c>tm_mday</c>: 1 to 31.</summary>
    public int Day;

    public int Hour;
    public int Minute;
    public int Second;

    /// <summary><c>tm_wday</c>: 0 is Sunday.</summary>
    public int WeekDay;

    /// <summary><c>tm_yday</c>: 0 to 365.</summary>
    public int YearDay;

    public bool IsDaylight;

    /// <summary><c>tm_gmtoff</c>: seconds east of UTC.</summary>
    public int Offset;

    /// <summary>From <c>gmtime</c>, whose zone is <c>GMT</c>.</summary>
    public bool Universal;

    /// <summary>The full year, as a 64-bit number, which never overflows.</summary>
    public readonly long FullYear => Year1900 + 1900L;
}

/// <summary>
/// The proleptic Gregorian calendar on 64-bit day and second counts, for years past <see cref="DateTime"/>'s range, as
/// glibc's <c>gmtime</c> and <c>mktime</c> handle them.
/// </summary>
internal static class OsCalendar
{
    public const int SecondsPerDay = 86400;

    /// <summary>The seconds in 400 Gregorian years, after which the calendar, and its weekdays, repeat.</summary>
    public const long SecondsPer400Years = 146097L * SecondsPerDay;

    /// <summary>
    /// Beyond this many seconds from 1970 no year fits <c>tm_year</c>: about 68 billion years each way, so every
    /// computation on times inside it stays far from 64-bit overflow.
    /// </summary>
    public const long Limit = 100_000_000_000_000_000L;

    public static long FloorDiv(long a, long b)
    {
        var q = a / b;
        return (a % b != 0 && (a < 0) != (b < 0)) ? q - 1 : q;
    }

    public static long FloorMod(long a, long b) => a - (FloorDiv(a, b) * b);

    /// <summary>Days from 1970-01-01 to the first day of <paramref name="month"/> (1 to 12) of <paramref name="year"/>.</summary>
    public static long DaysFromCivil(long year, int month, int day)
    {
        // Count from 1 March of year 0, so that the leap day ends the counting year.
        if (month <= 2)
        {
            year--;
        }

        var era = FloorDiv(year, 400);
        var yearOfEra = year - (era * 400);
        var shifted = month > 2 ? month - 3 : month + 9;
        var dayOfYear = ((153 * shifted) + 2) / 5 + day - 1;
        var dayOfEra = (yearOfEra * 365) + (yearOfEra / 4) - (yearOfEra / 100) + dayOfYear;
        return (era * 146097) + dayOfEra - 719468;
    }

    /// <summary>The civil date <paramref name="days"/> days after 1970-01-01.</summary>
    public static void CivilFromDays(long days, out long year, out int month, out int day)
    {
        days += 719468;
        var era = FloorDiv(days, 146097);
        var dayOfEra = days - (era * 146097);
        var yearOfEra = (dayOfEra - (dayOfEra / 1460) + (dayOfEra / 36524) - (dayOfEra / 146096)) / 365;
        var dayOfYear = dayOfEra - ((365 * yearOfEra) + (yearOfEra / 4) - (yearOfEra / 100));
        var shifted = ((5 * dayOfYear) + 2) / 153;
        day = (int)(dayOfYear - (((153 * shifted) + 2) / 5) + 1);
        month = (int)(shifted < 10 ? shifted + 3 : shifted - 9);
        year = yearOfEra + (era * 400) + (month <= 2 ? 1 : 0);
    }

    public static bool IsLeap(long year) => FloorMod(year, 4) == 0 && (FloorMod(year, 100) != 0 || FloorMod(year, 400) == 0);

    /// <summary>
    /// The broken-down form of <paramref name="seconds"/> since 1970 in a zone <paramref name="offset"/> seconds east
    /// of UTC; false, as glibc's <c>gmtime</c> fails with <c>EOVERFLOW</c>, if the year doesn't fit <c>tm_year</c>.
    /// </summary>
    public static bool Break(long seconds, int offset, out OsDate date)
    {
        date = default;
        if (seconds is < -Limit or > Limit)
        {
            return false;
        }

        var local = seconds + offset;
        var days = FloorDiv(local, SecondsPerDay);
        var time = (int)(local - (days * SecondsPerDay));
        CivilFromDays(days, out var year, out var month, out var day);
        var year1900 = year - 1900;
        if (year1900 is < int.MinValue or > int.MaxValue)
        {
            return false;
        }

        date.Year1900 = (int)year1900;
        date.Month = month - 1;
        date.Day = day;
        date.Hour = time / 3600;
        date.Minute = time / 60 % 60;
        date.Second = time % 60;

        // 1970-01-01 was a Thursday.
        date.WeekDay = (int)FloorMod(days + 4, 7);
        date.YearDay = (int)(days - DaysFromCivil(year, 1, 1));
        date.Offset = offset;
        return true;
    }

    /// <summary>
    /// The fields of a <c>struct tm</c> as one count of seconds, as if the time were UTC: months past 11 or below 0 move
    /// the year, and every other field adds linearly, as glibc's <c>mktime</c> normalises them. Never overflows: each
    /// field is a C <c>int</c>.
    /// </summary>
    public static long Linear(int year1900, int month, int day, int hour, int minute, int second)
    {
        var year = year1900 + 1900L + FloorDiv(month, 12);
        var days = DaysFromCivil(year, (int)FloorMod(month, 12) + 1, 1) + day - 1;
        return (days * SecondsPerDay) + (hour * 3600L) + (minute * 60L) + second;
    }
}
