using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>
/// What the formats of a request need beyond the language: the zone the person's times are shown in (<see cref="Base.Service.Zones"/>: their choice, else their device's, else the installation's) and the moment "now" for relative times.
/// Made once per request.
/// </summary>
public readonly record struct FormatContext(TimeZoneInfo Zone, DateTimeOffset Now)
{
    public static FormatContext Utc(DateTimeOffset now) => new(TimeZoneInfo.Utc, now);
}

/// <summary>
/// The words and patterns of numbers, sizes, dates and times of one language, read once from the <c>fmt.*</c> texts (so a new language is a new text file, and the app needs no globalization data: the family runs with
/// <c>InvariantGlobalization</c>, where a culture would format like the invariant one). A set without the texts reads as English, so a test of a part needs none.
/// </summary>
public sealed class FormatSpec
{
    /// <summary>A text around a number: <c>{n} %</c> is a prefix of nothing and a suffix of <c>" %"</c>.</summary>
    public readonly record struct Around(string Prefix, string Suffix)
    {
        public static Around Parse(string pattern)
        {
            var at = pattern.IndexOf("{n}", StringComparison.Ordinal);
            return at < 0 ? new(pattern, "") : new(pattern[..at], pattern[(at + 3)..]);
        }
    }

    public string Decimal { get; init; } = ".";
    public string Group { get; init; } = ",";
    public Around Percent { get; init; } = new("", "%");
    /// <summary>A rate of bytes: <c>{n}/s</c> around a size (<c>12 MB/s</c>).</summary>
    public Around Rate { get; init; } = new("", "/s");
    /// <summary>A time span in its largest whole unit: seconds, minutes, hours, days (<c>{n} s</c>, <c>{n} min</c>, <c>{n} h</c>, <c>{n} d</c>).</summary>
    public Around[] Duration { get; init; } = [new("", " s"), new("", " min"), new("", " h"), new("", " d")];
    /// <summary>The thousands, millions and billions of a compact number.</summary>
    public Around[] Compact { get; init; } = [new("", "K"), new("", "M"), new("", "B")];
    /// <summary>The units of a size: bytes, kilo-, mega-, giga-, terabytes (powers of 1000).</summary>
    public string[] Units { get; init; } = ["B", "kB", "MB", "GB", "TB"];
    /// <summary>The date as a pattern of <c>{yyyy}</c>, <c>{mm}</c>, <c>{dd}</c> (two digits) and the text between.</summary>
    public string Date { get; init; } = "{yyyy}-{mm}-{dd}";
    /// <summary>The short names of the weekdays, Monday first (ISO 1 to 7).</summary>
    public string[] Weekdays { get; init; } = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    /// <summary>The short names of the months, January first.</summary>
    public string[] Months { get; init; } = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    /// <summary>The short date of this year as a pattern of <c>{wd}</c>, <c>{d}</c> (no leading zero), <c>{mon}</c> and the text between.</summary>
    public string ShortDate { get; init; } = "{wd} {d} {mon}";
    /// <summary>The short date of another year: the same with <c>{yyyy}</c>.</summary>
    public string ShortDateYear { get; init; } = "{wd} {d} {mon} {yyyy}";
    /// <summary>A date for a chart's axis: the short date without the weekday, <c>{d}</c> and <c>{mon}</c>.</summary>
    public string Axis { get; init; } = "{d} {mon}";
    /// <summary>A day beside the name of its column (decision 1031): <c>{wd}</c>, <c>{d}</c> and <c>{mon}</c>, the short names without their full stops and no year ("Do, 24. Dez").</summary>
    public string Column { get; init; } = "{wd}, {d} {mon}";
    /// <summary>A moment (decision 522): <c>{d}</c>, <c>{mon}</c>, <c>{yyyy}</c> and <c>{t}</c> (the clock, <c>17:37</c>); the year is always there.</summary>
    public string Stamp { get; init; } = "{d} {mon} {yyyy}, {t}";
    /// <summary>A moment of today and one of yesterday: only <c>{t}</c> and the word.</summary>
    public string StampToday { get; init; } = "today {t}";
    public string StampYesterday { get; init; } = "yesterday {t}";
    /// <summary>The full names of the weekdays, Monday first, for a notice of the last days (<c>{wdl}</c>).</summary>
    public string[] WeekdaysLong { get; init; } = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
    /// <summary>A notice's time (<see cref="Format.Notice"/>): minutes and hours ago around <c>{n}</c>, yesterday and the last days with <c>{t}</c>, the date of this year and of an earlier one.</summary>
    public Around NoticeMinutes { get; init; } = new("", " min ago");
    public Around NoticeHours { get; init; } = new("", " h ago");
    public string NoticeNow { get; init; } = "just now";
    public string NoticeYesterday { get; init; } = "Yesterday, {t}";
    public string NoticeWeek { get; init; } = "{wdl}, {t}";
    public string NoticeYear { get; init; } = "{d} {mon} {yyyy}";

    private static string Of(TextSet set, string key, string fallback) => set.TryGet(key, out var bytes) ? Encoding.UTF8.GetString(bytes) : fallback;

    public static FormatSpec From(TextSet set)
    {
        var d = new FormatSpec();
        return new FormatSpec
        {
            Decimal = Of(set, "fmt.decimal", d.Decimal),
            Group = Of(set, "fmt.group", d.Group),
            Percent = Around.Parse(Of(set, "fmt.percent", "{n}%")),
            Rate = Around.Parse(Of(set, "fmt.rate", "{n}/s")),
            Duration = [Around.Parse(Of(set, "fmt.dur.s", "{n} s")), Around.Parse(Of(set, "fmt.dur.m", "{n} min")), Around.Parse(Of(set, "fmt.dur.h", "{n} h")), Around.Parse(Of(set, "fmt.dur.d", "{n} d"))],
            Compact = [Around.Parse(Of(set, "fmt.compact.k", "{n}K")), Around.Parse(Of(set, "fmt.compact.m", "{n}M")), Around.Parse(Of(set, "fmt.compact.b", "{n}B"))],
            Units = [Of(set, "fmt.unit.b", "B"), Of(set, "fmt.unit.k", "kB"), Of(set, "fmt.unit.m", "MB"), Of(set, "fmt.unit.g", "GB"), Of(set, "fmt.unit.t", "TB")],
            Date = Of(set, "fmt.date", d.Date),
            Weekdays = Enumerable.Range(1, 7).Select(i => Of(set, "fmt.weekday." + i, d.Weekdays[i - 1])).ToArray(),
            Months = Enumerable.Range(1, 12).Select(i => Of(set, "fmt.month." + i, d.Months[i - 1])).ToArray(),
            ShortDate = Of(set, "fmt.short", d.ShortDate),
            ShortDateYear = Of(set, "fmt.short_year", d.ShortDateYear),
            Axis = Of(set, "fmt.axis", d.Axis),
            Column = Of(set, "fmt.column", d.Column),
            Stamp = Of(set, "fmt.stamp", d.Stamp),
            StampToday = Of(set, "fmt.stamp_today", d.StampToday),
            StampYesterday = Of(set, "fmt.stamp_yesterday", d.StampYesterday),
            WeekdaysLong = Enumerable.Range(1, 7).Select(i => Of(set, "fmt.weekday_long." + i, d.WeekdaysLong[i - 1])).ToArray(),
            NoticeMinutes = Around.Parse(Of(set, "fmt.note_min", "{n} min ago")),
            NoticeHours = Around.Parse(Of(set, "fmt.note_hour", "{n} h ago")),
            NoticeNow = Of(set, "fmt.note_now", d.NoticeNow),
            NoticeYesterday = Of(set, "fmt.note_yesterday", d.NoticeYesterday),
            NoticeWeek = Of(set, "fmt.note_week", d.NoticeWeek),
            NoticeYear = Of(set, "fmt.note_year", d.NoticeYear),
        };
    }
}

/// <summary>How far a moment is from now, in the words the page will use; <see cref="Format.Relative"/> decides, the writer says it in the texts of the language.</summary>
public enum RelativeKind { Now, Minutes, Hours, Days, Yesterday, Tomorrow, Date }

public readonly record struct RelativeTime(RelativeKind Kind, int N, bool Future);

/// <summary>
/// The server's formats (the 0.x <c>fmtNumber</c>, <c>fmtDate</c>, <c>fmtDayLabel</c> and <c>fmtAgo</c> of <c>ui/i18n.js</c>, done on the server for the language and the zone of the request). The functions here are pure: they write into a span the caller owns
/// (a stack buffer) and return how many characters, so a number or a time in every row of a list costs nothing beyond the text itself, and the logic is tested with a <see cref="Base.Core.ManualTime"/>. <c>Html</c> has the writers (<c>h.Num</c>,
/// <c>h.Bytes</c>, <c>h.At</c>, <c>h.Ago</c>, ...), which encode and wrap a time in a <c>&lt;time datetime&gt;</c>.
/// </summary>
public static class Format
{
    /// <summary>Space between a number and its unit: no line break there.</summary>
    public const char NoBreakSpace = ' ';

    /// <summary>The size a buffer must have for any of the functions below.</summary>
    public const int BufferSize = 96;

    private static readonly string[] Fixed = ["F0", "F1", "F2", "F3", "F4", "F5", "F6"];

    /// <summary>A number with the grouping and the decimal mark of the language and a fixed number of decimals (0 to 6): <c>1 234,5</c> in German with one decimal, <c>1,234.5</c> in English. A number beyond 1e15 or not finite is written plain.</summary>
    public static int Number(Span<char> dest, double value, int decimals, FormatSpec s)
    {
        decimals = Math.Clamp(decimals, 0, 6);
        if (!double.IsFinite(value) || Math.Abs(value) >= 1e15) return value.TryFormat(dest, out var big, "R", CultureInfo.InvariantCulture) ? big : 0;
        Span<char> raw = stackalloc char[40];
        value = Math.Round(value, decimals, MidpointRounding.AwayFromZero);       // the half goes away from zero (the platform's own format rounds the half to even)
        value.TryFormat(raw, out var len, Fixed[decimals], CultureInfo.InvariantCulture);
        raw = raw[..len];
        var at = 0;
        var negative = raw[0] == '-';
        if (negative)
        {
            at = 1;
            if (raw[1..].IndexOfAnyExcept("0.") < 0) { negative = false; at = 1; }       // a small negative that rounds to zero has no sign
        }
        var dot = raw.IndexOf('.');
        var intEnd = dot < 0 ? raw.Length : dot;
        var n = 0;
        if (negative) dest[n++] = '-';
        var digits = intEnd - at;
        for (var i = 0; i < digits; i++)
        {
            if (i > 0 && (digits - i) % 3 == 0) { s.Group.CopyTo(dest[n..]); n += s.Group.Length; }
            dest[n++] = raw[at + i];
        }
        if (dot >= 0)
        {
            s.Decimal.CopyTo(dest[n..]);
            n += s.Decimal.Length;
            raw[(dot + 1)..].CopyTo(dest[n..]);
            n += raw.Length - dot - 1;
        }
        return n;
    }

    private static int Around(Span<char> dest, FormatSpec.Around a, ReadOnlySpan<char> number)
    {
        var n = 0;
        a.Prefix.CopyTo(dest); n += a.Prefix.Length;
        number.CopyTo(dest[n..]); n += number.Length;
        a.Suffix.CopyTo(dest[n..]); n += a.Suffix.Length;
        return n;
    }

    /// <summary>A short number: <c>999</c>, <c>1.2K</c>, <c>12K</c>, <c>1.2M</c> (German: <c>1,2 Tsd.</c>, <c>1,2 Mio.</c>): one decimal below ten of a unit, none above, never <c>.0</c>.</summary>
    public static int Compact(Span<char> dest, double value, FormatSpec s)
    {
        var abs = Math.Abs(value);
        if (!double.IsFinite(value) || abs < 1000) return Number(dest, value, 0, s);
        var tier = 0;
        var scaled = abs;
        while (tier < 3 && scaled >= 1000) { scaled /= 1000; tier++; }
        var decimals = scaled < 10 ? 1 : 0;
        var rounded = Math.Round(scaled, decimals, MidpointRounding.AwayFromZero);
        if (rounded >= 1000 && tier < 3) { rounded /= 1000; tier++; decimals = 1; }
        if (decimals == 1 && rounded == Math.Floor(rounded)) decimals = 0;
        Span<char> number = stackalloc char[40];
        var len = Number(number, value < 0 ? -rounded : rounded, decimals, s);
        return Around(dest, s.Compact[tier - 1], number[..len]);
    }

    /// <summary>A size in bytes by powers of 1000: <c>999 B</c>, <c>1.5 MB</c>, <c>12 MB</c> (one decimal below ten of a unit).</summary>
    public static int Bytes(Span<char> dest, long value, FormatSpec s) => Size(dest, value, s);

    private static int Size(Span<char> dest, double value, FormatSpec s)
    {
        var abs = Math.Abs(value);
        var tier = 0;
        var scaled = abs;
        while (tier < 4 && scaled >= 1000) { scaled /= 1000; tier++; }
        var decimals = tier == 0 ? 0 : scaled < 10 ? 1 : 0;
        var rounded = tier == 0 ? scaled : Math.Round(scaled, decimals, MidpointRounding.AwayFromZero);
        if (rounded >= 1000 && tier < 4) { rounded /= 1000; tier++; decimals = 1; }
        if (decimals == 1 && rounded == Math.Floor(rounded)) decimals = 0;
        Span<char> number = stackalloc char[40];
        var len = Number(number, value < 0 ? -rounded : rounded, decimals, s);
        var n = len;
        number[..len].CopyTo(dest);
        dest[n++] = NoBreakSpace;
        s.Units[tier].CopyTo(dest[n..]);
        return n + s.Units[tier].Length;
    }

    /// <summary>A rate of bytes per second by the rule of <see cref="Bytes"/> inside the pattern of the language: <c>12 MB/s</c>.</summary>
    public static int Rate(Span<char> dest, double bytesPerSecond, FormatSpec s)
    {
        Span<char> size = stackalloc char[40];
        var len = Size(size, double.IsFinite(bytesPerSecond) ? bytesPerSecond : 0, s);
        return Around(dest, s.Rate, size[..len]);
    }

    /// <summary>A span in its largest whole unit, floored: <c>41 d</c> (German <c>41 Tg.</c>), <c>2 h</c>, <c>5 min</c>, <c>59 s</c>; a negative span is 0 s.</summary>
    public static int Duration(Span<char> dest, TimeSpan span, FormatSpec s)
    {
        var seconds = Math.Max(0, (long)span.TotalSeconds);
        var (tier, n) = seconds >= 86400 ? (3, seconds / 86400) : seconds >= 3600 ? (2, seconds / 3600) : seconds >= 60 ? (1, seconds / 60) : (0, seconds);
        Span<char> number = stackalloc char[24];
        var len = Number(number, n, 0, s);
        return Around(dest, s.Duration[tier], number[..len]);
    }

    /// <summary>A fraction as a percentage: <c>0.125</c> with one decimal is <c>12.5%</c> (German: <c>12,5 %</c>).</summary>
    public static int Percent(Span<char> dest, double fraction, int decimals, FormatSpec s)
    {
        Span<char> number = stackalloc char[40];
        var len = Number(number, fraction * 100, decimals, s);
        return Around(dest, s.Percent, number[..len]);
    }

    private static DateTimeOffset In(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone);

    private static void Two(Span<char> dest, ref int n, int value)
    {
        dest[n++] = (char)('0' + value / 10);
        dest[n++] = (char)('0' + value % 10);
    }

    /// <summary>The date in the zone, by the language's pattern (<c>30.11.2026</c> in German, <c>2026-11-30</c> in English).</summary>
    public static int Date(Span<char> dest, DateTimeOffset at, TimeZoneInfo zone, FormatSpec s)
    {
        var l = In(at, zone);
        var pattern = s.Date.AsSpan();
        var n = 0;
        while (!pattern.IsEmpty)
        {
            var open = pattern.IndexOf('{');
            var close = open < 0 ? -1 : pattern[open..].IndexOf('}');
            if (open < 0 || close < 0) { pattern.CopyTo(dest[n..]); return n + pattern.Length; }
            pattern[..open].CopyTo(dest[n..]); n += open;
            var token = pattern.Slice(open + 1, close - 1);
            if (token.SequenceEqual("dd")) Two(dest, ref n, l.Day);
            else if (token.SequenceEqual("mm")) Two(dest, ref n, l.Month);
            else if (token.SequenceEqual("yyyy")) { l.Year.TryFormat(dest[n..], out var w, "0000", CultureInfo.InvariantCulture); n += w; }
            else throw new InvalidOperationException($"The text fmt.date has the place '{{{token}}}', which is not one of yyyy, mm and dd.");
            pattern = pattern[(open + close + 1)..];
        }
        return n;
    }

    /// <summary>
    /// The short date in words: weekday, day and month name (<c>Sun 22 Nov</c>, German <c>So., 22. Nov.</c>), with the year only when it is not the year of <paramref name="today"/> (<c>Sun 22 Nov 2026</c>). The names are the
    /// <c>fmt.weekday.1</c> to <c>7</c> (Monday first) and <c>fmt.month.1</c> to <c>12</c> texts, the pattern <c>fmt.short</c> and <c>fmt.short_year</c>.
    /// </summary>
    public static int ShortDate(Span<char> dest, DateOnly date, DateOnly today, FormatSpec s)
    {
        var pattern = (date.Year == today.Year ? s.ShortDate : s.ShortDateYear).AsSpan();
        var n = 0;
        while (!pattern.IsEmpty)
        {
            var open = pattern.IndexOf('{');
            var close = open < 0 ? -1 : pattern[open..].IndexOf('}');
            if (open < 0 || close < 0) { pattern.CopyTo(dest[n..]); return n + pattern.Length; }
            pattern[..open].CopyTo(dest[n..]); n += open;
            var token = pattern.Slice(open + 1, close - 1);
            if (token.SequenceEqual("wd")) { var w = s.Weekdays[((int)date.DayOfWeek + 6) % 7]; w.CopyTo(dest[n..]); n += w.Length; }
            else if (token.SequenceEqual("mon")) { var m = s.Months[date.Month - 1]; m.CopyTo(dest[n..]); n += m.Length; }
            else if (token.SequenceEqual("d")) { date.Day.TryFormat(dest[n..], out var w, default, CultureInfo.InvariantCulture); n += w; }
            else if (token.SequenceEqual("yyyy")) { date.Year.TryFormat(dest[n..], out var w, "0000", CultureInfo.InvariantCulture); n += w; }
            else throw new InvalidOperationException($"The text fmt.short has the place '{{{token}}}', which is not one of wd, d, mon and yyyy.");
            pattern = pattern[(open + close + 1)..];
        }
        return n;
    }

    /// <summary>The short date of a moment in the zone; the year is left out when it is the year of <paramref name="now"/> in that zone.</summary>
    public static int ShortDate(Span<char> dest, DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone, FormatSpec s) =>
        ShortDate(dest, DateOnly.FromDateTime(In(at, zone).DateTime), DateOnly.FromDateTime(In(now, zone).DateTime), s);

    /// <summary>Fills a pattern of <c>{wd}</c>, <c>{d}</c>, <c>{mon}</c>, <c>{yyyy}</c> and <c>{t}</c> (the clock) for a local moment.</summary>
    private static int Fill(Span<char> dest, string text, DateTime local, FormatSpec s, string name)
    {
        var pattern = text.AsSpan();
        var n = 0;
        while (!pattern.IsEmpty)
        {
            var open = pattern.IndexOf('{');
            var close = open < 0 ? -1 : pattern[open..].IndexOf('}');
            if (open < 0 || close < 0) { pattern.CopyTo(dest[n..]); return n + pattern.Length; }
            pattern[..open].CopyTo(dest[n..]); n += open;
            var token = pattern.Slice(open + 1, close - 1);
            if (token.SequenceEqual("wd")) { var w = s.Weekdays[((int)local.DayOfWeek + 6) % 7]; w.CopyTo(dest[n..]); n += w.Length; }
            else if (token.SequenceEqual("mon")) { var m = s.Months[local.Month - 1]; m.CopyTo(dest[n..]); n += m.Length; }
            else if (token.SequenceEqual("d")) { local.Day.TryFormat(dest[n..], out var w, default, CultureInfo.InvariantCulture); n += w; }
            else if (token.SequenceEqual("yyyy")) { local.Year.TryFormat(dest[n..], out var w, "0000", CultureInfo.InvariantCulture); n += w; }
            else if (token.SequenceEqual("wdl")) { var w = s.WeekdaysLong[((int)local.DayOfWeek + 6) % 7]; w.CopyTo(dest[n..]); n += w.Length; }
            else if (token.SequenceEqual("t")) { Two(dest, ref n, local.Hour); dest[n++] = ':'; Two(dest, ref n, local.Minute); }
            else throw new InvalidOperationException($"The text {name} has the place '{{{token}}}', which is not one of wd, d, mon, yyyy and t.");
            pattern = pattern[(open + close + 1)..];
        }
        return n;
    }

    /// <summary>A date for a chart's axis (<c>19 Oct</c>, German <c>19. Okt.</c>): the short date without the weekday (decision 522).</summary>
    public static int Axis(Span<char> dest, DateOnly date, FormatSpec s) => Fill(dest, s.Axis, date.ToDateTime(TimeOnly.MinValue), s, "fmt.axis");

    /// <summary>A day beside the name of its column (decision 1031): German <c>Do, 24. Dez</c>, English <c>Thu, 24 Dec</c>: the weekday, the day and the month, no full stop after a short name and no year.</summary>
    public static int Column(Span<char> dest, DateOnly date, FormatSpec s)
    {
        var n = Fill(dest, s.Column, date.ToDateTime(TimeOnly.MinValue), s, "fmt.column");
        var to = 0;
        for (var i = 0; i < n; i++) if (dest[i] != '.' || i == 0 || !char.IsLetter(dest[i - 1])) dest[to++] = dest[i];
        return to;
    }

    /// <summary>
    /// A moment as the family writes it (decision 522): <c>2 Dec 2026, 17:37</c> (German <c>2. Dez. 2026, 17:37</c>), and near now only the word and the clock: <c>today 17:37</c> (<c>heute 17:37</c>),
    /// <c>yesterday 17:37</c> (<c>gestern 17:37</c>). A date alone in a list is <see cref="ShortDate(Span{char}, DateTimeOffset, DateTimeOffset, TimeZoneInfo, FormatSpec)"/>.
    /// </summary>
    public static int Stamp(Span<char> dest, DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone, FormatSpec s)
    {
        var diff = DayDiff(at, now, zone);
        var local = In(at, zone).DateTime;
        return diff == 0 ? Fill(dest, s.StampToday, local, s, "fmt.stamp_today") : diff == -1 ? Fill(dest, s.StampYesterday, local, s, "fmt.stamp_yesterday") : Fill(dest, s.Stamp, local, s, "fmt.stamp");
    }

    /// <summary>The time of day on a 24 hour clock in the zone: <c>14:05</c>.</summary>
    public static int Clock(Span<char> dest, DateTimeOffset at, TimeZoneInfo zone)
    {
        var l = In(at, zone);
        var n = 0;
        Two(dest, ref n, l.Hour);
        dest[n++] = ':';
        Two(dest, ref n, l.Minute);
        return n;
    }

    /// <summary>The time of day with seconds on a 24 hour clock in the zone: <c>14:05:09</c>.</summary>
    public static int ClockSeconds(Span<char> dest, DateTimeOffset at, TimeZoneInfo zone)
    {
        var l = In(at, zone);
        var n = Clock(dest, at, zone);
        dest[n++] = ':';
        Two(dest, ref n, l.Second);
        return n;
    }

    /// <summary>
    /// A notice's time, short (the notifications page): today "2 h ago" (German <c>Vor 2 Std.</c>), yesterday <c>Yesterday, 18:30</c>, the last days the weekday and the clock (<c>Monday, 14:05</c>), then the date without the year
    /// (<c>17 Dec</c>), and with the year when it is not this year's.
    /// </summary>
    public static int Notice(Span<char> dest, DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone, FormatSpec s)
    {
        var diff = DayDiff(at, now, zone);
        var local = In(at, zone).DateTime;
        if (diff >= 0)
        {
            var seconds = Math.Max(0, (now - at).TotalSeconds);
            if (seconds < 60) return Fill(dest, s.NoticeNow, local, s, "fmt.note_now");
            return seconds < 3600 ? Around(dest, s.NoticeMinutes, (int)(seconds / 60)) : Around(dest, s.NoticeHours, (int)(seconds / 3600));
        }
        if (diff == -1) return Fill(dest, s.NoticeYesterday, local, s, "fmt.note_yesterday");
        if (diff > -7) return Fill(dest, s.NoticeWeek, local, s, "fmt.note_week");
        return Fill(dest, local.Year == In(now, zone).Year ? s.Axis : s.NoticeYear, local, s, "fmt.note_year");
    }

    private static int Around(Span<char> dest, FormatSpec.Around around, int n)
    {
        var w = 0;
        around.Prefix.CopyTo(dest); w += around.Prefix.Length;
        n.TryFormat(dest[w..], out var c, default, CultureInfo.InvariantCulture); w += c;
        around.Suffix.CopyTo(dest[w..]);
        return w + around.Suffix.Length;
    }

    /// <summary>Date and time of day in the zone: <c>30.11.2026 14:05</c>.</summary>
    public static int DateTime(Span<char> dest, DateTimeOffset at, TimeZoneInfo zone, FormatSpec s)
    {
        var n = Date(dest, at, zone, s);
        dest[n++] = ' ';
        return n + Clock(dest[n..], at, zone);
    }

    /// <summary>The machine-readable form of a moment for <c>&lt;time datetime&gt;</c>: UTC, to the second, <c>2026-11-30T13:05:00Z</c>.</summary>
    public static int Iso(Span<char> dest, DateTimeOffset at) => at.UtcDateTime.TryFormat(dest, out var n, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) ? n : 0;

    /// <summary>The number of the calendar day of a moment in the zone (equal for every moment of one day there): what a list that groups by day compares.</summary>
    public static int DayNumber(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(In(at, zone).DateTime).DayNumber;

    /// <summary>The calendar days from now to <paramref name="at"/> in the zone: 0 is today, -1 yesterday, 1 tomorrow.</summary>
    public static int DayDiff(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(In(at, zone).DateTime).DayNumber - DateOnly.FromDateTime(In(now, zone).DateTime).DayNumber;

    /// <summary>
    /// How to say the distance from now, as 0.x's <c>fmtAgo</c> did: under 45 seconds "just now", then minutes, then hours, then (calendar) days up to a week with yesterday and tomorrow by name, and older or further than a week the date.
    /// </summary>
    public static RelativeTime Relative(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        var seconds = (at - now).TotalSeconds;
        var abs = Math.Abs(seconds);
        var future = seconds > 0;
        if (abs < 45) return new(RelativeKind.Now, 0, false);
        if (abs < 3600)
        {
            var minutes = (int)Math.Round(abs / 60, MidpointRounding.AwayFromZero);
            return minutes >= 60 ? new(RelativeKind.Hours, 1, future) : new(RelativeKind.Minutes, minutes, future);
        }
        if (abs < 86400) return new(RelativeKind.Hours, (int)Math.Round(abs / 3600, MidpointRounding.AwayFromZero), future);
        if (abs >= 7 * 86400) return new(RelativeKind.Date, 0, future);
        var days = DayDiff(at, now, zone);
        return days switch { -1 => new(RelativeKind.Yesterday, 1, false), 1 => new(RelativeKind.Tomorrow, 1, true), 0 => new(RelativeKind.Hours, Math.Max(1, (int)Math.Round(abs / 3600)), future), _ => new(RelativeKind.Days, Math.Abs(days), days > 0) };
    }
}
