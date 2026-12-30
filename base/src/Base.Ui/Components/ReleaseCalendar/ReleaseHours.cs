using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A week of releases as a board: a column for each day (today's tinted), the releases without a time in the first row, then one row for every hour in which anything comes out on any day, so the same hour stands at the same height on all days.
/// A cell shows at most <see cref="Most"/> cards, else one fewer and "+n more", which opens the day. Where the calendar has less than 900 px (a phone, a tablet beside a wide menu) the board gives way to the seven days under each other, with their strip in view above them (<see cref="ReleaseStrip"/>, <see cref="ReleaseDaysList"/>).
/// One page is one week, from the server; the script only moves the strip along.
/// </summary>
public sealed class ReleaseHours(IReadOnlyList<ReleaseDate> week, DateOnly today, DateOnly chosen) : IComponent
{
    public const int Most = 3;

    /// <summary>On a phone the days begin at the first one, not at the chosen one: for a calendar that was searched, so the search stays in view and no hit lies above it.</summary>
    public bool FromTop { get; init; }


    // the head row, the row without a time and its line, the 24 hours and the row that takes what is left: 28 at most
    private static readonly string[] Rows = [.. Enumerable.Range(0, 29).Select(i => "rk-r" + i.ToString(CultureInfo.InvariantCulture))];
    private static readonly string[] Totals = [.. Enumerable.Range(0, 29).Select(i => "rk-n" + i.ToString(CultureInfo.InvariantCulture))];

    public void Write(ref Html h)
    {
        ReleaseParts.Use(ref h);
        h.Open(Tag.Div); h.Class("rk"u8); h.Class("rk-week"u8);
        Board(ref h);
        h.Use("c/ReleaseDays.js"); h.Open(Tag.BReleaseDays); h.Class("rk-phone"u8); if (FromTop) h.Class("rk-from-top"u8);
        h.Open(Tag.Div); h.Class("rk-stick"u8); new ReleaseStrip(week, chosen, today) { Jump = true }.Write(ref h); h.Close(Tag.Div);
        ReleaseDaysList.Write(ref h, week, today, small: true, empty: true);
        h.Close(Tag.BReleaseDays);
        h.Close(Tag.Div);
    }

    private void Board(ref Html h)
    {
        var days = week.Select(d => d.Ordered()).ToList();
        var hours = days.SelectMany(d => d).Where(r => r.Time is not null).Select(r => r.Time!.Value.Hour).Distinct().Order().ToList();
        var untimed = days.Any(d => d.Any(r => r.Time is null));
        var empty = !untimed && hours.Count == 0;
        var total = 1 + (untimed ? 2 : 0) + hours.Count + (empty ? 1 : 0) + 1;

        h.Open(Tag.Div); h.Class("rk-wo"u8); h.Class(Totals[total]);
        for (var i = 0; i < week.Count; i++) { h.Open(Tag.Span); h.Class("rk-sp"u8); h.Class(ReleaseParts.Columns[i + 2]); if (week[i].Day == today) h.Class("today"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }
        for (var i = 0; i < week.Count; i++)
        {
            h.Open(Tag.H2); h.Class("rk-head"u8); h.Class(ReleaseParts.Columns[i + 2]); h.Class(Rows[1]); if (week[i].Day == today) h.Set(Attr.AriaCurrent, "date");
            ReleaseParts.Number(ref h, week[i].Day, week[i].Day == today);
            h.Open(Tag.Span); h.Class("rk-wt"u8); h.Class("rk-long"u8); h.T(ReleaseParts.LongWeekday(week[i].Day)); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("rk-wt"u8); h.Class("rk-short"u8); ReleaseParts.ShortWeekdayWord(ref h, week[i].Day); h.Close(Tag.Span);
            h.Close(Tag.H2);
        }
        var row = 2;
        if (untimed)
        {
            h.Open(Tag.Div); h.Class("rk-oz"u8); h.Class(Rows[row]); h.T("releases.untimed"); h.Close(Tag.Div);
            Cells(ref h, days, row++, null);
            h.Open(Tag.Div); h.Class("rk-li"u8); h.Class(Rows[row++]); h.Close(Tag.Div);
        }
        foreach (var hour in hours)
        {
            h.Open(Tag.Div); h.Class("rk-hour"u8); h.Class(Rows[row]); h.Text(hour.ToString("00", CultureInfo.InvariantCulture) + ":00"); h.Close(Tag.Div);
            Cells(ref h, days, row++, hour);
        }
        if (empty) ReleaseParts.None(ref h, "releases.none_week", Rows[row]);
        h.Close(Tag.Div);
    }

    // the cells of one row; hour null: the releases without a time
    private void Cells(ref Html h, List<List<ReleaseCard>> days, int row, int? hour)
    {
        for (var i = 0; i < week.Count; i++)
        {
            var cards = days[i].Where(r => r.Time?.Hour == hour).ToList();
            if (cards.Count == 0) continue;
            var shown = cards.Count > Most ? Most - 1 : cards.Count;
            h.Open(Tag.Div); h.Class("rk-ze"u8); h.Class(ReleaseParts.Columns[i + 2]); h.Class(Rows[row]);
            for (var c = 0; c < shown; c++) cards[c].Write(ref h, time: true);
            if (cards.Count > shown) ReleaseParts.More(ref h, cards.Count - shown, week[i].Href);
            h.Close(Tag.Div);
        }
    }
}
