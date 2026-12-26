using System.Globalization;

namespace Base.Ui;

/// <summary>What one sign of a <see cref="DayMarks"/> says. Each has a shape of its own, so none needs its colour to be told apart: done a full disc with a check, planned a ring, skipped a pale disc with a dash,
/// missed a pale red disc with a dot, none a small dot, a conflict a red disc with an exclamation mark.</summary>
public enum MarkState { Done, Planned, Skipped, Missed, None, Conflict }

/// <summary>One sign (one row on one day). With an <see cref="Action"/> it is a small POST form of its own (the session's token, the hidden <see cref="Fields"/>) and ticks in one tap; with an <see cref="Href"/> it is a link; with neither it is a picture.</summary>
public sealed record DayMark(MarkState State)
{
    /// <summary>The words under the sign (a time, "1 of 3"); they are also said to a screen reader.</summary>
    public string? Note { get; init; }

    /// <summary>What a screen reader says in place of <see cref="Note"/> (the visible "1/3" read as "one of three").</summary>
    public string? Words { get; init; }

    /// <summary>The address the tap posts to (a path of this server); the button is <c>aria-pressed</c> when done. Not together with <see cref="Href"/>.</summary>
    public string? Action { get; init; }

    /// <summary>Hidden fields that travel with the post (which row, which day, what is asked for).</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>A link in place of the tap (a window about this day).</summary>
    public string? Href { get; init; }

    /// <summary>The page behind <see cref="Href"/> opens as a dialog over this one (<see cref="LinkButton.Dialog"/>).</summary>
    public bool Dialog { get; init; }
}

/// <summary>The end of a row: words with a small bar of how far the row is, or a part of the app (a key).</summary>
public sealed record MarkEnd
{
    public MarkEnd(string text, int value, int max) { Text = text; Value = value; Max = max; }
    public MarkEnd(IComponent part) => Part = part;

    public string? Text { get; }
    public int Value { get; }
    public int Max { get; }
    public IComponent? Part { get; }
}

/// <summary>A row of a <see cref="DayMarks"/>. <see cref="Id"/> names it on the page (1 to 37 characters of a-z, 0-9, dot, dash, underscore; unique on the page): a tick swaps exactly this row.</summary>
public sealed record MarkRow(string Id, string Title)
{
    /// <summary>The quiet line under the title.</summary>
    public string? Sub { get; init; }

    /// <summary>The title and its symbol lead here; null: they are words.</summary>
    public string? Href { get; init; }

    /// <summary>The page behind <see cref="Href"/> opens as a dialog over this one.</summary>
    public bool Dialog { get; init; }

    /// <summary>From 2000 px of window the title leads here instead (a page that shows the row in a panel beside, <see cref="MainSide.WideOnly"/>); null: <see cref="Href"/> at every width.</summary>
    public string? WideHref { get; init; }

    /// <summary>A symbol of the icon set (<see cref="Ic"/>) on a small tile in the colour of the category; null: no tile.</summary>
    public string? Icon { get; init; }

    /// <summary>The category colour, 0 to 9 (tile, ring, full disc).</summary>
    public int Cat { get; init; }

    /// <summary>A row that rests (paused): pale. The app says why in <see cref="Sub"/> and gives its cells no action.</summary>
    public bool Pale { get; init; }

    /// <summary>The row whose window or panel is open: its name has a soft ground and <c>aria-current</c>.</summary>
    public bool Selected { get; init; }

    /// <summary>One sign for each day, in the order of the days.</summary>
    public required IReadOnlyList<DayMark> Cells { get; init; }

    public MarkEnd? End { get; init; }

    /// <summary>A part under the row, over the whole width (the reason something does not fit, and the keys that mend it).</summary>
    public IComponent? Under { get; init; }
}

/// <summary>
/// Rows by one to seven days with round signs one can tick (decision 1050): a head of days (the head of <see cref="WeekGrid"/>), then a row for each thing with its name, one sign for each day and, at the end, how far it is.
/// Narrower than 700 px of its own box the name and the end stand on a line of their own and the signs below, exactly under their days, and the head stays at the top while the page scrolls.
/// It is a table for a screen reader (roles <c>table</c>, <c>rowgroup</c>, <c>row</c>, <c>columnheader</c>, <c>rowheader</c>, <c>cell</c>), not a grid: a grid promises arrow keys between the cells and this part has
/// none, every sign is an ordinary control reached with Tab. Each sign says "title, weekday and day, state, note". Without script a sign posts its form and the page leads back; with script only its row is swapped (<see cref="Swap"/>).
/// </summary>
public sealed class DayMarks(string labelKey, IReadOnlyList<DayHead> days, IReadOnlyList<MarkRow> rows) : IComponent
{
    private const string Prefix = "dm-";

    /// <summary>The small form (decision 1053): signs of 20 px beside a short title ("week 49"), without the head of days, the words under the signs, the ends and a card, for a look back in a window. Its signs only say, they do not tick; a
    /// row may be another week, so the spoken words name the weekday and not the date.</summary>
    public bool Small { get; init; }

    private static readonly string[] Long = ["", "fmt.weekday_long.1", "fmt.weekday_long.2", "fmt.weekday_long.3", "fmt.weekday_long.4", "fmt.weekday_long.5", "fmt.weekday_long.6", "fmt.weekday_long.7"];
    private static readonly string[] States = ["daymarks.done", "daymarks.planned", "daymarks.skipped", "daymarks.missed", "daymarks.none", "daymarks.conflict"];
    private static readonly string[] Classes = ["dm-done", "dm-planned", "dm-skipped", "dm-missed", "dm-none", "dm-conflict"];
    private static readonly string[] Columns = ["dm-n1", "dm-n2", "dm-n3", "dm-n4", "dm-n5", "dm-n6", "dm-n7"];
    private static readonly string[] TintAt = ["dm-c1", "dm-c2", "dm-c3", "dm-c4", "dm-c5", "dm-c6", "dm-c7"];
    private static readonly Attr ColSpan = Attr.Of("aria-colspan");

    public void Write(ref Html h)
    {
        if (days.Count is < 1 or > 7) throw new ArgumentException("DayMarks has one to seven days.", nameof(days));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!Swap.IsName(Prefix + row.Id) || !ids.Add(row.Id)) throw new ArgumentException("A row id is 1 to 37 characters of a-z, 0-9, dot, dash, underscore, and no two rows share one.", nameof(rows));
            if (row.Cells.Count != days.Count) throw new ArgumentException("A row has one cell for each day.", nameof(rows));
            if (row.Cells.Any(static c => c.Action is not null && c.Href is not null)) throw new ArgumentException("A cell posts or links, not both.", nameof(rows));
        }
        if (Small && rows.Any(static r => r.Cells.Any(static c => c.Action is not null || c.Href is not null))) throw new ArgumentException("The signs of the small form only say.", nameof(rows));
        if (!Small) h.Use("c/TimeGrid.css");           // the head of the days
        h.Use("c/DayMarks.css");
        var today = -1;
        for (var i = 0; i < days.Count; i++) if (days[i].Today) today = i;

        h.Open(Tag.Div); h.Class("dm-box"u8);
        h.Open(Tag.Div); if (Small) h.Class("dm-small"u8); else { h.Class("card"u8); h.Class("dm"u8); } h.Class(Columns[days.Count - 1]); h.Set(Attr.Role, "table"); h.AttrT(Attr.AriaLabel, labelKey);
        if (Small)
        {
            foreach (var row in rows) SmallRow(ref h, row);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
            return;
        }
        h.Open(Tag.Div); h.Class("dm-head"u8); h.Set(Attr.Role, "rowgroup");
        h.Open(Tag.Div); h.Class("dm-line"u8); h.Set(Attr.Role, "row");
        Gap(ref h, "daymarks.name");
        foreach (var d in days)
        {
            h.Open(Tag.Div); h.Class("dm-day"u8); h.Set(Attr.Role, "columnheader");
            TimeGrid.Head(ref h, d);
            h.Close(Tag.Div);
        }
        Gap(ref h, "daymarks.end");
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        foreach (var row in rows) Row(ref h, row, today);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private void SmallRow(ref Html h, MarkRow row)
    {
        h.Open(Tag.Div); h.Class("dm-small-row"u8); h.Class(PartWords.Category(row.Cat)); h.Set(Attr.Role, "row");
        h.Open(Tag.Span); h.Class("dm-sub"u8); h.Set(Attr.Role, "rowheader"); h.Text(row.Title); h.Close(Tag.Span);
        for (var i = 0; i < days.Count; i++)
        {
            var mark = row.Cells[i];
            h.Open(Tag.Span); h.Class("dm-small-cell"u8); h.Set(Attr.Role, "cell");
            h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(string.Join(", ", new[] { h.Plain(Long[Math.Clamp(days[i].Weekday, 1, 7)]), h.Plain(States[(int)mark.State]), mark.Words ?? mark.Note }.Where(static w => !string.IsNullOrEmpty(w)))); h.Close(Tag.Span);
            Sign(ref h, mark.State);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
    }

    private static void Gap(ref Html h, string key)
    {
        h.Open(Tag.Span); h.Class("dm-gap"u8); h.Set(Attr.Role, "columnheader");
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T(key); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    private void Row(ref Html h, MarkRow row, int today)
    {
        var part = Prefix + row.Id;
        h.Open(Tag.Div); h.Class("dm-row"u8); h.Class(PartWords.Category(row.Cat)); if (row.Pale) h.Class("pale"u8); if (row.Selected) h.Class("sel"u8); if (row.End?.Part is not null) h.Class("keyed"u8);
        h.Set(Attr.Role, "rowgroup"); h.Set(Swap.PartAttr, part);
        h.Open(Tag.Div); h.Class("dm-line"u8); h.Set(Attr.Role, "row");

        h.Open(Tag.Div); h.Class("dm-name"u8); h.Set(Attr.Role, "rowheader");
        Who(ref h, row, row.Href, row.Dialog, row.WideHref is null ? null : "dm-not-wide");
        if (row.WideHref is { } wide) Who(ref h, row, wide, dialog: false, "dm-wide");
        h.Close(Tag.Div);

        for (var i = 0; i < days.Count; i++) Cell(ref h, row, row.Cells[i], i, part);

        h.Open(Tag.Div); h.Class("dm-end"u8); h.Set(Attr.Role, "cell");
        if (row.End is { Part: { } key }) key.Write(ref h);
        else if (row.End is { Text: { } words } end)
        {
            h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true"); h.Text(words); h.Close(Tag.Span);
            new Meter(end.Value, Math.Max(1, end.Max)) { Bare = true, LabelText = row.Title, Text = words }.Write(ref h);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);

        if (row.Under is { } under)
        {
            h.Open(Tag.Div); h.Class("dm-under"u8); h.Set(Attr.Role, "row");
            if (today >= 0) { h.Open(Tag.Span); h.Class("dm-tint"u8); h.Class(TintAt[today]); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }
            h.Open(Tag.Div); h.Class("dm-full"u8); h.Set(Attr.Role, "cell"); h.Set(ColSpan, (days.Count + 2).ToString(CultureInfo.InvariantCulture));
            under.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    private static void Who(ref Html h, MarkRow row, string? href, bool dialog, string? width)
    {
        h.Open(href is null ? Tag.Span : Tag.A); h.Class("dm-who"u8); if (width is not null) h.Class(width);
        if (href is not null) { h.Set(Attr.Href, href); if (dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); } }
        if (row.Selected && width != "dm-not-wide") h.Set(Attr.AriaCurrent, "true");          // beside a panel it is the way to the panel that is current
        if (row.Icon is { } icon) { h.Open(Tag.Span); h.Class("dm-sym"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, icon); h.Close(Tag.Span); }
        h.Open(Tag.Span); h.Class("dm-words"u8);
        h.Open(Tag.B); h.Text(row.Title); h.Close(Tag.B);
        if (row.Sub is { } sub) { h.Open(Tag.Span); h.Class("dm-sub"u8); h.Text(sub); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(href is null ? Tag.Span : Tag.A);
    }

    private void Cell(ref Html h, MarkRow row, DayMark mark, int i, string part)
    {
        var day = days[i];
        h.Open(Tag.Div); h.Class("dm-cell"u8); if (day.Today) h.Class("today"u8); h.Set(Attr.Role, "cell");

        var said = string.Join(", ", new[] { row.Title, h.Plain(Long[Math.Clamp(day.Weekday, 1, 7)]) + " " + day.DayOfMonth.ToString(CultureInfo.InvariantCulture), h.Plain(States[(int)mark.State]), mark.Words ?? mark.Note }.Where(static s => !string.IsNullOrEmpty(s)));
        if (mark.Action is { } action)
        {
            var swap = Swap.Open(ref h, [part]);
            Form.Begin(ref h, action, "");
            foreach (var f in mark.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
            h.Open(Tag.Button); h.Class("dm-sg"u8); h.Set(Attr.Type, "submit"); h.Set(Swap.FocusAttr, part + "." + i.ToString(CultureInfo.InvariantCulture));
            h.Set(Attr.AriaLabel, said); h.Set(Attr.Title, said); h.Set(Attr.AriaPressed, mark.State == MarkState.Done ? "true" : "false");
            Sign(ref h, mark.State);
            h.Close(Tag.Button);
            h.Close(Tag.Form);
            if (swap) h.Close(Tag.BSwap);
        }
        else if (mark.Href is { } href)
        {
            h.Open(Tag.A); h.Class("dm-sg"u8); h.Set(Attr.Href, href); h.Set(Attr.AriaLabel, said); h.Set(Attr.Title, said);
            if (mark.Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
            Sign(ref h, mark.State);
            h.Close(Tag.A);
        }
        else
        {
            h.Open(Tag.Span); h.Class("dm-sg"u8); h.Set(Attr.Role, "img"); h.Set(Attr.AriaLabel, said);
            Sign(ref h, mark.State);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("dm-note"u8); h.Set(Attr.AriaHidden, "true"); h.Text(mark.Note ?? ""); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    private static void Sign(ref Html h, MarkState state)
    {
        h.Open(Tag.Span); h.Class("dm-mk"u8); h.Class(Classes[(int)state]); h.Set(Attr.AriaHidden, "true");
        if (state == MarkState.Done) Icon.WriteSmall(ref h, Ic.Check);
        else if (state == MarkState.Conflict) h.Text("!");
        h.Close(Tag.Span);
    }
}
