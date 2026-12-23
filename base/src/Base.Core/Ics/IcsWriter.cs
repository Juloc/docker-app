using System.Globalization;
using System.Text;

namespace Base.Core.Ics;

/// <param name="ProdId">PRODID: who wrote the file, e.g. "-//Example//Calendar//EN".</param>
/// <param name="Stamp">DTSTAMP: now, from the app's TimeProvider.</param>
public sealed record IcsWriteOptions(string ProdId, DateTimeOffset Stamp)
{
    /// <summary>METHOD, e.g. PUBLISH; null writes none.</summary>
    public string? Method { get; init; }
    /// <summary>The calendar's name (NAME and X-WR-CALNAME).</summary>
    public string? Name { get; init; }
}

/// <summary>
/// The one writer of calendar files (RFC 5545), for Google, Apple and Outlook: CRLF, lines folded at 75 octets without splitting a character, texts escaped, a VTIMEZONE from .NET's own zone data for every zone used. What <see cref="IcsReader"/>
/// reads is written so that it reads the same again. An event without a UID gets one made from its start and place in the list.
/// </summary>
public static class IcsWriter
{
    private const int FoldAt = 75;

    public static string Write(IEnumerable<IcsEvent> events, IcsWriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(options);
        var list = events.ToList();
        var sb = new StringBuilder();
        Line(sb, "BEGIN:VCALENDAR");
        Line(sb, "VERSION:2.0");
        Line(sb, "PRODID:" + Value(options.ProdId));
        Line(sb, "CALSCALE:GREGORIAN");
        if (options.Method is { } method && method.Length > 0 && method.All(c => char.IsAsciiLetter(c) || c == '-')) Line(sb, "METHOD:" + method.ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(options.Name))
        {
            Line(sb, "NAME:" + Value(options.Name));
            Line(sb, "X-WR-CALNAME:" + Value(options.Name));
        }
        foreach (var (zone, first, last) in Zones(list)) IcsZoneWriter.Write(sb, zone, first, last);
        for (var i = 0; i < list.Count; i++) Event(sb, list[i], i, options.Stamp);
        Line(sb, "END:VCALENDAR");
        return sb.ToString();
    }

    /// <summary>The zones the events name, each with the first and last year it is used in.</summary>
    private static IEnumerable<(TimeZoneInfo Zone, int First, int Last)> Zones(List<IcsEvent> events)
    {
        var zones = new SortedDictionary<string, (TimeZoneInfo Zone, int First, int Last)>(StringComparer.Ordinal);
        void Use(IcsTime? t)
        {
            if (t is not { Kind: IcsTimeKind.Zoned }) return;
            var id = IcsZoneWriter.Name(t.Zone);
            zones[id] = zones.TryGetValue(id, out var z) ? (z.Zone, Math.Min(z.First, t.Local.Year), Math.Max(z.Last, t.Local.Year)) : (t.Zone, t.Local.Year, t.Local.Year);
        }
        foreach (var e in events)
        {
            Use(e.Start);
            Use(e.End);
            Use(e.RecurrenceId);
            foreach (var t in e.ExDates) Use(t);
            foreach (var t in e.RDates) Use(t);
        }
        return zones.Values;
    }

    private static void Event(StringBuilder sb, IcsEvent e, int index, DateTimeOffset stamp)
    {
        Line(sb, "BEGIN:VEVENT");
        Line(sb, "UID:" + (e.Uid.Length > 0 ? Value(e.Uid) : $"noid-{e.Start.Local.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)}-{index.ToString(CultureInfo.InvariantCulture)}"));
        Line(sb, "DTSTAMP:" + Utc(stamp));
        if (e.Sequence > 0) Line(sb, "SEQUENCE:" + e.Sequence.ToString(CultureInfo.InvariantCulture));
        if (e.RecurrenceId is { } rid) Time(sb, "RECURRENCE-ID" + (e.ThisAndFuture ? ";RANGE=THISANDFUTURE" : ""), [rid]);
        Time(sb, "DTSTART", [e.Start]);
        Time(sb, "DTEND", [e.End]);
        if (e.Rule is { } rule) Line(sb, "RRULE:" + RuleFor(rule, e.Start));
        // one line for each kind and zone
        foreach (var (name, times) in new[] { ("RDATE", e.RDates), ("EXDATE", e.ExDates) })
            foreach (var group in times.GroupBy(t => (t.Kind, Zone: t.Kind == IcsTimeKind.Zoned ? IcsZoneWriter.Name(t.Zone) : "")))
                Time(sb, name, [.. group]);
        Text(sb, "SUMMARY", e.Summary);
        Text(sb, "DESCRIPTION", e.Description, lines: true);
        Text(sb, "LOCATION", e.Location);
        if (e.Url is { Length: > 0 } url) Line(sb, "URL:" + IcsText.Clean(url, int.MaxValue));
        if (e.Status != IcsStatus.None) Line(sb, "STATUS:" + e.Status.ToString().ToUpperInvariant());
        if (e.Free) Line(sb, "TRANSP:TRANSPARENT");
        if (e.Class != IcsClass.None) Line(sb, "CLASS:" + e.Class.ToString().ToUpperInvariant());
        if (e.Categories.Count > 0) Line(sb, "CATEGORIES:" + string.Join(',', e.Categories.Select(Value)));
        if (e.LastModified is { } modified) Line(sb, "LAST-MODIFIED:" + Utc(modified));
        foreach (var minutes in e.AlarmMinutes)
        {
            Line(sb, "BEGIN:VALARM");
            Line(sb, "ACTION:DISPLAY");
            Line(sb, "DESCRIPTION:" + (e.Summary.Length > 0 ? Value(e.Summary) : "Reminder"));
            Line(sb, "TRIGGER:" + (minutes > 0 ? "-" : "") + "PT" + Math.Abs((long)minutes).ToString(CultureInfo.InvariantCulture) + "M");
            Line(sb, "END:VALARM");
        }
        Line(sb, "END:VEVENT");
    }

    /// <summary>The rule's UNTIL in the kind of the start, as RFC 5545 wants it and Google insists: a date for a date, for a time of a zone the end of that day in UTC.</summary>
    private static string RuleFor(IcsRule rule, IcsTime start)
    {
        if (rule.Until is not { } until || (start.Kind == IcsTimeKind.Date) == (rule.UntilKind == IcsTimeKind.Date)) return rule.Text;
        var text = start.Kind == IcsTimeKind.Date ? until.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : start.Kind == IcsTimeKind.Floating ? until.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "T235959"
            : Utc(IcsTime.Zoned(until.Date.Add(new TimeSpan(23, 59, 59)), start.Zone).ToInstant());
        return string.Join(';', rule.Text.Split(';').Select(p => p.StartsWith("UNTIL=", StringComparison.Ordinal) ? "UNTIL=" + text : p));
    }

    private static string Value(string text) => IcsText.Escape(IcsText.Clean(text, int.MaxValue, keepLines: true));

    private static void Text(StringBuilder sb, string name, string? text, bool lines = false)
    {
        if (IcsText.Clean(text, int.MaxValue, lines) is { Length: > 0 } clean) Line(sb, name + ":" + IcsText.Escape(clean));
    }

    private static string Utc(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    /// <summary>The times of one line: all of one kind and zone.</summary>
    private static void Time(StringBuilder sb, string name, IReadOnlyList<IcsTime> times)
    {
        var first = times[0];
        var (parameter, format) = first.Kind switch
        {
            IcsTimeKind.Date => (";VALUE=DATE", "yyyyMMdd"),
            IcsTimeKind.Utc => ("", "yyyyMMdd'T'HHmmss'Z'"),
            IcsTimeKind.Zoned => (";TZID=" + IcsZoneWriter.Parameter(IcsZoneWriter.Name(first.Zone)), "yyyyMMdd'T'HHmmss"),
            _ => ("", "yyyyMMdd'T'HHmmss"),
        };
        Line(sb, name + parameter + ":" + string.Join(',', times.Select(t => t.Local.ToString(format, CultureInfo.InvariantCulture))));
    }

    /// <summary>Writes one content line, folded: at most 75 octets a line, the space of a continuation counted, a character never split.</summary>
    internal static void Line(StringBuilder sb, string line)
    {
        var used = 0;
        Span<char> chars = stackalloc char[2];
        foreach (var rune in line.EnumerateRunes())
        {
            if (used + rune.Utf8SequenceLength > FoldAt)
            {
                sb.Append("\r\n ");
                used = 1;
            }
            sb.Append(chars[..rune.EncodeToUtf16(chars)]);
            used += rune.Utf8SequenceLength;
        }
        sb.Append("\r\n");
    }
}
