namespace Base.Ui;

/// <summary>
/// The writers of the server's formats (<see cref="Format"/>): they format into a stack buffer and let the writer encode it, so a number or a time in a row costs nothing beyond its text. A time is wrapped in
/// <c>&lt;time datetime="..."&gt;</c> (UTC, to the second) so a script, a search engine or a reader that wants the moment has it, whatever the words say. The language is the request's, the zone and "now" are in <see cref="Html.Context"/>.
/// </summary>
public static class FormatWriters
{
    private static readonly Attr DateTimeAttr = Attr.Of("datetime");
    private static readonly string[] AgoKeys = ["fmt.ago.minute", "fmt.ago.hour", "fmt.ago.day"], InKeys = ["fmt.in.minute", "fmt.in.hour", "fmt.in.day"];

    /// <summary>A number with grouping and decimals: <c>1.234,5</c> (German) or <c>1,234.5</c>.</summary>
    public static void Num(this ref Html h, double value, int decimals = 0)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Number(b, value, decimals, h.Texts.Format)]);
    }

    /// <summary>A short number: <c>1.2K</c>, <c>12K</c>, <c>3.4M</c>.</summary>
    public static void Compact(this ref Html h, double value)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Compact(b, value, h.Texts.Format)]);
    }

    /// <summary>A size in bytes: <c>12 MB</c>.</summary>
    public static void Bytes(this ref Html h, long value)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Bytes(b, value, h.Texts.Format)]);
    }

    /// <summary>A fraction as a percentage: <c>0.125</c> is <c>12.5%</c> with one decimal.</summary>
    public static void Percent(this ref Html h, double fraction, int decimals = 0)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Percent(b, fraction, decimals, h.Texts.Format)]);
    }

    /// <summary>A rate of bytes per second: <c>12 MB/s</c>.</summary>
    public static void Rate(this ref Html h, double bytesPerSecond)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Rate(b, bytesPerSecond, h.Texts.Format)]);
    }

    /// <summary>A time span in its largest whole unit: <c>41 d</c> (German <c>41 Tg.</c>), <c>2 h</c>, <c>5 min</c>.</summary>
    public static void Duration(this ref Html h, TimeSpan span)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Duration(b, span, h.Texts.Format)]);
    }

    private static void OpenTime(ref Html h, DateTimeOffset at, bool withTitle)
    {
        Span<char> iso = stackalloc char[24];
        h.Open(Tag.Time);
        h.Set(DateTimeAttr, iso[..Format.Iso(iso, at)]);
        if (withTitle)
        {
            Span<char> full = stackalloc char[Format.BufferSize];
            h.Set(Attr.Title, full[..Format.DateTime(full, at, h.Context.Zone, h.Texts.Format)]);
        }
    }

    /// <summary>Date and time of day in the person's zone, as a <c>&lt;time&gt;</c>: <c>30.11.2026 14:05</c>.</summary>
    public static void At(this ref Html h, DateTimeOffset at)
    {
        OpenTime(ref h, at, false);
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.DateTime(b, at, h.Context.Zone, h.Texts.Format)]);
        h.Close(Tag.Time);
    }

    /// <summary>A moment in the family's one way (decision 522), as a <c>&lt;time&gt;</c>: <c>2 Dec 2026, 17:37</c>, <c>today 17:37</c>, <c>yesterday 17:37</c> (German <c>2. Dez. 2026, 17:37</c>, <c>heute 17:37</c>, <c>gestern 17:37</c>). <see cref="At"/> is the numeric form.</summary>
    public static void Stamp(this ref Html h, DateTimeOffset at)
    {
        OpenTime(ref h, at, false);
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Stamp(b, at, h.Context.Now, h.Context.Zone, h.Texts.Format)]);
        h.Close(Tag.Time);
    }

    /// <summary>The date alone, as a <c>&lt;time&gt;</c>.</summary>
    public static void On(this ref Html h, DateTimeOffset at)
    {
        OpenTime(ref h, at, false);
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Date(b, at, h.Context.Zone, h.Texts.Format)]);
        h.Close(Tag.Time);
    }

    /// <summary>The short date in words, as a <c>&lt;time&gt;</c> with the full time as its title: <c>Sun 22 Nov</c> (German <c>So., 22. Nov.</c>), the year only when it is not this year.</summary>
    public static void ShortDate(this ref Html h, DateTimeOffset at)
    {
        OpenTime(ref h, at, true);
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.ShortDate(b, at, h.Context.Now, h.Context.Zone, h.Texts.Format)]);
        h.Close(Tag.Time);
    }

    /// <summary>The day beside the name of its column (<see cref="Format.Column"/>): <c>Do, 24. Dez</c>.</summary>
    public static void ColumnDate(this ref Html h, DateOnly day)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Column(b, day, h.Texts.Format)]);
    }

    /// <summary>The short date of a calendar day (no zone: the day is the day), as a <c>&lt;time datetime="2026-11-22"&gt;</c>; "this year" is the year of now in the person's zone.</summary>
    public static void ShortDate(this ref Html h, DateOnly day)
    {
        Span<char> iso = stackalloc char[10];
        day.TryFormat(iso, out var len, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        h.Open(Tag.Time);
        h.Set(DateTimeAttr, iso[..len]);
        Span<char> b = stackalloc char[Format.BufferSize];
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(h.Context.Now, h.Context.Zone).DateTime);
        h.Text(b[..Format.ShortDate(b, day, today, h.Texts.Format)]);
        h.Close(Tag.Time);
    }

    /// <summary>The time of day alone (<c>14:05</c>), as a <c>&lt;time&gt;</c>.</summary>
    public static void Clock(this ref Html h, DateTimeOffset at)
    {
        OpenTime(ref h, at, false);
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Clock(b, at, h.Context.Zone)]);
        h.Close(Tag.Time);
    }

    /// <summary>The time of day with seconds (<c>14:05:09</c>), as a <c>&lt;time&gt;</c>.</summary>
    public static void ClockSeconds(this ref Html h, DateTimeOffset at)
    {
        OpenTime(ref h, at, false);
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.ClockSeconds(b, at, h.Context.Zone)]);
        h.Close(Tag.Time);
    }

    private static void DateText(ref Html h, DateTimeOffset at)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        h.Text(b[..Format.Date(b, at, h.Context.Zone, h.Texts.Format)]);
    }

    /// <summary>The day in words: today, yesterday, tomorrow, else the date. A <c>&lt;time&gt;</c> with the full time as its title.</summary>
    public static void DayName(this ref Html h, DateTimeOffset at)
    {
        OpenTime(ref h, at, true);
        switch (Format.DayDiff(at, h.Context.Now, h.Context.Zone))
        {
            case 0: h.T("fmt.today"); break;
            case -1: h.T("fmt.yesterday"); break;
            case 1: h.T("fmt.tomorrow"); break;
            default: DateText(ref h, at); break;
        }
        h.Close(Tag.Time);
    }

    /// <summary>The distance from now in words (<c>5 min ago</c>, <c>in 2 hours</c>, <c>yesterday</c>; a week or more: the date). A <c>&lt;time&gt;</c> with the full time as its title.</summary>
    public static void Ago(this ref Html h, DateTimeOffset at) => h.Ago(at, h.Context.Now);

    /// <summary>The same, measured from the given moment instead of the page's now (a part that is shown with a fixed moment, as the catalogue does).</summary>
    public static void Ago(this ref Html h, DateTimeOffset at, DateTimeOffset now)
    {
        OpenTime(ref h, at, true);
        var rel = Format.Relative(at, now, h.Context.Zone);
        switch (rel.Kind)
        {
            case RelativeKind.Now: h.T("fmt.now"); break;
            case RelativeKind.Minutes: h.Plural((rel.Future ? InKeys : AgoKeys)[0], rel.N); break;
            case RelativeKind.Hours: h.Plural((rel.Future ? InKeys : AgoKeys)[1], rel.N); break;
            case RelativeKind.Days: h.Plural((rel.Future ? InKeys : AgoKeys)[2], rel.N); break;
            case RelativeKind.Yesterday: h.T("fmt.yesterday"); break;
            case RelativeKind.Tomorrow: h.T("fmt.tomorrow"); break;
            default: DateText(ref h, at); break;
        }
        h.Close(Tag.Time);
    }
}
