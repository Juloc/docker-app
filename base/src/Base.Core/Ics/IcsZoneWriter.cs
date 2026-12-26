using System.Globalization;
using System.Text;

namespace Base.Core.Ics;

/// <summary>
/// The VTIMEZONE of a zone, from the offsets .NET gives for it (not from its rule tables, which differ between systems): a pair of yearly rules when the changes of all the years in use follow one pattern, else every change by itself.
/// </summary>
internal static class IcsZoneWriter
{
    private const int MaxYears = 60;
    private static readonly string[] DayCodes = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    /// <summary>The name a zone is written under: its IANA name where .NET knows one for a Windows zone, else its id.</summary>
    public static string Name(TimeZoneInfo zone)
    {
        var id = !zone.HasIanaId && TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
        return new string([.. id.Where(c => !char.IsControl(c) && c != '"')]);
    }

    public static string Parameter(string id) => id.AsSpan().IndexOfAny(':', ';', ',') >= 0 ? "\"" + id + "\"" : id;

    /// <summary>One change: the wall-clock time in the offset before it.</summary>
    private readonly record struct Change(DateTime Local, TimeSpan From, TimeSpan To);

    public static void Write(StringBuilder sb, TimeZoneInfo zone, int firstYear, int lastYear)
    {
        var from = Math.Clamp(firstYear - 1, 1, 9990);
        var to = Math.Min(Math.Max(lastYear + 1, from + 4), from + MaxYears);
        var changes = Changes(zone, from, to);
        IcsWriter.Line(sb, "BEGIN:VTIMEZONE");
        IcsWriter.Line(sb, "TZID:" + IcsText.Escape(Name(zone)));
        if (changes.Count == 0)
        {
            var offset = At(zone, new DateTime(from, 1, 1, 12, 0, 0, DateTimeKind.Utc));
            Component(sb, false, new DateTime(Math.Min(from, 1970), 1, 1), offset, offset, null);
        }
        else if (Yearly(changes, from, to) is { } pair)
        {
            foreach (var (change, rule) in pair) Component(sb, change.To > change.From, change.Local, change.From, change.To, rule);
        }
        else
        {
            // the offset before the first change, then every change
            Component(sb, false, new DateTime(from, 1, 1), changes[0].From, changes[0].From, null);
            foreach (var change in changes) Component(sb, change.To > change.From, change.Local, change.From, change.To, null);
        }
        IcsWriter.Line(sb, "END:VTIMEZONE");
    }

    private static void Component(StringBuilder sb, bool daylight, DateTime start, TimeSpan from, TimeSpan to, string? rule)
    {
        var kind = daylight ? "DAYLIGHT" : "STANDARD";
        IcsWriter.Line(sb, "BEGIN:" + kind);
        IcsWriter.Line(sb, "DTSTART:" + start.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture));
        if (rule is not null) IcsWriter.Line(sb, "RRULE:" + rule);
        IcsWriter.Line(sb, "TZOFFSETFROM:" + Offset(from));
        IcsWriter.Line(sb, "TZOFFSETTO:" + Offset(to));
        IcsWriter.Line(sb, "END:" + kind);
    }

    private static string Offset(TimeSpan o) => (o < TimeSpan.Zero ? "-" : "+") + o.Duration().ToString("hhmm", CultureInfo.InvariantCulture);

    private static TimeSpan At(TimeZoneInfo zone, DateTime utc) => zone.GetUtcOffset(new DateTimeOffset(utc, TimeSpan.Zero));

    private static List<Change> Changes(TimeZoneInfo zone, int firstYear, int lastYear)
    {
        var list = new List<Change>();
        var t = new DateTime(firstYear, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(lastYear + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var offset = At(zone, t);
        while (t < end)
        {
            var next = t.AddDays(1);
            var after = At(zone, next);
            if (after != offset)
            {
                var (low, high) = (t, next);
                while (high - low > TimeSpan.FromMinutes(1))
                {
                    var middle = low.AddMinutes(Math.Floor((high - low).TotalMinutes / 2));
                    if (At(zone, middle) == offset) low = middle;
                    else high = middle;
                }
                list.Add(new(DateTime.SpecifyKind(high + offset, DateTimeKind.Unspecified), offset, after));
                offset = after;
            }
            t = next;
        }
        return list;
    }

    /// <summary>The two yearly rules, when every year has the same two changes on the same weekday of the same month at the same time.</summary>
    private static List<(Change First, string Rule)>? Yearly(List<Change> changes, int firstYear, int lastYear)
    {
        if (changes.Count != 2 * (lastYear - firstYear + 1)) return null;
        var result = new List<(Change, string)>();
        for (var half = 0; half < 2; half++)
        {
            var first = changes[half];
            var nth = (first.Local.Day - 1) / 7 + 1;
            var last = true;
            var same = true;
            for (var year = 0; year <= lastYear - firstYear; year++)
            {
                var c = changes[2 * year + half];
                if (c.Local.Year != firstYear + year || c.Local.Month != first.Local.Month || c.Local.DayOfWeek != first.Local.DayOfWeek || c.Local.TimeOfDay != first.Local.TimeOfDay
                    || c.From != first.From || c.To != first.To) return null;
                same &= (c.Local.Day - 1) / 7 + 1 == nth;
                last &= c.Local.Day + 7 > DateTime.DaysInMonth(c.Local.Year, c.Local.Month);
            }
            if (!last && (!same || nth > 4)) return null;
            result.Add((first, $"FREQ=YEARLY;BYMONTH={first.Local.Month.ToString(CultureInfo.InvariantCulture)};BYDAY={(last ? "-1" : nth.ToString(CultureInfo.InvariantCulture))}{DayCodes[(int)first.Local.DayOfWeek]}"));
        }
        return result;
    }
}
