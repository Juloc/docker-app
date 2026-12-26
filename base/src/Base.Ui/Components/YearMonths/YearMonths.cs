using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A year as twelve small months (<c>ygrid12</c>), like Google's year view: each month a small card with its name and seven columns of days (the person's first day of the week, Monday unless the page says otherwise); a day with entries
/// (<paramref name="busy"/>) has a dot, today is a filled circle in the accent, and every day is a link (<paramref name="hrefFor"/>, usually the page of that day). The page passes the days that have entries from one query for the year.
/// Server markup and style only, no script; the months wrap from four across to two on a phone.
/// </summary>
public sealed class YearMonths(string labelKey, int year, DateOnly today, IReadOnlySet<DateOnly> busy, Func<DateOnly, string> hrefFor) : IComponent
{
    /// <summary>The first column; Monday by default.</summary>
    public DayOfWeek FirstDay { get; init; } = DayOfWeek.Monday;

    /// <summary>The colours of the entries of a day, as category numbers (0 to 9): up to three small dots side by side under the number, no more and no "+". A day in here has these dots instead of the one of the set of days.</summary>
    public IReadOnlyDictionary<DateOnly, IReadOnlyList<int>>? Colours { get; init; }

    private static readonly string[] MonthKeys = [.. Enumerable.Range(0, 13).Select(i => "day.mon." + i.ToString(CultureInfo.InvariantCulture))];
    private static readonly string[] LetterKeys = [.. Enumerable.Range(0, 8).Select(i => "year.wd." + i.ToString(CultureInfo.InvariantCulture))];

    public void Write(ref Html h)
    {
        h.Use("c/YearMonths.css");
        var y = Math.Clamp(year, 1, 9999);
        h.Open(Tag.Div); h.Class("ygrid12"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        for (var m = 1; m <= 12; m++) WriteMonth(ref h, y, m);
        h.Close(Tag.Div);
    }

    private void WriteMonth(ref Html h, int y, int m)
    {
        var first = new DateOnly(y, m, 1);
        var lead = ((int)first.DayOfWeek - (int)FirstDay + 7) % 7;
        h.Open(Tag.Section); h.Class("card"u8); h.Class("ym"u8);
        h.Open(Tag.H2); h.Class("ym-t"u8); h.T(MonthKeys[m]); h.Close(Tag.H2);
        h.Open(Tag.Div); h.Class("ym-g"u8);
        for (var i = 0; i < 7; i++)
        {
            var wd = ((int)FirstDay + i + 6) % 7 + 1;                       // 1 Monday ... 7 Sunday
            h.Open(Tag.Span); h.Class("ym-w"u8); h.Set(Attr.AriaHidden, "true"); h.T(LetterKeys[wd]); h.Close(Tag.Span);
        }
        for (var i = 0; i < lead; i++) { h.Open(Tag.Span); h.Class("ym-d"u8); h.Class("out"u8); h.Close(Tag.Span); }
        var days = DateTime.DaysInMonth(y, m);
        for (var d = 1; d <= days; d++)
        {
            var day = new DateOnly(y, m, d);
            var isToday = day == today;
            var colours = Colours?.GetValueOrDefault(day) is { Count: > 0 } own ? own : null;
            var has = colours is not null || busy.Contains(day);
            h.Open(Tag.A); h.Class("ym-d"u8); if (isToday) h.Class("today"u8); if (has && colours is null) h.Class("busy"u8);
            if (isToday) h.Set(Attr.AriaCurrent, "date");
            h.Set(Attr.Href, hrefFor(day));
            h.Number(d);
            if (colours is not null) MiniMonth.Dots3(ref h, colours);
            if (has) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" ("); h.T("year.busy"); h.Text(")"); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}
