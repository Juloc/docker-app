namespace Base.Ui;

/// <summary>
/// The seven days of a week in a set-in row, for a phone: the weekday, the number (today's in the accent) and how many releases come out; the chosen day is a raised key. Each day is a link to <see cref="ReleaseDate.PickHref"/>, so a press loads that day without script;
/// with <see cref="Jump"/> it goes to that day further down on the same page (<see cref="ReleaseDaysList"/>).
/// </summary>
public sealed class ReleaseStrip(IReadOnlyList<ReleaseDate> week, DateOnly chosen, DateOnly today) : IComponent
{
    /// <summary>The days stand under each other on this page: a press goes there instead of loading the day.</summary>
    public bool Jump { get; init; }

    public void Write(ref Html h)
    {
        ReleaseParts.Use(ref h);
        h.Open(Tag.Nav); h.Class("rk-strip"u8); h.AttrT(Attr.AriaLabel, "releases.week_label");
        foreach (var d in week)
        {
            h.Open(Tag.A); if (d.Day == today) h.Class("today"u8); h.Set(Attr.Href, Jump ? ReleaseDaysList.Anchor(d.Day) : d.PickHref); if (d.Day == chosen) h.Set(Attr.AriaCurrent, "date");
            h.Open(Tag.Span); ReleaseParts.ShortWeekdayWord(ref h, d.Day); h.Close(Tag.Span);
            h.Open(Tag.B); h.Number(d.Day.Day); h.Close(Tag.B);
            h.Open(Tag.Span); h.Class("rk-count"u8); h.Set(Attr.AriaHidden, "true"); if (d.Releases.Count > 0) h.Number(d.Releases.Count); h.Close(Tag.Span);
            if (d.Releases.Count > 0) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Plural("releases.count", d.Releases.Count); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        h.Close(Tag.Nav);
    }
}
