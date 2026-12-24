using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>Writes what stands at the right of a day's band (the day's sum, the balance at its end) from the rows of that day: <paramref name="count"/> rows of <paramref name="rows"/> from <paramref name="from"/>.</summary>
public delegate void DayValue<in TRow>(ref Html h, IReadOnlyList<TRow> rows, int from, int count);

/// <summary>
/// A way on in a <see cref="DayList{TRow}"/>: <paramref name="Href"/> is the real link (the page with a cursor in its address, LIST-01); <paramref name="Part"/>, when the app has one, is the address of a
/// <see cref="Part"/> that answers the days beyond the cursor as a <see cref="DayList{TRow}"/> with <c>Fragment = true</c>, so script can add them in place and keep the reader's place. "Earlier" needs no part (the whole page of <paramref name="Href"/> holds the same list).
/// </summary>
public readonly record struct DayMore(string Href, string? Part = null);

/// <summary>How wide an extra column of a dense <see cref="DayList{TRow}"/> is (fixed classes, no style attribute): narrow 6 em, medium 7.5 em, wide 10 em.</summary>
public enum DayColumnWidth { Narrow, Medium, Wide }

/// <summary>An extra cell of a dense row (a badge, a contract, an account): <paramref name="LabelKey"/> names it (its title text), <paramref name="Cell"/> writes it, <paramref name="Width"/> is its column.</summary>
public readonly record struct ColumnCell<TRow>(string LabelKey, Cell<TRow> Cell, DayColumnWidth Width = DayColumnWidth.Medium);

/// <summary>
/// The words of a day (<c>dayLabelOf()</c> of 0.x): today, yesterday, tomorrow, else the weekday and the date, the year only when it is not this year. Written from the texts of the language, so it needs no
/// globalization data and a new language is a new text file.
/// </summary>
public static class DayLabel
{
    /// <summary>Writes the label of <paramref name="day"/> as seen on <paramref name="today"/>; <paramref name="withDate"/> adds the date to the three words ("Today, 24 Dec", German "Heute, 24. Dez.").</summary>
    public static void Write(ref Html h, DateOnly day, DateOnly today, bool withDate = false)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        if (day.DayNumber - today.DayNumber is var diff and >= -1 and <= 1)
        {
            h.T(diff == 0 ? "day.today" : diff < 0 ? "day.yesterday" : "day.tomorrow");
            if (withDate) { h.Text(", "); h.Text(b[..Format.Axis(b, day, h.Texts.Format)]); }
            return;
        }
        // the short date of the family (decision 522): "Thu 3 Dec", German "Do., 3. Dez.", the year only when it is not this year
        h.Text(b[..Format.ShortDate(b, day, today, h.Texts.Format)]);
    }
}

/// <summary>
/// The endless list by day (<c>dayList()</c> of 0.x): every day is a white card whose band (the date, a value at the right) sticks under the top bar while the day is read. The server writes the days in the order the
/// rows come (a change of day starts a section) straight into the writer, so nothing is made per row. "Earlier" and "Later" are real links with a cursor in their address, so without script the list is paged; with script
/// the earlier days go on by themselves when the end comes near ("Earlier" is a <see cref="Pager"/>: from <see cref="DayMore.Part"/>, or without one from the whole next page) and the later ones load on a click (<c>DayList.js</c>, through
/// <see cref="DayMore.Part"/>), and the reader's place is kept. Choosing several rows is the plain form of
/// <see cref="Table{TRow}"/> (<see cref="TableSelection{TRow}"/>): a check box in every row and the actions under the list without script; with script the boxes appear after "Select", and a bar shows the count.
/// A page of rows should end at the end of a day, so a day is never split between two pages. Rows that have no day (<see cref="Undated"/>) form a last group "No date" at the end of the list, after the oldest
/// day, and the page's own order puts them there. The list's own "Select" button can be left out (<see cref="SelectInBar"/>) and the page puts a <see cref="DaySelectButton"/> into its <see cref="ActionBar"/>.
/// </summary>
public sealed class DayList<TRow>(IReadOnlyList<TRow> rows, Func<TRow, DateOnly> day, string labelKey, Cell<TRow> title) : IComponent
{
    /// <summary>The second line of a row.</summary>
    public Cell<TRow>? Sub { get; init; }

    /// <summary>The second line may wrap instead of ending in dots: for a line that is a sentence (why something was refused), which a cut would make unreadable on a phone. Off (the default): one line. A dense row on a wide screen stays one line.</summary>
    public bool SubWraps { get; init; }

    /// <summary>What stands at the right of a row (an amount).</summary>
    public Cell<TRow>? Amount { get; init; }

    /// <summary>The mark at the left of a row (an avatar, a category mark); the cell writes it.</summary>
    public Cell<TRow>? Lead { get; init; }

    /// <summary>Makes the row a link to the row's page (<c>h.SetUrl(Attr.Href, "/items/", row.Id)</c>).</summary>
    public RowLink<TRow>? Link { get; init; }

    /// <summary>A row that is only expected, not yet real: set in italics and quiet.</summary>
    public Func<TRow, bool>? Quiet { get; init; }

    /// <summary>Which rows can be chosen (null: all of them). A row that cannot (an expected booking, a plain line) has no check box; its place stays empty so the rows keep their line while choosing, and a click on it follows its link as without choosing. Only used with <see cref="Selection"/>.</summary>
    public Func<TRow, bool>? Selectable { get; init; }

    /// <summary>
    /// Dense on a wide screen (from 1100 px): the days join into one card, a day head is slim and a row is one line: the mark, the title, the sub line, the <see cref="Columns"/> in order, the amount at the end.
    /// Off (the default) the markup and the look are as they were. On a phone the extra cells are in the markup but not shown.
    /// </summary>
    public bool Dense { get; init; }

    /// <summary>The bands of today, yesterday and tomorrow say their date too ("Today, 24 Dec", decision 1030). Off (the default): the word alone.</summary>
    public bool WithDate { get; init; }

    /// <summary>
    /// Every day is one raised card with its head ABOVE it (date and value on the page), also with <see cref="Dense"/>, whose days then do not join into one card; days after <see cref="Today"/> are flat and quiet. Off (the default) the markup and the look are as they were.
    /// </summary>
    public bool HeadAbove { get; init; }

    /// <summary>A line with these words (a text key, "Planned") between the last day after <see cref="Today"/> and the first one that is not. Only where the page holds both. null (the default): none.</summary>
    public string? DividerKey { get; init; }

    /// <summary>The extra cells of a dense row, each in a column of its own width (at most three; an empty cell keeps its place). Only written with <see cref="Dense"/>.</summary>
    public IReadOnlyList<ColumnCell<TRow>>? Columns { get; init; }

    /// <summary>Written in the sub line only below 1100 px, with <see cref="Dense"/>: what a column shows on a wide screen (the account) is not said twice.</summary>
    public Cell<TRow>? SubHiddenInColumns { get; init; }

    public DayValue<TRow>? DayValue { get; init; }

    /// <summary>The day the list calls "today": the app's, in the person's zone (the time comes from the app's <see cref="TimeProvider"/>, CODE-05, never from the system clock here).</summary>
    public required DateOnly Today { get; init; }

    /// <summary>The way to older days (below the list) and to newer ones (above it).</summary>
    public DayMore? Earlier { get; init; }
    public DayMore? Later { get; init; }

    public TableSelection<TRow>? Selection { get; init; }

    /// <summary>
    /// Leaves the list's own "Select" button out: the page offers it in its <see cref="ActionBar"/> with a <see cref="DaySelectButton"/> named like <see cref="Id"/>. The check boxes, the bar with the count and
    /// the plain form without script are the same; the button of the bar does what the list's own did. Without script the button is not shown (the boxes and the actions are already there).
    /// </summary>
    public bool SelectInBar { get; init; }

    /// <summary>
    /// Tells which rows have no day (an expected booking without a date). The group of these rows has the label <see cref="NoDayKey"/> instead of a date and stands where the rows come: the page puts them at the
    /// end of the rows (the end of the past), and a group that two pages split is joined by the script as a day is. <c>day</c> is not asked for such a row, so it may return anything.
    /// </summary>
    public Func<TRow, bool>? Undated { get; init; }

    /// <summary>The text key of the label of the group of rows without a day.</summary>
    public string NoDayKey { get; init; } = "day.none";

    /// <summary>What stands in place of the list when there is no row (an <see cref="EmptyState"/>).</summary>
    public IComponent? Empty { get; init; }

    /// <summary>The marks of the list are squares with rounded corners, not circles; one list never mixes them.</summary>
    public bool Square { get; init; }

    /// <summary>Written as the answer of a <see cref="Part"/>: the days and the next edge links only, in a plain element the script takes them from.</summary>
    public bool Fragment { get; init; }

    /// <summary>The start of the ids of the day heads (two lists on one page need two).</summary>
    public string Id { get; init; } = "day";

    private static readonly Attr DataDay = Attr.Data("day"), DataPart = Attr.UrlOf("data-part"), DataSelected = Attr.Data("selected"), DataDone = Attr.Data("done"), DataClear = Attr.Data("clear"), DataMore = Attr.Data("more"),
        DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataSelect = Attr.Data("select");

    public void Write(ref Html h)
    {
        if (rows.Count == 0 && !Fragment)
        {
            (Empty ?? new EmptyState(Ic.Calendar, "day.empty") { Compact = true }).Write(ref h);
            return;
        }
        var scripted = !Fragment && (Selection is not null || Earlier is not null || Later?.Part is not null);
        var today = Today;
        var formId = Selection?.FormId;                      // made once: the property builds a new string at every call, and a row must not
        if (Selection is { } choose && !Fragment) { Form.Begin(ref h, choose.Action, "", formId); h.Close(Tag.Form); }
        if (scripted) h.Use("c/DayList.js");
        if (HeadAbove || DividerKey is not null) h.Use("c/DayCards.css");
        var root = Fragment ? Tag.Div : scripted ? Tag.BDays : Tag.Section;
        h.Open(root); h.Class(Fragment ? "day-fragment"u8 : "day-list"u8);
        if (!Fragment)
        {
            h.Class(Square ? "marks-square"u8 : "marks-round"u8);
            if (Dense) h.Class("day-dense"u8);
            if (HeadAbove) h.Class("day-cards"u8);
            if (Selection is not null) h.Class("has-select"u8);
            if (Selection is not null && SelectInBar) h.Set(Attr.Id, Id);
            h.AttrT(Attr.AriaLabel, labelKey);
            if (scripted)
            {
                h.Set(Attr.Role, "region");
                if (Selection is not null) { h.AttrT(DataSelected, "table.selected"); h.AttrT(DataDone, "table.done"); h.AttrT(DataClear, "table.clear"); h.AttrT(DataMore, "bar.more"); h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled"); }
            }
            if (Selection is not null && !SelectInBar)
            {
                // the button that starts choosing exists only with script (DayList.css shows it only then) and holds its room from the first paint
                h.Open(Tag.Div); h.Class("day-tools"u8);
                h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaPressed, "false"); h.Flag(DataSelect); h.T("table.select"); h.Close(Tag.Button);
                h.Close(Tag.Div);
            }
        }
        if (Later is { } later) WriteMore(ref h, later, "day-later"u8, "day.later", "prev");
        h.Open(Tag.Div); h.Class("day-days"u8);
        var i = 0;
        var ahead = false;
        while (i < rows.Count)
        {
            var none = Undated?.Invoke(rows[i]) == true;
            var d = none ? default : day(rows[i]);
            var end = i + 1;
            if (none) { while (end < rows.Count && Undated!(rows[end])) end++; }
            else while (end < rows.Count && Undated?.Invoke(rows[end]) != true && day(rows[end]) == d) end++;
            if (DividerKey is { } divider)
            {
                var future = !none && d > today;
                if (ahead && !future) WriteDivider(ref h, divider);
                ahead = future;
            }
            WriteDay(ref h, none ? null : d, today, i, end - i, formId);
            i = end;
        }
        h.Close(Tag.Div);
        if (Earlier is { } earlier)
        {
            // the way to the older days is a pager (decision 879): they come as the person scrolls, and "Back" finds its day; the pager finds the days of this list
            h.Open(Tag.Div); h.Class("day-more"u8); h.Class("day-earlier"u8);
            new Pager(earlier.Href) { Part = earlier.Part, LabelKey = "day.earlier" }.Write(ref h);
            h.Close(Tag.Div);
        }
        if (Selection is { } bulk && !Fragment)
        {
            // without script these buttons are how the chosen rows are acted on; with script the bar of the page holds copies of them and the stylesheet hides this row
            h.Open(Tag.Div); h.Class("day-bulk"u8);
            foreach (var action in bulk.Actions)
            {
                h.Open(Tag.Button); ButtonLook.Classes(ref h, action.Kind, false, false); h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, formId!); h.Set(Attr.NameOf, TableSelection<TRow>.ActionField); h.Set(Attr.Value, action.Value);
                ButtonLook.Inside(ref h, action.LabelKey, action.Icon, false);
                h.Close(Tag.Button);
            }
            h.Close(Tag.Div);
        }
        h.Close(root);
    }

    private static void WriteDivider(ref Html h, string textKey)
    {
        h.Open(Tag.Div); h.Class("day-divider"u8);
        h.Open(Tag.Span); Icon.Write(ref h, Ic.Up); h.T(textKey); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    private static void WriteMore(ref Html h, DayMore more, ReadOnlySpan<byte> cls, string textKey, string rel)
    {
        h.Open(Tag.Div); h.Class("day-more"u8); h.Class(cls);
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("wide"u8); h.Set(Attr.Href, more.Href); h.Set(Attr.Rel, rel);
        if (more.Part is not null) h.Set(DataPart, more.Part);
        h.T(textKey);
        h.Close(Tag.A);
        h.Close(Tag.Div);
    }

    /// <summary>One group: a day, or (<paramref name="day"/> null) the rows without a day, whose group is called "none" in the data and the ids.</summary>
    private void WriteDay(ref Html h, DateOnly? day, DateOnly today, int from, int count, string? formId)
    {
        var key = day is { } dated ? dated.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : "none";
        h.Open(Tag.Section); h.Class("day"u8); if (day is null) h.Class("undated"u8); else if (day > today) h.Class("future"u8);
        h.Set(DataDay, day is { } iso ? iso.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "none"); h.Set(Attr.AriaLabelledBy, Id + "-" + key);
        h.Open(Tag.H3); h.Class("day-head"u8); h.Set(Attr.Id, Id + "-" + key);
        h.Open(Tag.Span); h.Class("day-label"u8);
        if (day is null) h.T(NoDayKey);
        else { if (day == today) h.Class("today"u8); DayLabel.Write(ref h, day.Value, today, WithDate); }
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("day-value"u8); DayValue?.Invoke(ref h, rows, from, count); h.Close(Tag.Span);
        h.Close(Tag.H3);
        h.Open(Tag.Ul); h.Class("day-rows"u8);
        for (var r = from; r < from + count; r++) WriteRow(ref h, rows[r], formId);
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }

    private void WriteRow(ref Html h, TRow row, string? formId)
    {
        h.Open(Tag.Li); h.Class("day-item"u8); if (Selection is not null) h.Class("sel"u8);
        if (Selection is { } choose)
        {
            h.Open(Tag.Span); h.Class("day-check"u8);
            if (Selectable?.Invoke(row) != false)
            {
                h.Open(Tag.Input); h.Class("t-check"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, choose.Name); choose.Value(ref h, row); h.Set(Attr.FormId, formId!); h.AttrT(Attr.AriaLabel, "table.select_row");
            }
            h.Close(Tag.Span);
        }
        var tag = Link is null ? Tag.Div : Tag.A;
        h.Open(tag); h.Class("day-row"u8); if (Quiet?.Invoke(row) == true) h.Class("day-expected"u8);
        Link?.Invoke(ref h, row);
        // the link is named by the title alone (the same at every width), not by the whole row: the mark, the line under it, the columns of a wide screen, the amount,
        // as a ListRow is; the id holds the list, the day and the row's number in this answer, so a part that adds days in place does not clash. Written on the stack: a row allocates nothing (PERF-04)
        Span<char> idBuffer = stackalloc char[Id.Length + 24];
        var idLength = 0;
        if (Link is not null)
        {
            Id.AsSpan().CopyTo(idBuffer); idLength = Id.Length; idBuffer[idLength++] = '-';
            if (Undated?.Invoke(row) == true) { "none".AsSpan().CopyTo(idBuffer[idLength..]); idLength += 4; }
            else { day(row).TryFormat(idBuffer[idLength..], out var w, "yyyyMMdd", CultureInfo.InvariantCulture); idLength += w; }
            idBuffer[idLength++] = '-'; idBuffer[idLength++] = 'r';
            (++h.RowSeq).TryFormat(idBuffer[idLength..], out var n, default, CultureInfo.InvariantCulture); idLength += n;
            h.Set(Attr.AriaLabelledBy, idBuffer[..idLength]);
        }
        if (Lead is not null) { h.Open(Tag.Span); h.Class("day-lead"u8); h.Class("has-mark"u8); Lead(ref h, row); h.Close(Tag.Span); }
        h.Open(Tag.Span); h.Class("day-text"u8);
        h.Open(Tag.Span); h.Class("day-title"u8); if (idLength > 0) h.Set(Attr.Id, idBuffer[..idLength]); title(ref h, row); h.Close(Tag.Span);
        if (Sub is not null || (Dense && SubHiddenInColumns is not null))
        {
            h.Open(Tag.Span); h.Class("day-sub"u8); if (SubWraps) h.Class("wraps"u8); Sub?.Invoke(ref h, row);
            if (Dense && SubHiddenInColumns is { } hidden) { h.Open(Tag.Span); h.Class("day-sub-low"u8); hidden(ref h, row); h.Close(Tag.Span); }
            h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
        if (Dense && Columns is { } columns)
        {
            foreach (var column in columns)
            {
                h.Open(Tag.Span); h.Class("day-col"u8); h.Class(column.Width == DayColumnWidth.Narrow ? "dc-n"u8 : column.Width == DayColumnWidth.Wide ? "dc-w"u8 : "dc-m"u8); h.AttrT(Attr.Title, column.LabelKey);
                column.Cell(ref h, row);
                h.Close(Tag.Span);
            }
        }
        if (Amount is not null) { h.Open(Tag.Span); h.Class("day-amount"u8); Amount(ref h, row); h.Close(Tag.Span); }
        h.Close(tag);
        h.Close(Tag.Li);
    }
}

/// <summary>
/// The button that starts choosing rows in a <see cref="DayList{TRow}"/> whose own button is left out (<see cref="DayList{TRow}.SelectInBar"/>): the page puts it into its <see cref="ActionBar"/>
/// (<c>new ActionBar(null, null, new DaySelectButton(), ...)</c>). <paramref name="listId"/> is the <see cref="DayList{TRow}.Id"/> of the list it belongs to. It needs script and is not shown without it.
/// </summary>
public sealed class DaySelectButton(string listId = "day") : IComponent
{
    private static readonly Attr DataSelectFor = Attr.Data("select-for");

    /// <summary>The icon of the key: with one the button is a key of the frame's action pill and of a phone's top bar (icon and "Select"), like the page's other actions. null (the default): a plain button, which the frame puts behind the "⋮".</summary>
    public string? IconName { get; init; }

    public void Write(ref Html h) => WriteSlot(ref h, false, null);

    /// <summary>The button as the frame writes it (<see cref="PageActions"/>): a key (<paramref name="extra"/> its classes), an icon alone, or a line of a menu.</summary>
    internal void WriteSlot(ref Html h, bool iconOnly, string? extra, bool slot = false, bool menu = false)
    {
        h.Open(Tag.Button);
        if (menu) { ButtonLook.MenuClasses(ref h, ButtonKind.Quiet); if (extra is not null) h.Class(extra); }
        else { h.Class("btn"u8); h.Class("ghost"u8); if (iconOnly) h.Class("icon-only"u8); if (extra is not null) h.Class(extra); }
        h.Set(Attr.Type, "button"); h.Set(Attr.AriaPressed, "false"); h.Set(DataSelectFor, listId);
        if (menu) ButtonLook.MenuInside(ref h, "table.select", IconName, null);
        else { ButtonLook.Content(ref h, "table.select", IconName, iconOnly); ButtonLook.Inside(ref h, "table.select", IconName, iconOnly, null, slot); }
        h.Close(Tag.Button);
    }
}
