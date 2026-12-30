namespace Base.Ui;

/// <summary>
/// A month of releases: raised days on a set-in board. Wide, a day shows its number (to the view of that day) and up to <see cref="Most"/> small tiles with cover, title, the sign of the state, the time and what comes out, each a link to the title; "+n more" in its head counts the rest. Where the calendar has less than 900 px (a phone, a tablet beside a wide menu)
/// the month is a small board of keys that stays in view: the number, how many come out, the stronger the colour the more; a press goes to that day in the list of every day with a release below (<see cref="ReleaseDaysList"/>). <paramref name="days"/> holds every day of the month, also an empty one; <paramref name="chosen"/> is a day of that month.
/// Days of the months before and after that fill its first and last week stand faint in their places with what comes out on them; on a phone a press on one opens its own month (<see cref="ReleaseDate.PickHref"/>).
/// </summary>
public sealed class ReleaseMonthBoard(IReadOnlyList<ReleaseDate> days, DateOnly today, DateOnly chosen) : IComponent
{
    public const int Most = 3;

    /// <summary>On a phone the days begin at the first one, not at the chosen one: for a calendar that was searched, so the search stays in view and no hit lies above it.</summary>
    public bool FromTop { get; init; }

    // how much comes out on a day against the fullest day of the month, as the strength of its key's colour
    private static readonly string[] Depths = ["rk-q1", "rk-q2", "rk-q3", "rk-q4"];

    private bool Own(ReleaseDate d) => d.Day.Month == chosen.Month && d.Day.Year == chosen.Year;

    public void Write(ref Html h)
    {
        ReleaseDate[] month = [.. days.Where(Own)];
        ReleaseParts.Use(ref h);
        h.Open(Tag.Div); h.Class("rk"u8); h.Class("rk-month"u8);
        h.Use("c/ReleaseDays.js"); h.Open(Tag.BReleaseDays); if (FromTop) h.Class("rk-from-top"u8);
        h.Open(Tag.Div); h.Class("rk-stick"u8);
        h.Open(Tag.Div); h.Class("rk-mon"u8);
        var monday = days[0].Day.AddDays(1 - ReleaseParts.Weekday(days[0].Day));
        for (var i = 0; i < 7; i++) { h.Open(Tag.Span); h.Class("rk-wd"u8); h.Set(Attr.AriaHidden, "true"); ReleaseParts.ShortWeekdayWord(ref h, monday.AddDays(i)); h.Close(Tag.Span); }
        foreach (var d in days) Cell(ref h, d, month);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        if (month.All(d => d.Releases.Count == 0)) ReleaseParts.None(ref h, "releases.none_month");
        h.Open(Tag.Div); h.Class("rk-phone"u8);
        ReleaseDaysList.Write(ref h, month, today, small: false, empty: false);
        h.Close(Tag.Div);
        h.Close(Tag.BReleaseDays);
        h.Close(Tag.Div);
    }

    private void Cell(ref Html h, ReleaseDate d, ReleaseDate[] month)
    {
        var cards = d.Ordered();
        var isToday = d.Day == today;
        var own = Own(d);
        var most = month.Max(m => m.Releases.Count);
        h.Open(Tag.Section); h.Class("rk-ta"u8); if (isToday) h.Class("today"u8); if (!own) h.Class("other"u8); if (d == days[0]) h.Class(ReleaseParts.Columns[ReleaseParts.Weekday(d.Day)]);

        h.Open(Tag.A); h.Class("rk-k"u8); h.Set(Attr.Href, d.Href); if (isToday) h.Set(Attr.AriaCurrent, "date");
        ReleaseParts.Number(ref h, d.Day, isToday);
        if (cards.Count > Most) { h.Open(Tag.Small); h.T("releases.more", ("n", cards.Count - Most)); h.Close(Tag.Small); }
        h.Close(Tag.A);

        foreach (var c in cards.Take(Most))
        {
            h.Open(Tag.A); h.Class("rk-tz"u8); h.Set(Attr.Href, c.Href); h.Set(Attr.Title, c.Title);
            ReleaseParts.Picture(ref h, c.Image, c.KindIcon, lazy: true);
            h.Open(Tag.Span); h.Class("rk-words"u8);
            h.Open(Tag.B); h.Class("rk-name"u8); h.Text(c.Title); h.Close(Tag.B);
            c.Under(ref h, time: true);
            h.Close(Tag.Span);
            h.Close(Tag.A);
        }

        // the key of a phone; a month without any release has nowhere to go
        h.Open(Tag.A); h.Class("rk-pick"u8); if (own && cards.Count > 0) h.Class(Depths[(cards.Count * Depths.Length + most - 1) / most - 1]);
        if (!own) h.Set(Attr.Href, d.PickHref);
        else if (ReleaseDaysList.Target(month, d.Day) is { } to) h.Set(Attr.Href, ReleaseDaysList.Anchor(to));
        if (d.Day == chosen) h.Set(Attr.AriaCurrent, "date");
        ReleaseParts.Number(ref h, d.Day, false);
        if (cards.Count > 0)
        {
            h.Open(Tag.Small); h.Set(Attr.AriaHidden, "true"); h.Number(cards.Count); h.Close(Tag.Small);
            h.Open(Tag.Span); h.Class("sr-only"u8); h.Plural("releases.count", cards.Count); h.Close(Tag.Span);
        }
        h.Close(Tag.A);

        h.Close(Tag.Section);
    }
}
