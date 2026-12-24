namespace Base.Ui;

/// <summary>
/// One day with everything that comes out: what has no time in a set-in tray on top ("in the course of the day"), then the times from left to right, each over its cards (on a phone under each other, the time at the left). Today has the line "Now HH:MM" before the first release still to come,
/// and at the end when none follows. With <see cref="Week"/> the strip of its week stands above it on a phone (<see cref="ReleaseStrip"/>).
/// </summary>
public sealed class ReleaseDay(ReleaseDate date, DateOnly today) : IComponent
{
    /// <summary>Up to so many releases a wide page shows the large card, so a quiet day does not leave the page empty.</summary>
    public const int Few = 10;

    /// <summary>The time now in the person's zone, for today's line; null: no line.</summary>
    public TimeOnly? Now { get; init; }

    /// <summary>The seven days of its week; null: no strip.</summary>
    public IReadOnlyList<ReleaseDate>? Week { get; init; }

    public void Write(ref Html h)
    {
        ReleaseParts.Use(ref h);
        h.Open(Tag.Div); h.Class("rk"u8); h.Class("rk-single"u8);
        if (Week is { } week) { h.Open(Tag.Div); h.Class("rk-phone"u8); new ReleaseStrip(week, date.Day, today).Write(ref h); h.Close(Tag.Div); }
        Body(ref h, date, today, Now);
        h.Close(Tag.Div);
    }

    // its name shows on a phone only, a wide page has it in its bar
    private static void Body(ref Html h, ReleaseDate date, DateOnly today, TimeOnly? now)
    {
        h.Open(Tag.Div); h.Class("rk-tag"u8); h.Class("rk-big"u8); if (date.Releases.Count <= Few) h.Class("rk-few"u8);
        h.Open(Tag.H2); ReleaseParts.DayName(ref h, date.Day, today); h.Close(Tag.H2);
        var all = date.Ordered();
        var first = all.FindIndex(r => r.Time is not null);
        var untimed = first < 0 ? all.Count : first;
        if (untimed > 0)
        {
            h.Open(Tag.Section); h.Class("rk-oben"u8);
            h.Open(Tag.P); h.T("releases.during"); h.Close(Tag.P);
            for (var i = 0; i < untimed; i++) all[i].Write(ref h, time: false);
            h.Close(Tag.Section);
        }
        if (untimed < all.Count)
        {
            h.Open(Tag.Section); h.Class("rk-lauf"u8);
            var line = date.Day == today ? now : null;
            for (var i = untimed; i < all.Count;)
            {
                var at = all[i].Time!.Value;
                if (line is { } before && at > before) { NowLine(ref h, before); line = null; }
                h.Open(Tag.Div); h.Class("rk-slot"u8);
                h.Open(Tag.Time); h.Text(ReleaseParts.Clock(at)); h.Close(Tag.Time);
                h.Open(Tag.Div); h.Class("rk-rei"u8);
                for (; i < all.Count && all[i].Time == at; i++) all[i].Write(ref h, time: false);
                h.Close(Tag.Div);
                h.Close(Tag.Div);
            }
            if (line is { } last) NowLine(ref h, last);
            h.Close(Tag.Section);
        }
        if (all.Count == 0) ReleaseParts.None(ref h, "releases.none_day");
        h.Close(Tag.Div);
    }

    private static void NowLine(ref Html h, TimeOnly now)
    {
        h.Open(Tag.Div); h.Class("rk-now"u8); h.T("releases.now", "time", ReleaseParts.Clock(now)); h.Close(Tag.Div);
    }
}
