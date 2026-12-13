namespace Base.Ui;

/// <summary>"Started 3 days ago" for a thing that runs, "Stopped" for one that does not; the time is written in the person's language and zone.</summary>
public sealed class StartedText(bool running, DateTimeOffset? at) : IComponent
{
    /// <summary>The moment taken as now, for a part shown with a fixed moment (the catalogue); the page's now when null.</summary>
    public DateTimeOffset? Now { get; init; }

    public void Write(ref Html h)
    {
        if (running && at is { } moment) { h.T("kit.started"); h.Text(" "); h.Ago(moment, Now ?? h.Context.Now); }
        else h.T("kit.stopped");
    }
}

/// <summary>The time of day of a moment, in the person's zone.</summary>
public sealed class ClockText(DateTimeOffset at) : IComponent
{
    public void Write(ref Html h) => h.Clock(at);
}

/// <summary>A moment as date and time of day, in the person's language and zone.</summary>
public sealed class Moment(DateTimeOffset at) : IComponent
{
    public void Write(ref Html h) => h.Stamp(at);
}

/// <summary>A count with its noun from the texts (<c>key.one</c> and <c>key.other</c>): "1 container", "3 containers".</summary>
public sealed class Counted(string key, int n) : IComponent
{
    public void Write(ref Html h) => h.Plural(key, n);
}

/// <summary>
/// The small bars of the last minutes (<c>bars</c>, the height a class <c>h-10</c> to <c>h-100</c> in steps of ten, because a page may not write a style): one bar per value, the oldest first, the last one marked. The scale is the highest value, or 10
/// when all are small, so a quiet thing does not look busy. Under a bar: how many steps ago it was, the last one "now" (<c>kit.bars.now</c>).
/// </summary>
public sealed class Bars(IReadOnlyList<double> values, string labelKey) : IComponent
{
    private static readonly string[] Heights = ["h-10", "h-10", "h-20", "h-30", "h-40", "h-50", "h-60", "h-70", "h-80", "h-90", "h-100"];

    /// <summary>The class of the height of a bar: its value on the scale of <paramref name="top"/>, in steps of ten, from <c>h-10</c> to <c>h-100</c>.</summary>
    public static string HeightClass(double value, double top) => Heights[(int)Math.Clamp(Math.Round(value / Math.Max(10, top) * 10), 0, 10)];

    public void Write(ref Html h)
    {
        var top = Math.Max(10, values.Count == 0 ? 0 : values.Max());
        h.Open(Tag.Div); h.Class("bars"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, labelKey);
        for (var i = 0; i < values.Count; i++)
        {
            var last = i == values.Count - 1;
            h.Open(Tag.Div); if (last) h.Class("now"u8);
            h.Open(Tag.I); h.Class(HeightClass(values[i], top)); h.Close(Tag.I);
            h.Open(Tag.Span);
            if (last) h.T("kit.bars.now"); else { h.Text("-"); h.Number(values.Count - 1 - i); }
            h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
