using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The days of a week or a month under each other, for a phone: each with its number and name and all its cards. The strip or the month above stays in view and its days are links to the anchors here; <c>b-releasedays</c> only opens the list at the chosen day,
/// scrolls gently and marks the day one is at. Without script the links still go there.
/// </summary>
internal static class ReleaseDaysList
{
    private static string Id(DateOnly day) => "day-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Anchor(DateOnly day) => "#" + Id(day);

    /// <summary>The day a press on <paramref name="day"/> goes to where empty days are left out: itself, else the next with a release, else the last one; null when there is none.</summary>
    public static DateOnly? Target(IReadOnlyList<ReleaseDate> days, DateOnly day)
    {
        DateOnly? last = null;
        foreach (var d in days) if (d.Releases.Count > 0) { last = d.Day; if (d.Day >= day) break; }
        return last;
    }

    public static void Write(ref Html h, IReadOnlyList<ReleaseDate> days, DateOnly today, bool small, bool empty)
    {
        foreach (var d in days)
        {
            if (d.Releases.Count == 0 && !empty) continue;
            h.Open(Tag.Section); h.Class("rk-under-day"u8); h.Set(Attr.Id, Id(d.Day));
            h.Open(Tag.H2); ReleaseParts.Number(ref h, d.Day, d.Day == today);
            h.Open(Tag.Span);
            if (d.Day == today) h.T("releases.list_today", "weekday", h.Plain(ReleaseParts.LongWeekday(d.Day))); else h.T(ReleaseParts.LongWeekday(d.Day));
            h.Close(Tag.Span);
            h.Close(Tag.H2);
            h.Open(Tag.Div); if (small) h.Class("rk-two"u8); else { h.Class("rk-one"u8); h.Class("rk-big"u8); }
            foreach (var c in d.Ordered()) c.Write(ref h, time: true, lazy: true);
            if (d.Releases.Count == 0) ReleaseParts.None(ref h, "releases.none_day");
            h.Close(Tag.Div);
            h.Close(Tag.Section);
        }
    }
}
