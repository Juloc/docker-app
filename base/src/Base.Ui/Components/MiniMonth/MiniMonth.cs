using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A small month (decision 910), as beside Google's calendar: the title with back and forward, seven columns (Monday first unless the page says otherwise), 26 px round days. Today is a filled circle in the accent, the shown day or
/// range (<see cref="Shown"/>) is marked softly, a day in <see cref="Dots"/> has a dot; always six weeks, the days of the months before and after are pale. Every day and both arrows are links the page gives, so
/// no script is needed.
/// </summary>
/// <param name="month">Any day of the month to show.</param>
/// <param name="today">The person's today.</param>
/// <param name="dayHref">The address of a day.</param>
/// <param name="previousHref">The address that shows the month before.</param>
/// <param name="nextHref">The address that shows the month after.</param>
public sealed class MiniMonth(DateOnly month, DateOnly today, Func<DateOnly, string> dayHref, string previousHref, string nextHref) : IComponent
{
    /// <summary>The first column; Monday by default.</summary>
    public DayOfWeek FirstDay { get; init; } = DayOfWeek.Monday;

    /// <summary>The day (both the same) or the range the page shows, both ends included; null for none.</summary>
    public (DateOnly From, DateOnly To)? Shown { get; init; }

    /// <summary>The days with entries (from one query of the page); null for none.</summary>
    public IReadOnlySet<DateOnly>? Dots { get; init; }

    /// <summary>The colours of the entries of a day, as category numbers (0 to 9): up to three small dots side by side under the number, no more and no "+". A day in here has these dots instead of the one of the set of days.</summary>
    public IReadOnlyDictionary<DateOnly, IReadOnlyList<int>>? Colours { get; init; }

    private static readonly string[] MonthKeys = [.. Enumerable.Range(0, 13).Select(i => "day.mon." + i.ToString(CultureInfo.InvariantCulture))];
    private static readonly string[] LetterKeys = [.. Enumerable.Range(0, 8).Select(i => "year.wd." + i.ToString(CultureInfo.InvariantCulture))];

    public void Write(ref Html h) => Write(ref h, "");

    /// <summary>With a fragment on the two arrows, so a sheet can open again on the page an arrow leads to (CalendarTop.js).</summary>
    internal void Write(ref Html h, string arrowFragment)
    {
        h.Use("c/MiniMonth.css");
        var first = new DateOnly(month.Year, month.Month, 1);
        var lead = ((int)first.DayOfWeek - (int)FirstDay + 7) % 7;
        const int count = 42;           // always six weeks: the month never changes its height, so the arrows and what stands below stay where they are

        h.Open(Tag.Div); h.Class("minimonth"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "minimonth.label");
        h.Open(Tag.Div); h.Class("mm-h"u8);
        h.Open(Tag.B); h.T(MonthKeys[first.Month]); h.Text(" "); h.Number(first.Year); h.Close(Tag.B);
        Arrow(ref h, previousHref + arrowFragment, "minimonth.previous", Ic.Left);
        Arrow(ref h, nextHref + arrowFragment, "minimonth.next", Ic.Right);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("mm-g"u8);
        for (var i = 0; i < 7; i++)
        {
            var wd = ((int)FirstDay + i + 6) % 7 + 1;                       // 1 Monday ... 7 Sunday
            h.Open(Tag.Span); h.Class("mm-w"u8); h.Set(Attr.AriaHidden, "true"); h.T(LetterKeys[wd]); h.Close(Tag.Span);
        }
        // the first and last days a DateOnly can hold have no neighbours: an empty cell there
        var start = first.DayNumber - lead;
        for (var i = 0; i < count; i++)
        {
            var number = start + i;
            if (number < DateOnly.MinValue.DayNumber || number > DateOnly.MaxValue.DayNumber) { h.Open(Tag.Span); h.Class("mm-d"u8); h.Close(Tag.Span); continue; }
            Day(ref h, DateOnly.FromDayNumber(number), first.Month);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private void Day(ref Html h, DateOnly day, int shownMonth)
    {
        var isToday = day == today;
        var colours = Colours?.GetValueOrDefault(day) is { Count: > 0 } own ? own : null;
        var dot = colours is not null || Dots?.Contains(day) == true;
        h.Open(Tag.A); h.Class("mm-d"u8);
        if (day.Month != shownMonth) h.Class("out"u8);
        if (Shown is { } s && day >= s.From && day <= s.To) h.Class("sel"u8);
        if (isToday) h.Class("today"u8);
        if (dot && colours is null) h.Class("marked"u8);
        if (isToday) h.Set(Attr.AriaCurrent, "date");
        h.Set(Attr.Href, dayHref(day));
        h.Number(day.Day);
        if (colours is not null) Dots3(ref h, colours);
        // the number alone says too little to a screen reader: the month, and that it has entries
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" "); h.T(MonthKeys[day.Month]);
        if (dot) { h.Text(" ("); h.T("year.busy"); h.Text(")"); }
        h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    // the dots of a day in the colours of its entries, at most three, side by side
    internal static void Dots3(ref Html h, IReadOnlyList<int> colours)
    {
        h.Open(Tag.Span); h.Class("day-dots"u8); h.Set(Attr.AriaHidden, "true");
        for (var i = 0; i < Math.Min(3, colours.Count); i++) { h.Open(Tag.I); h.Class(PartWords.Category(colours[i])); h.Close(Tag.I); }
        h.Close(Tag.Span);
    }

    private static void Arrow(ref Html h, string href, string labelKey, string icon)
    {
        h.Open(Tag.A); h.Class("mm-a"u8); h.Set(Attr.Href, href); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.A);
    }
}
