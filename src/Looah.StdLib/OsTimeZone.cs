using System.Globalization;
using System.Text;

namespace Looah;

/// <summary>
/// glibc's <c>localtime</c> and <c>mktime</c> over the clock's <see cref="TimeZoneInfo"/>, for one engine
/// (add-host-libraries D5). It holds the one piece of state glibc's <c>mktime</c> keeps: the offset its last call
/// used, which decides how an ambiguous local time without <c>isdst</c> resolves.
/// </summary>
internal sealed class OsTimeZone(TimeProvider clock)
{
    // TimeZoneInfo works only inside DateTime's range: 0001-01-01 to 9999-12-31, kept two days from each end so that
    // any offset stays inside. Times outside are moved by whole 400-year cycles, over which the calendar and its
    // weekdays repeat, so the zone's first or last rule extends as glibc extends a zone file's.
    private const long First = -62135596800L + (2 * OsCalendar.SecondsPerDay);
    private const long Last = 253402300799L - (2 * OsCalendar.SecondsPerDay);

    // glibc's search for a neighbouring time with the isdst asked for: steps of a week less an hour, up to about
    // eight and a half years each way.
    private const int Stride = 601200;
    private const int SearchBound = (536454000 / 2) + Stride;

    private long _lastOffset;
    private TimeZoneInfo? _namedZone;
    private byte[]? _standardName;
    private byte[]? _daylightName;

    public TimeZoneInfo Zone => clock.LocalTimeZone;

    /// <summary>The zone's offset east of UTC, in whole seconds, and whether it is daylight time, at <paramref name="seconds"/>.</summary>
    public void Probe(TimeZoneInfo zone, long seconds, out int offset, out bool daylight)
    {
        if (seconds < First)
        {
            seconds += ((First - seconds + OsCalendar.SecondsPer400Years - 1) / OsCalendar.SecondsPer400Years) * OsCalendar.SecondsPer400Years;
        }
        else if (seconds > Last)
        {
            seconds -= ((seconds - Last + OsCalendar.SecondsPer400Years - 1) / OsCalendar.SecondsPer400Years) * OsCalendar.SecondsPer400Years;
        }

        var instant = DateTimeOffset.FromUnixTimeSeconds(seconds);
        offset = (int)(zone.GetUtcOffset(instant).Ticks / TimeSpan.TicksPerSecond);
        daylight = zone.IsDaylightSavingTime(instant);
    }

    /// <summary>C's <c>localtime</c>: false if the year doesn't fit.</summary>
    public bool Local(long seconds, out OsDate date)
    {
        if (seconds is < -OsCalendar.Limit or > OsCalendar.Limit)
        {
            date = default;
            return false;
        }

        Probe(Zone, seconds, out var offset, out var daylight);
        if (!OsCalendar.Break(seconds, offset, out date))
        {
            return false;
        }

        date.IsDaylight = daylight;
        return true;
    }

    /// <summary>C's <c>gmtime</c>: false if the year doesn't fit.</summary>
    public static bool Universal(long seconds, out OsDate date)
    {
        if (!OsCalendar.Break(seconds, 0, out date))
        {
            return false;
        }

        date.Universal = true;
        return true;
    }

    /// <summary>
    /// C's <c>mktime</c> as glibc's behaves: the fields normalised, read as local time in the zone, with
    /// <paramref name="daylight"/> (-1 unknown, 0 standard, 1 daylight) choosing between the two readings of an hour
    /// the clocks repeat, and the offset of the nearest time with that <c>isdst</c> used when it isn't the zone's
    /// offset then. Null where glibc returns -1: a year that doesn't fit, and the time -1 itself.
    /// </summary>
    public long? MakeTime(int year1900, int month, int day, int hour, int minute, int second, int daylight)
    {
        var zone = Zone;
        var wall = OsCalendar.Linear(year1900, month, day, hour, minute, second);

        // Find t whose local time is wall: start where the last call's offset puts it, and follow the zone's offset
        // until it agrees with itself. In a repeated hour both readings agree, so the start decides, as in glibc.
        var t = wall - _lastOffset;
        var previous = long.MinValue;
        var found = false;
        for (var probe = 0; probe < 6; probe++)
        {
            Probe(zone, t, out var offset, out _);
            var next = wall - offset;
            if (next == t)
            {
                found = true;
                break;
            }

            if (next == previous)
            {
                // Oscillating between two times: wall is in a gap the clocks skip. Take the one whose isdst differs
                // from the one asked for; without one, the one in daylight time; else the later.
                t = InGap(zone, t, next, daylight);
                found = true;
                daylight = -1;
                break;
            }

            previous = t;
            t = next;
        }

        if (!found)
        {
            return null;
        }

        if (daylight >= 0)
        {
            Probe(zone, t, out _, out var isDaylight);
            if (isDaylight != (daylight > 0))
            {
                t = WithDaylight(zone, wall, t, daylight > 0);
            }
        }

        if (!Local(t, out _) || t == -1)
        {
            return null;
        }

        _lastOffset = wall - t;
        return t;
    }

    private long InGap(TimeZoneInfo zone, long a, long b, int daylight)
    {
        Probe(zone, a, out _, out var aDaylight);
        Probe(zone, b, out _, out var bDaylight);
        if (aDaylight != bDaylight)
        {
            var wantDaylight = daylight < 0 || daylight == 0;
            return aDaylight == wantDaylight ? a : b;
        }

        return Math.Max(a, b);
    }

    // The isdst asked for isn't the zone's at t: read wall with the offset of the nearest time that has it, searching
    // earlier then later at each distance; without one, daylight time is taken to be an hour ahead.
    private long WithDaylight(TimeZoneInfo zone, long wall, long t, bool daylight)
    {
        if (zone.SupportsDaylightSavingTime)
        {
            for (long delta = Stride; delta < SearchBound; delta += Stride)
            {
                for (var direction = -1; direction <= 1; direction += 2)
                {
                    Probe(zone, t + (direction * delta), out var offset, out var isDaylight);
                    if (isDaylight == daylight && Local(wall - offset, out _))
                    {
                        return wall - offset;
                    }
                }
            }
        }

        return t + (daylight ? -3600 : 3600);
    }

    /// <summary>
    /// <c>%Z</c>: <c>GMT</c> for <c>gmtime</c>, else the zone's abbreviation. <see cref="TimeZoneInfo"/> holds no
    /// abbreviations, only names, so a name without spaces (a custom zone's, or .NET's without ICU) is used as it is;
    /// a UTC zone is <c>UTC</c>; a name of words gives its initials (<c>Eastern Daylight Time</c> is <c>EDT</c>); and
    /// anything else the offset, as tzdata writes numeric abbreviations (<c>+03</c>, <c>-0330</c>).
    /// </summary>
    public ReadOnlySpan<byte> Abbreviation(in OsDate date)
    {
        if (date.Universal)
        {
            return "GMT"u8;
        }

        var zone = Zone;
        if (!ReferenceEquals(zone, _namedZone))
        {
            _namedZone = zone;
            _standardName = null;
            _daylightName = null;
        }

        ref var cached = ref (date.IsDaylight ? ref _daylightName : ref _standardName);
        if (cached is not null)
        {
            return cached;
        }

        var name = Abbreviate(zone, date.IsDaylight, out var numeric);
        if (!numeric)
        {
            cached = name;
            return name;
        }

        // The offset varies with the date, as tzdata's numeric names do, so it isn't cached.
        var minutes = Math.Abs(date.Offset) / 60;
        return Encoding.ASCII.GetBytes(minutes % 60 == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{(date.Offset < 0 ? '-' : '+')}{minutes / 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{(date.Offset < 0 ? '-' : '+')}{minutes / 60:00}{minutes % 60:00}"));
    }

    private static byte[] Abbreviate(TimeZoneInfo zone, bool daylight, out bool numeric)
    {
        numeric = false;
        var name = daylight ? zone.DaylightName : zone.StandardName;
        if (name.Length is > 0 and <= 10 && !name.Any(char.IsWhiteSpace) && name.All(char.IsAscii))
        {
            return Encoding.ASCII.GetBytes(name);
        }

        if (zone.BaseUtcOffset == TimeSpan.Zero && !zone.SupportsDaylightSavingTime)
        {
            return "UTC"u8.ToArray();
        }

        var initials = new StringBuilder();
        foreach (var word in name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!char.IsAsciiLetterUpper(word[0]) || !word.All(char.IsAsciiLetter))
            {
                initials.Clear();
                break;
            }

            initials.Append(word[0]);
        }

        if (initials.Length >= 2)
        {
            return Encoding.ASCII.GetBytes(initials.ToString());
        }

        numeric = true;
        return [];
    }
}
