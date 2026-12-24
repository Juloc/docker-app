using System.Globalization;

namespace Base.Ui;

/// <summary>One entry of a day of an <see cref="Agenda"/>: its title, when it is ("09:00–10:30 · To-do", "all day": the page writes it), a category colour (0 to 9), where it leads, an optional icon name before the title and its <see cref="BlockState"/>.</summary>
public readonly record struct AgendaEntry(string Title, string When, int Cat = 0, string? Href = null, string? Mark = null, BlockState State = BlockState.Normal)
{
    /// <summary>The page behind <see cref="Href"/> opens as a dialog over this one (<see cref="LinkButton.Dialog"/>); without script it is a page of its own.</summary>
    public bool Dialog { get; init; }
}

/// <summary>One day of an <see cref="Agenda"/>: the day, its entries in the order to show and, perhaps, the page of the day (the weekday and date at the left are then a link).</summary>
public sealed record AgendaDay(DateOnly Day, IReadOnlyList<AgendaEntry> Entries, string? Href = null)
{
    /// <summary>Parts in the place of plain entries (the cards of a calendar of releases): they stand after them in columns as wide as a card needs, over the whole width.</summary>
    public IReadOnlyList<IComponent>? Cards { get; init; }

    /// <summary>What a day that is listed although it is empty says (today); a text key.</summary>
    public string? NoneKey { get; init; }
}

/// <summary>
/// Google's schedule view (<c>sched</c>): the days in order, a heading for each month, a row for each day with the weekday over a round date at the left (today filled in the accent) and the entries of that day at the right.
/// On a wide screen an entry is a row: a dot in its colour, the time, the title; on a phone it is a coloured plate with the title over the time. A page passes only the days that have entries. Server markup and style only, no script.
/// </summary>
public sealed class Agenda(string labelKey, DateOnly today, IReadOnlyList<AgendaDay> days) : IComponent
{
    private static readonly string[] WeekdayKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];
    private static readonly string[] MonthKeys = [.. Enumerable.Range(0, 13).Select(i => "day.mon." + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>A heading of the whole part ("21–27 December") in the place of the names of the months; null: a heading for each month; empty: none.</summary>
    public string? Title { get; init; }

    /// <summary>What it says when no day has an entry; a text key.</summary>
    public string? NoneKey { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Agenda.css");
        if (NoneKey is not null || days.Any(d => d.Cards is not null || d.NoneKey is not null)) h.Use("c/AgendaCards.css");
        h.Open(Tag.Section); h.Class("card"u8); h.Class("sched"u8); if (days.Any(d => d.Cards is not null)) h.Class("has-cards"u8); h.AttrT(Attr.AriaLabel, labelKey);
        if (Title is { Length: > 0 }) { h.Open(Tag.H2); h.Class("sm-title"u8); h.Text(Title); h.Close(Tag.H2); }
        var month = (Year: 0, Month: 0);
        foreach (var d in days)
        {
            if (Title is null && (d.Day.Year, d.Day.Month) != month)
            {
                month = (d.Day.Year, d.Day.Month);
                h.Open(Tag.H2); h.Class("sm-title"u8); h.T(MonthKeys[d.Day.Month]); h.Text(" "); h.Text(d.Day.Year.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.H2);
            }
            var isToday = d.Day == today;
            h.Open(Tag.Div); h.Class("srow"u8);
            h.Open(d.Href is null ? Tag.Div : Tag.A); h.Class("sd"u8); if (isToday) { h.Class("today"u8); h.Set(Attr.AriaCurrent, "date"); }
            if (d.Href is not null) h.Set(Attr.Href, d.Href);
            h.Open(Tag.Span); h.Class("sd-w"u8); h.T(WeekdayKeys[(((int)d.Day.DayOfWeek + 6) % 7) + 1]); h.Close(Tag.Span);
            h.Open(Tag.B); h.Class("sd-n"u8); h.Number(d.Day.Day); h.Close(Tag.B);
            h.Close(d.Href is null ? Tag.Div : Tag.A);
            h.Open(Tag.Div); h.Class("se-list"u8);
            foreach (var e in d.Entries)
            {
                h.Open(e.Href is null ? Tag.Div : Tag.A); h.Class("se"u8); h.Class(PartWords.Category(e.Cat)); TimeGrid.StateClass(ref h, e.State);
                if (e.Href is not null) h.Set(Attr.Href, e.Href);
                if (e is { Href: not null, Dialog: true }) TimeGrid.OpensDialog(ref h);
                h.Open(Tag.B); TimeGrid.Marks(ref h, e.Mark, e.State); h.Text(e.Title); TimeGrid.StateWord(ref h, e.State); h.Close(Tag.B);
                h.Open(Tag.Span); h.Text(e.When); h.Close(Tag.Span);
                h.Close(e.Href is null ? Tag.Div : Tag.A);
            }
            if (d.Cards is { Count: > 0 } cards) { h.Open(Tag.Div); h.Class("se-cards"u8); foreach (var c in cards) c.Write(ref h); h.Close(Tag.Div); }
            if (d.NoneKey is { } none && d.Entries.Count == 0 && d.Cards is not { Count: > 0 }) { h.Open(Tag.P); h.Class("se-none"u8); h.T(none); h.Close(Tag.P); }
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        if (days.Count == 0 && NoneKey is not null) { h.Open(Tag.P); h.Class("se-none"u8); h.T(NoneKey); h.Close(Tag.P); }
        h.Close(Tag.Section);
    }
}
