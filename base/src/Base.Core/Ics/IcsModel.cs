using System.Globalization;

namespace Base.Core.Ics;

/// <summary>How a time of a calendar file is written: a date without a time, a time in UTC, a wall-clock time of a named zone, or a wall-clock time without a zone ("floating").</summary>
public enum IcsTimeKind { Date, Utc, Zoned, Floating }

/// <summary>
/// One time of a calendar file: the wall-clock time <see cref="Local"/> in <see cref="Zone"/>. A date and a floating time take the zone the reader's caller named. A zone name the reader does not know gives that zone too, with
/// <see cref="ZoneUnknown"/> set.
/// </summary>
public sealed record IcsTime
{
    private IcsTime(DateTime local, TimeZoneInfo zone, IcsTimeKind kind, bool unknown)
    {
        Local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        Zone = zone;
        Kind = kind;
        ZoneUnknown = unknown;
    }

    /// <summary>The wall-clock time; midnight for a date.</summary>
    public DateTime Local { get; }
    public TimeZoneInfo Zone { get; }
    public IcsTimeKind Kind { get; }
    /// <summary>The file named a zone nobody knows: <see cref="Zone"/> is the caller's fallback.</summary>
    public bool ZoneUnknown { get; }

    public static IcsTime Date(DateOnly day, TimeZoneInfo zone) => new(day.ToDateTime(TimeOnly.MinValue), zone, IcsTimeKind.Date, false);
    public static IcsTime Utc(DateTimeOffset instant) => new(instant.UtcDateTime, TimeZoneInfo.Utc, IcsTimeKind.Utc, false);
    /// <summary>A wall-clock time of a zone; UTC as the zone gives a time of the kind <see cref="IcsTimeKind.Utc"/>.</summary>
    public static IcsTime Zoned(DateTime local, TimeZoneInfo zone) => new(local, zone, zone.Equals(TimeZoneInfo.Utc) ? IcsTimeKind.Utc : IcsTimeKind.Zoned, false);
    public static IcsTime Floating(DateTime local, TimeZoneInfo zone) => new(local, zone, IcsTimeKind.Floating, false);
    internal static IcsTime Unknown(DateTime local, TimeZoneInfo fallback) => new(local, fallback, IcsTimeKind.Zoned, true);

    /// <summary>
    /// The instant, in UTC (RFC 5545 3.3.5): a time that does not exist in the night of the change to summer time moves forward by the change, a time that exists twice is the first of the two. A time at the very edge of what .NET can hold is clamped.
    /// </summary>
    public DateTimeOffset ToInstant()
    {
        var local = Local;
        if (local.Year <= 1) return new DateTimeOffset(local, TimeSpan.Zero);
        if (local.Year >= 9999) return new DateTimeOffset(local, TimeSpan.Zero);
        TimeSpan offset;
        if (Zone.IsInvalidTime(local)) offset = Zone.GetUtcOffset(local.AddDays(-1));          // the offset before the gap: the instant lands after it
        else if (Zone.IsAmbiguousTime(local)) offset = Zone.GetAmbiguousTimeOffsets(local).Max();
        else offset = Zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}

public enum IcsFrequency { Secondly, Minutely, Hourly, Daily, Weekly, Monthly, Yearly }

/// <summary>A day of a rule's BYDAY: the weekday and, for "the second" or "the last", the ordinal (0: every one).</summary>
public readonly record struct IcsWeekday(int Ordinal, DayOfWeek Day);

/// <summary>A repeat rule (RRULE): the text and its parts. It is only read and checked here; no dates are worked out from it.</summary>
public sealed class IcsRule
{
    public const int MaxLength = 1000;
    private const int MaxListItems = 400;
    private static readonly string[] DayCodes = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];          // index = (int)DayOfWeek

    private IcsRule(string text, IReadOnlyDictionary<string, string> parts) { Text = text; Parts = parts; }

    /// <summary>The rule in upper case, without the "RRULE:" in front, its parts in their order.</summary>
    public string Text { get; }
    /// <summary>Every part by its name (FREQ, INTERVAL, BYDAY, ...), values in upper case.</summary>
    public IReadOnlyDictionary<string, string> Parts { get; }
    public IcsFrequency Frequency { get; private init; }
    public int Interval { get; private init; } = 1;
    public int? Count { get; private init; }
    /// <summary>The end of the rule as written: a date (midnight) or a time; <see cref="UntilKind"/> says which.</summary>
    public DateTime? Until { get; private init; }
    public IcsTimeKind UntilKind { get; private init; }
    public DayOfWeek WeekStart { get; private init; } = DayOfWeek.Monday;
    public IReadOnlyList<IcsWeekday> ByDay { get; private init; } = [];
    public IReadOnlyList<int> ByMonthDay { get; private init; } = [];
    public IReadOnlyList<int> ByMonth { get; private init; } = [];
    public IReadOnlyList<int> BySetPos { get; private init; } = [];
    public IReadOnlyList<int> ByYearDay { get; private init; } = [];
    public IReadOnlyList<int> ByWeekNo { get; private init; } = [];
    public IReadOnlyList<int> ByHour { get; private init; } = [];
    public IReadOnlyList<int> ByMinute { get; private init; } = [];
    public IReadOnlyList<int> BySecond { get; private init; } = [];

    public override string ToString() => Text;

    /// <summary>The rule, or null when it is not a valid RRULE (no or unknown FREQ, a part twice or unknown, a value out of range, longer than <see cref="MaxLength"/>).</summary>
    public static IcsRule? Parse(string? text)
    {
        if (text is null) return null;
        var t = text.Trim();
        if (t.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase)) t = t[6..];
        if (t.Length is 0 or > MaxLength) return null;
        t = t.ToUpperInvariant();
        var parts = new Dictionary<string, string>(StringComparer.Ordinal);
        var kept = new List<string>();
        foreach (var item in t.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = item.IndexOf('=');
            if (eq <= 0 || eq == item.Length - 1 || !parts.TryAdd(item[..eq], item[(eq + 1)..])) return null;
            kept.Add(item);
        }
        IcsFrequency? frequency = null;
        int interval = 1;
        int? count = null;
        DateTime? until = null;
        var untilKind = IcsTimeKind.Date;
        var weekStart = DayOfWeek.Monday;
        List<IcsWeekday> byDay = [];
        List<int> byMonthDay = [], byMonth = [], bySetPos = [], byYearDay = [], byWeekNo = [], byHour = [], byMinute = [], bySecond = [];
        foreach (var (key, value) in parts)
        {
            var ok = true;
            switch (key)
            {
                case "FREQ":
                    frequency = value switch
                    {
                        "SECONDLY" => IcsFrequency.Secondly, "MINUTELY" => IcsFrequency.Minutely, "HOURLY" => IcsFrequency.Hourly, "DAILY" => IcsFrequency.Daily,
                        "WEEKLY" => IcsFrequency.Weekly, "MONTHLY" => IcsFrequency.Monthly, "YEARLY" => IcsFrequency.Yearly, _ => null,
                    };
                    ok = frequency is not null;
                    break;
                case "INTERVAL": ok = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out interval) && interval is >= 1 and <= 1_000_000; break;
                case "COUNT":
                    ok = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var c) && c is >= 1 and <= 1_000_000;
                    count = c;
                    break;
                case "UNTIL":
                    ok = IcsValues.TryDateOrTime(value, out var u, out var isDate, out var isUtc);
                    until = u;
                    untilKind = isDate ? IcsTimeKind.Date : isUtc ? IcsTimeKind.Utc : IcsTimeKind.Floating;
                    break;
                case "WKST":
                    var w = Array.IndexOf(DayCodes, value);
                    ok = w >= 0;
                    weekStart = (DayOfWeek)Math.Max(0, w);
                    break;
                case "BYDAY":
                    foreach (var d in value.Split(','))
                    {
                        var code = d.Length >= 2 ? Array.IndexOf(DayCodes, d[^2..]) : -1;
                        var ordinal = 0;
                        if (code < 0 || byDay.Count >= MaxListItems || (d.Length > 2 && (!int.TryParse(d[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ordinal) || ordinal is 0 or < -53 or > 53))) { ok = false; break; }
                        byDay.Add(new(ordinal, (DayOfWeek)code));
                    }
                    break;
                case "BYMONTHDAY": ok = Numbers(value, -31, 31, false, byMonthDay); break;
                case "BYMONTH": ok = Numbers(value, 1, 12, false, byMonth); break;
                case "BYSETPOS": ok = Numbers(value, -366, 366, false, bySetPos); break;
                case "BYYEARDAY": ok = Numbers(value, -366, 366, false, byYearDay); break;
                case "BYWEEKNO": ok = Numbers(value, -53, 53, false, byWeekNo); break;
                case "BYHOUR": ok = Numbers(value, 0, 23, true, byHour); break;
                case "BYMINUTE": ok = Numbers(value, 0, 59, true, byMinute); break;
                case "BYSECOND": ok = Numbers(value, 0, 60, true, bySecond); break;
                default: ok = false; break;
            }
            if (!ok) return null;
        }
        if (frequency is not { } f) return null;
        return new IcsRule(string.Join(';', kept), parts)
        {
            Frequency = f, Interval = interval, Count = count, Until = until, UntilKind = untilKind, WeekStart = weekStart, ByDay = byDay, ByMonthDay = byMonthDay, ByMonth = byMonth,
            BySetPos = bySetPos, ByYearDay = byYearDay, ByWeekNo = byWeekNo, ByHour = byHour, ByMinute = byMinute, BySecond = bySecond,
        };
    }

    private static bool Numbers(string value, int min, int max, bool zero, List<int> into)
    {
        foreach (var x in value.Split(','))
        {
            if (into.Count >= MaxListItems || !int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) || n < min || n > max || (n == 0 && !zero)) return false;
            into.Add(n);
        }
        return true;
    }
}

public enum IcsStatus { None, Tentative, Confirmed, Cancelled }

/// <summary>CLASS. A value nobody knows is read as <see cref="Private"/>, as RFC 5545 asks.</summary>
public enum IcsClass { None, Public, Private, Confidential }

/// <summary>
/// One VEVENT, as written: a series is one event with its <see cref="Rule"/>, a changed or removed single date of it is an event of the same <see cref="Uid"/> with a <see cref="RecurrenceId"/>. Nothing is expanded.
/// </summary>
public sealed record IcsEvent
{
    /// <summary>Empty when the file gave none.</summary>
    public string Uid { get; init; } = "";
    public int Sequence { get; init; }
    public string Summary { get; init; } = "";
    public string? Description { get; init; }
    public string? Location { get; init; }
    /// <summary>Only text: nothing is fetched.</summary>
    public string? Url { get; init; }
    public required IcsTime Start { get; init; }
    /// <summary>The end, exclusive (from DTEND or DURATION). Without either: the next day for a date, the start itself for a time. Never before the start.</summary>
    public required IcsTime End { get; init; }
    public bool AllDay => Start.Kind == IcsTimeKind.Date;
    public IcsStatus Status { get; init; }
    /// <summary>TRANSP:TRANSPARENT: the time counts as free.</summary>
    public bool Free { get; init; }
    public IcsClass Class { get; init; }
    public IReadOnlyList<string> Categories { get; init; } = [];
    public IcsRule? Rule { get; init; }
    public IReadOnlyList<IcsTime> ExDates { get; init; } = [];
    public IReadOnlyList<IcsTime> RDates { get; init; } = [];
    public IcsTime? RecurrenceId { get; init; }
    /// <summary>RECURRENCE-ID with RANGE=THISANDFUTURE.</summary>
    public bool ThisAndFuture { get; init; }
    /// <summary>The alarms as minutes before the start (negative: after it), each once.</summary>
    public IReadOnlyList<int> AlarmMinutes { get; init; } = [];
    public DateTimeOffset? LastModified { get; init; }
}

/// <summary>Why something of a file was left out: a fixed code of <see cref="IcsCodes"/> and the line where it began (from 1; 0 for the whole file).</summary>
public sealed record IcsProblem(string Code, int Line);

public static class IcsCodes
{
    /// <summary>The whole file is larger than the limit; nothing was read.</summary>
    public const string TooLarge = "too_large";
    public const string TooManyEvents = "too_many_events";
    public const string TooManyProperties = "too_many_properties";
    public const string LineTooLong = "line_too_long";
    public const string NoStart = "no_start";
    public const string BadTime = "bad_time";
    public const string BadRule = "bad_rule";
    public const string BadUid = "bad_uid";
    public const string NotClosed = "not_closed";
}

/// <summary>What a file gave.</summary>
public sealed record IcsCalendar
{
    /// <summary>X-WR-CALNAME or NAME.</summary>
    public string? Name { get; init; }
    public string? Method { get; init; }
    /// <summary>The file had a BEGIN:VCALENDAR: false says it is probably no calendar file at all.</summary>
    public bool IsCalendar { get; init; }
    public IReadOnlyList<IcsEvent> Events { get; init; } = [];
    /// <summary>The events left out.</summary>
    public int Skipped { get; init; }
    /// <summary>At most <see cref="IcsLimits.MaxProblems"/> of them; <see cref="Skipped"/> counts all.</summary>
    public IReadOnlyList<IcsProblem> Problems { get; init; } = [];
    /// <summary>The zone names that were not known and fell back to the caller's zone.</summary>
    public IReadOnlyList<string> UnknownZones { get; init; } = [];
    /// <summary>Set when the whole file was refused (<see cref="IcsCodes.TooLarge"/>).</summary>
    public string? Refused { get; init; }
}

/// <summary>The bounds of the reader: files come from outside. The defaults suit a family's calendars.</summary>
public sealed record IcsLimits
{
    public int MaxBytes { get; init; } = 10 * 1024 * 1024;
    public int MaxEvents { get; init; } = 5000;
    /// <summary>One line after unfolding, in bytes. A longer X- or ATTACH line is left out; any other loses its event.</summary>
    public int MaxLineBytes { get; init; } = 64 * 1024;
    /// <summary>A description, in characters.</summary>
    public int MaxTextLength { get; init; } = 8000;
    /// <summary>A summary, location, category or calendar name, in characters.</summary>
    public int MaxTitleLength { get; init; } = 500;
    /// <summary>The lines of one event that the reader uses (others, such as ATTENDEE, do not count).</summary>
    public int MaxPropertiesPerEvent { get; init; } = 500;
    /// <summary>The EXDATE dates, and apart from them the RDATE dates, of one event; further ones are left out.</summary>
    public int MaxDates { get; init; } = 1000;
    public int MaxProblems { get; init; } = 100;
}

internal static class IcsValues
{
    /// <summary>yyyyMMdd or yyyyMMddTHHmmss[Z], by hand: no culture, no exception.</summary>
    public static bool TryDateOrTime(ReadOnlySpan<char> v, out DateTime value, out bool isDate, out bool isUtc)
    {
        value = default;
        isDate = v.Length == 8;
        isUtc = v.Length == 16 && v[15] is 'Z' or 'z';
        if (!isDate && !(v.Length == 15 || isUtc)) return false;
        if (!isDate && v[8] is not ('T' or 't')) return false;
        if (!Digits(v[..4], out var y) || !Digits(v.Slice(4, 2), out var mo) || !Digits(v.Slice(6, 2), out var d)) return false;
        int h = 0, mi = 0, s = 0;
        if (!isDate && (!Digits(v.Slice(9, 2), out h) || !Digits(v.Slice(11, 2), out mi) || !Digits(v.Slice(13, 2), out s))) return false;
        if (y < 1 || mo is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo) || h > 23 || mi > 59 || s > 60) return false;
        value = new DateTime(y, mo, d, h, mi, Math.Min(s, 59));
        return true;
    }

    private static bool Digits(ReadOnlySpan<char> s, out int n)
    {
        n = 0;
        foreach (var c in s)
        {
            if (!char.IsAsciiDigit(c)) return false;
            n = n * 10 + (c - '0');
        }
        return true;
    }

    /// <summary>A DURATION: whole days (weeks included) apart from the time part, both carrying the sign.</summary>
    public static bool TryDuration(string v, out int days, out TimeSpan time)
    {
        days = 0;
        time = default;
        var i = 0;
        var sign = 1;
        if (i < v.Length && v[i] is '+' or '-') sign = v[i++] == '-' ? -1 : 1;
        if (i >= v.Length || v[i++] is not ('P' or 'p')) return false;
        var inTime = false;
        var any = false;
        long seconds = 0, dayCount = 0;
        while (i < v.Length)
        {
            if (v[i] is 'T' or 't') { if (inTime) return false; inTime = true; i++; continue; }
            long n = 0;
            var digits = 0;
            while (i < v.Length && char.IsAsciiDigit(v[i])) { n = n * 10 + (v[i++] - '0'); if (++digits > 7) return false; }
            if (digits == 0 || i >= v.Length) return false;
            switch (char.ToUpperInvariant(v[i++]), inTime)
            {
                case ('W', false): dayCount += n * 7; break;
                case ('D', false): dayCount += n; break;
                case ('H', true): seconds += n * 3600; break;
                case ('M', true): seconds += n * 60; break;
                case ('S', true): seconds += n; break;
                default: return false;
            }
            any = true;
        }
        if (!any || dayCount > 100_000 || seconds > 100_000L * 86400) return false;
        days = (int)dayCount * sign;
        time = TimeSpan.FromSeconds(seconds * sign);
        return true;
    }
}
