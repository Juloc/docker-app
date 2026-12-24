using System.Globalization;

namespace Base.Ui;

/// <summary>
/// One entry of a day as a chip of the month grid: a short text and whether it is done or past (set quiet). With a <paramref name="Cat"/> (any whole number, a category colour modulo ten) the chip is a small plate in that colour with
/// the 3D edges of the time blocks; a muted one is then pale instead of struck through.
/// </summary>
public readonly record struct MonthChip(string Text, bool Muted = false, int? Cat = null);

/// <summary>
/// What one day of a <see cref="MonthGrid"/> holds: how many entries there are in all, the first few as chips (the page cuts the list; the grid shows <see cref="MonthGrid.MaxChips"/> of them and "+n"), and where the day leads.
/// </summary>
public sealed record MonthDay(int Total, IReadOnlyList<MonthChip> Chips, string? Href = null)
{
    /// <summary>Small covers in the place of chips (a calendar of releases), each its own link; the page cuts the list to what one line of a day holds (three), "+n" and the number of the day lead to <c>Href</c>. On a phone the day is its number and the count.</summary>
    public IReadOnlyList<MonthCover>? Covers { get; init; }
}

/// <summary>A small cover on a day of a <see cref="MonthGrid"/>: its words (the tooltip and the name of the link), where it leads, the picture (null: a quiet tile with <paramref name="KindIcon"/>) and its state as a small mark in the corner, as on a <see cref="MediaCard"/>.</summary>
public readonly record struct MonthCover(string Title, string Href, string? Image, string KindIcon = Ic.Film, MediaAvailability State = MediaAvailability.None);

/// <summary>
/// The month as a grid (decision 413, KIT-02): weeks in rows, seven days across, the person's first day of the week (Monday unless the page says otherwise), today marked, the days of the neighbouring months quiet and empty (<see cref="Neighbours"/>: with their entries, paler). Every day that has
/// entries shows a few chips and a count and is a link (<see cref="MonthDay.Href"/>, usually the anchor of that day in a <see cref="DayList{TRow}"/> beside it); a day without entries is a link to <see cref="Add"/> when the page gives one, so a click
/// on the day starts a new entry. The month itself is chosen with a <see cref="PeriodStepper"/> above it: the grid is only the picture of the period it is given. It is a real table, so it reads without style or script (PAGE-01); on a phone the
/// chips give way to the count (a dot with a number), but chips with a category colour stay, tiny (the first <see cref="MaxChips"/> and "+n"), as in a calendar. The grid writes no style attribute and loads no script. The days are the page's data: one query for the month, passed as a dictionary.
/// </summary>
public sealed class MonthGrid(string labelKey, Period month, DateOnly today, IReadOnlyDictionary<DateOnly, MonthDay> days) : IComponent
{
    /// <summary>The first column; Monday by default (the base has no setting for the first day of the week yet, so a page that knows the person's choice passes it).</summary>
    public DayOfWeek FirstDay { get; init; } = DayOfWeek.Monday;

    /// <summary>How many chips a day shows before "+n"; two fit a day of a wide screen. A coloured grid on a tall window shows as many more of the page's chips as fit whole (up to ten), with the rest in "+n".</summary>
    public int MaxChips { get; init; } = 2;

    /// <summary>The address a day without entries leads to (a new entry for that day); null for no link.</summary>
    public Func<DateOnly, string>? Add { get; init; }

    /// <summary>The day's page (<see cref="MonthDay.Href"/>) opens as a dialog over the page; without script it is a page.</summary>
    public bool DayDialog { get; init; }

    /// <summary>The days of the neighbouring months that fill the first and the last week are drawn with their entries, paler, and are links like the others; <c>false</c> (the default) leaves them empty. The page passes these days too
    /// (<see cref="Weeks"/> names the first and the last).</summary>
    public bool Neighbours { get; init; }

    /// <summary>The first and the last day of the weeks a grid of <paramref name="month"/> draws.</summary>
    public static (DateOnly From, DateOnly To) Weeks(Period month, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        var from = month.From.AddDays(-(((int)month.From.DayOfWeek - (int)firstDay + 7) % 7));
        return (from, from.AddDays((month.To.DayNumber - from.DayNumber) / 7 * 7 + 6));
    }

    // the most chips a tall day can show; the classes of the extra chips and of the "+n" of each count
    private const int TallChips = 10;
    private static readonly string[] ExtraClasses = [.. Enumerable.Range(0, TallChips + 1).Select(i => "mg-x" + i.ToString(CultureInfo.InvariantCulture))];
    private static readonly string[] MoreClasses = [.. Enumerable.Range(0, TallChips + 1).Select(i => "mg-m" + i.ToString(CultureInfo.InvariantCulture))];
    private bool _cats;

    private static void More(ref Html h, string? count, int rest)
    {
        h.Open(Tag.Span); h.Class("mg-more"u8); if (count is not null) h.Class(count); h.T("month.more", ("n", rest)); h.Close(Tag.Span);
    }

    private static readonly Attr DataDay = Attr.Data("day");

    public void Write(ref Html h)
    {
        var (start, end) = Weeks(month, FirstDay);
        var weeks = (end.DayNumber - start.DayNumber + 1) / 7;
        _cats = days.Values.Any(d => d.Chips.Any(c => c.Cat is not null));
        h.Open(Tag.Table); h.Class("mgrid"u8); if (_cats) h.Class("cats"u8); if (days.Values.Any(d => d.Covers is not null)) h.Class("with-covers"u8); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Thead); h.Open(Tag.Tr);
        for (var i = 0; i < 7; i++)
        {
            // fmt.weekday.1 is Monday ... 7 is Sunday (ISO), as the formats of the base write them
            var wd = ((int)FirstDay + i + 6) % 7 + 1;
            h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.T("fmt.weekday." + wd.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Th);
        }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        for (var w = 0; w < weeks; w++)
        {
            h.Open(Tag.Tr);
            for (var i = 0; i < 7; i++) WriteDay(ref h, start.AddDays(w * 7 + i));
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody);
        h.Close(Tag.Table);
    }

    private void WriteDay(ref Html h, DateOnly day)
    {
        var inMonth = day >= month.From && day <= month.To;
        days.TryGetValue(day, out var entry);
        var drawn = inMonth || Neighbours;
        var has = drawn && entry is { Total: > 0 };
        if (has && inMonth && entry!.Covers is { } covers) { WriteCovers(ref h, day, entry, covers); return; }
        var href = !drawn ? null : has ? entry!.Href : Add?.Invoke(day);
        h.Open(Tag.Td); h.Class("mg-cell"u8);
        if (!inMonth) h.Class("out"u8);
        if (day == today) h.Class("today"u8);
        if (has) h.Class("has"u8);
        h.Set(DataDay, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        h.Open(href is null ? Tag.Div : Tag.A); h.Class("mg-day"u8);
        if (href is not null) { if (has) DayLink(ref h, href); else h.Set(Attr.Href, href); if (day == today) h.Set(Attr.AriaCurrent, "date"); }
        h.Open(Tag.Span); h.Class("mg-num"u8); h.Number(day.Day); h.Close(Tag.Span);
        if (has)
        {
            h.Open(Tag.Span); h.Class("mg-chips"u8);
            var shown = Math.Min(MaxChips, entry!.Chips.Count);
            // a coloured grid writes more chips than it first shows: a tall window shows them (MonthGrid.css), with the "+n" of that count
            var written = _cats ? Math.Max(shown, Math.Min(TallChips, entry.Chips.Count)) : shown;
            for (var i = 0; i < written; i++)
            {
                var chip = entry.Chips[i];
                h.Open(Tag.Span); h.Class("mg-chip"u8);
                if (i >= shown) { h.Class("mg-x"u8); h.Class(ExtraClasses[i + 1]); }
                if (chip.Cat is { } cat) { h.Class(PartWords.Category(cat)); if (chip.Muted) h.Class("past"u8); }
                else if (chip.Muted) h.Class("muted"u8);
                h.Text(chip.Text); h.Close(Tag.Span);
            }
            var more = written > shown;
            if (entry.Total > shown) More(ref h, more && shown <= TallChips ? MoreClasses[shown] : null, entry.Total - shown);
            if (more)
                for (var k = shown + 1; k <= TallChips; k++)
                {
                    var rest = entry.Total - Math.Min(k, written);
                    if (rest > 0) More(ref h, MoreClasses[k], rest);
                }
            h.Close(Tag.Span);
            // the phone's form of the same: one dot with the count (the text is for a screen reader there and everywhere: the cell says how many entries the day has)
            h.Open(Tag.Span); h.Class("mg-count"u8); if (shown == 0) h.Class("solo"u8); h.Number(entry.Total); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("sr-only"u8); h.Plural("month.entries", entry.Total); h.Close(Tag.Span);
        }
        h.Close(href is null ? Tag.Div : Tag.A);
        h.Close(Tag.Td);
    }

    // the number (its link lies under the covers over the whole cell) and "+n" lead to the day, each cover to its title
    private void WriteCovers(ref Html h, DateOnly day, MonthDay entry, IReadOnlyList<MonthCover> covers)
    {
        h.Use("c/MonthCovers.css"); MediaStyles.Use(ref h);       // the sign on a cover is the one of the media cards
        h.Open(Tag.Td); h.Class("mg-cell"u8); h.Class("has"u8); if (day == today) h.Class("today"u8); h.Set(DataDay, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        h.Open(Tag.Div); h.Class("mg-day"u8);
        h.Open(entry.Href is null ? Tag.Span : Tag.A); h.Class("mg-num"u8); DayLink(ref h, entry.Href); if (day == today) h.Set(Attr.AriaCurrent, "date");
        h.Number(day.Day); h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" "); h.Plural("month.entries", entry.Total); h.Close(Tag.Span);
        h.Close(entry.Href is null ? Tag.Span : Tag.A);
        h.Open(Tag.Div); h.Class("mg-covers"u8);
        foreach (var c in covers)
        {
            h.Open(Tag.A); h.Class("mg-cover"u8); h.Set(Attr.Href, c.Href); h.Set(Attr.Title, c.Title); h.Set(Attr.AriaLabel, c.Title);
            if (c.Image is not null) { h.Open(Tag.Img); h.Set(Attr.Src, c.Image); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Close(Tag.Img); } else Icon.Write(ref h, c.KindIcon);
            if (c.State is not (MediaAvailability.None or MediaAvailability.Requestable)) { var (cls, icon, _) = MediaState.Look(c.State); h.Open(Tag.Span); h.Class("media-mark"u8); h.Class(cls); h.Open(Tag.Span); h.Class("media-mark-ic"u8); MediaCard.WriteSign(ref h, c.State, icon, null, null); h.Close(Tag.Span); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        if (entry.Total > covers.Count) { h.Open(entry.Href is null ? Tag.Span : Tag.A); h.Class("mg-more"u8); DayLink(ref h, entry.Href); h.T("month.more", ("n", entry.Total - covers.Count)); h.Close(entry.Href is null ? Tag.Span : Tag.A); }
        h.Open(Tag.Span); h.Class("mg-count"u8); h.Set(Attr.AriaHidden, "true"); h.Number(entry.Total); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Td);
    }

    private void DayLink(ref Html h, string? href)
    {
        if (href is null) return;
        h.Set(Attr.Href, href);
        if (DayDialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
    }
}
