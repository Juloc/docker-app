using System.Globalization;

namespace Base.Ui;

/// <summary>
/// One block of a day or a week: its title, when it starts (minutes after midnight), how long it lasts (minutes), a category colour (0 to 9, <see cref="Avatar"/>'s colours) and, perhaps, the page it leads to. The grid places it by
/// its start and its duration in steps of a quarter of an hour; a block that is shorter is as high as one step. It is drawn as a plate in its category colour. <paramref name="State"/> says what became of it
/// (done: pale with a check; skipped: pale, the title struck; busy: grey stripes, for time that is taken by someone else), <paramref name="Mark"/> is the name of a small icon before the title (<c>spark</c>) and
/// <paramref name="Sub"/> is text after the time ("11:00–12:00 · Practice"). The last three are optional: older calls with five values read as before.
/// </summary>
public readonly record struct TimeBlock(string Title, int Start, int Minutes, int Cat = 0, string? Href = null, BlockState State = BlockState.Normal, string? Mark = null, string? Sub = null)
{
    /// <summary>The category colour (0 to 9) of the calendar the entry is in, as a stripe at the left of its shape, when the entry's own colour (<see cref="Cat"/>) differs; null: no stripe.</summary>
    public int? Edge { get; init; }

    /// <summary>A small warning sign at the top right of the block, its words in the tooltip; the title keeps its place. Null: none.</summary>
    public BlockAlert? Alert { get; init; }

    /// <summary>A mouse may move and stretch this block (decision 947); null (the default): it stays put.</summary>
    public BlockMove? Move { get; init; }

    /// <summary>The page behind <see cref="Href"/> opens as a dialog over this one (<see cref="LinkButton.Dialog"/>); without script it is a page of its own.</summary>
    public bool Dialog { get; init; }
}

/// <summary>Something is wrong with a <see cref="TimeBlock"/> (it lies on another appointment): the words, for the tooltip and a screen reader.</summary>
public sealed record BlockAlert(string TextKey, params (string Name, string Value)[] Values);

/// <summary>What became of a <see cref="TimeBlock"/> or an <see cref="AgendaEntry"/>: it stands (normal), is done, was skipped, or is time that someone else holds (busy).</summary>
public enum BlockState { Normal, Done, Skipped, Busy }

/// <summary>The head of a day column of a <see cref="WeekGrid"/> or a <see cref="WeekStrip"/>: the weekday (1 Monday to 7 Sunday) and the day of the month, whether it is today and, perhaps, the page of that day (the head is then a link).</summary>
public readonly record struct DayHead(int Weekday, int DayOfMonth, bool Today = false, string? Href = null)
{
    /// <summary>The date of the column; needed for <see cref="BlockMove"/> and for <c>{date}</c> in a <see cref="SlotHref"/>.</summary>
    public DateOnly? Date { get; init; }
}

/// <summary>
/// One entry of the all-day row of a <see cref="WeekGrid"/> or a <see cref="DayRail"/>: a small plate in the category colour (<paramref name="Cat"/>), a link when it has an <paramref name="Href"/>. With a <see cref="TickAction"/> it is a
/// task chip instead (white, raised): a round tick that is a small form posting to the page's own server (with the session's token, the hidden <see cref="TickFields"/> and <c>done=true</c> or <c>done=false</c>, read with
/// <see cref="TickButton.Wanted"/>), and the title, a link to <paramref name="Href"/>. <see cref="Done"/> draws the tick filled and the title quiet.
/// </summary>
public readonly record struct AllDayItem(string Title, int Cat = 0, string? Href = null)
{
    /// <summary>The page behind <see cref="Href"/> opens as a dialog over this one (<see cref="LinkButton.Dialog"/>); without script it is a page of its own.</summary>
    public bool Dialog { get; init; }

    /// <summary>The category colour (0 to 9) of the calendar the entry is in, as a stripe at the left of its shape, when the entry's own colour (<see cref="Cat"/>) differs; null: no stripe.</summary>
    public int? Edge { get; init; }

    /// <summary>The address the tick posts to (a path of this server); null: no tick, the item is a plate.</summary>
    public string? TickAction { get; init; }

    /// <summary>Hidden fields that travel with the tick (which task, where to go back to).</summary>
    public (string Name, string Value)[]? TickFields { get; init; }

    /// <summary>The task is done: the tick is filled and posts the wish to open it again.</summary>
    public bool Done { get; init; }

    /// <summary>A timed entry that lies wholly before the first hour the grid shows (a night shift): a pale plate in the row above the hours, its title says the time, so the grid can open at the person's day.</summary>
    public bool Early { get; init; }

    /// <summary>The key of an entry over several days: the page gives the item with the same key on each of its days, and a <see cref="WeekGrid"/> draws one bar over them, in one lane.</summary>
    public string? Span { get; init; }

    /// <summary>The bar began before the first day of the grid, so its start is square.</summary>
    public bool Before { get; init; }

    /// <summary>The bar goes on after the last day of the grid, so its end is square.</summary>
    public bool After { get; init; }
}

/// <summary>The pure part of the time grids: where a block stands, how high it is, which blocks share a column (<c>tg</c>). The grid has one row for each quarter of an hour; a page writes no style, so a place is a class.</summary>
public static class TimeGrid
{
    public const int Step = 15;
    public const int MaxRows = 96;

    /// <summary>The row (from 1) a moment stands in on a grid that starts at <paramref name="fromHour"/>: the quarter of an hour it falls in; a moment before the grid is the first row, one after it the last.</summary>
    public static int Row(int minute, int fromHour, int toHour) => Math.Clamp((minute - fromHour * 60) / Step + 1, 1, Math.Max(1, (toHour - fromHour) * 60 / Step));

    /// <summary>How many rows a block of <paramref name="minutes"/> covers from <paramref name="row"/>: whole quarters up, at least one, and never past the last row of the grid.</summary>
    public static int Span(int minutes, int row, int fromHour, int toHour) => Math.Clamp((Math.Max(1, minutes) + Step - 1) / Step, 1, Math.Max(1, (toHour - fromHour) * 60 / Step - row + 1));

    private static readonly string[] HeadKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];

    /// <summary>The head of one day column (<c>gd</c>, styled by TimeGrid.css): the short weekday over the round date, today filled; a link when the day has an address. The one head of <see cref="WeekGrid"/> and <see cref="DayMarks"/>.</summary>
    internal static void Head(ref Html h, DayHead d)
    {
        h.Open(d.Href is null ? Tag.Div : Tag.A); h.Class("gd"u8); if (d.Today) { h.Class("today"u8); h.Set(Attr.AriaCurrent, "date"); }
        if (d.Href is not null) h.Set(Attr.Href, d.Href);
        h.Open(Tag.Span); h.Class("gd-w"u8); h.T(HeadKeys[Math.Clamp(d.Weekday, 1, 7)]); h.Close(Tag.Span);
        h.Open(Tag.B); h.Class("gd-n"u8); h.Number(d.DayOfMonth); h.Close(Tag.B);
        h.Close(d.Href is null ? Tag.Div : Tag.A);
    }

    /// <summary>"09:30–10:15" for a block (the end past midnight is written as the time of the next day).</summary>
    public static string Range(int start, int minutes) => Clock(start) + "–" + Clock(start + minutes);

    public static string Clock(int minute)
    {
        var m = ((minute % 1440) + 1440) % 1440;
        return (m / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (m % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Which blocks stand side by side: a block that overlaps one before it moves to the next free lane of its group (at most three; a fourth shares the last). The result is, for each block in the order given, its lane and
    /// the number of lanes of its group. Blocks that do not overlap anything have lane 0 of 1.
    /// </summary>
    public static (int Lane, int Lanes)[] Lanes(IReadOnlyList<TimeBlock> blocks)
    {
        var result = new (int Lane, int Lanes)[blocks.Count];
        var order = Enumerable.Range(0, blocks.Count).OrderBy(i => blocks[i].Start).ThenByDescending(i => blocks[i].Minutes).ToArray();
        var group = new List<int>();
        var laneEnds = new List<int>();
        var groupEnd = int.MinValue;
        void Close()
        {
            foreach (var i in group) result[i].Lanes = Math.Min(3, laneEnds.Count);
            group.Clear(); laneEnds.Clear();
        }
        foreach (var i in order)
        {
            var start = blocks[i].Start;
            var end = start + Math.Max(Step, blocks[i].Minutes);
            if (group.Count > 0 && start >= groupEnd) Close();
            var lane = laneEnds.FindIndex(e => e <= start);
            if (lane < 0) { laneEnds.Add(end); lane = laneEnds.Count - 1; } else laneEnds[lane] = end;
            result[i].Lane = Math.Min(2, lane);
            groupEnd = group.Count == 0 ? end : Math.Max(groupEnd, end);
            group.Add(i);
        }
        Close();
        return result;
    }

    private static readonly string[] Rows = Names("tg-r-", MaxRows), Spans = Names("tg-s-", MaxRows);

    private static string[] Names(string prefix, int n)
    {
        var all = new string[n + 1];
        for (var i = 0; i <= n; i++) all[i] = prefix + i.ToString(CultureInfo.InvariantCulture);
        return all;
    }

    internal static string RowClass(int row) => Rows[Math.Clamp(row, 1, MaxRows)];
    internal static string SpanClass(int span) => Spans[Math.Clamp(span, 1, MaxRows)];

    private static readonly string[] EdgeClasses = [.. Enumerable.Range(0, 10).Select(i => "edge-" + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>The classes of a calendar's stripe on an entry (<c>edged edge-N</c>, the colours in the base styles).</summary>
    internal static void EdgeClass(ref Html h, int? edge)
    {
        if (edge is not { } e) return;
        h.Class("edged"u8); h.Class(EdgeClasses[((e % 10) + 10) % 10]);
    }

    private static readonly string[] ColumnClasses = [.. Enumerable.Range(0, 9).Select(i => "tg-c-" + i.ToString(CultureInfo.InvariantCulture))];
    internal static string ColumnClass(int column) => ColumnClasses[Math.Clamp(column, 1, 8)];

    private static readonly string[] HeightClasses = [.. Enumerable.Range(0, MaxRows + 1).Select(i => "tg-rows-" + i.ToString(CultureInfo.InvariantCulture))];
    internal static string RowsClass(int rows) => HeightClasses[Math.Clamp(rows, 4, MaxRows)];

    /// <summary>The window of a grid, made sane: from 0 to 23, at least one hour, at most the whole day.</summary>
    internal static (int From, int To) Window(int from, int to)
    {
        var f = Math.Clamp(from, 0, 23);
        return (f, Math.Clamp(to, f + 1, 24));
    }

    // the rail of hours at the left, the track of a column behind its blocks, the blocks and the line of now: written into a grid whose rows are quarters of an hour
    internal static void Rail(ref Html h, int from, int to)
    {
        for (var hour = from; hour < to; hour++)
        {
            h.Open(Tag.Span); h.Class("tg-hour"u8); h.Class(ColumnClass(1)); h.Class(RowClass((hour - from) * 4 + 1)); h.Class(SpanClass(4)); h.Set(Attr.AriaHidden, "true");
            h.Text(Clock(hour * 60)); h.Close(Tag.Span);
        }
    }

    internal static void Track(ref Html h, int column, int rows, bool today, string? slot = null, DateOnly? date = null)
    {
        h.Open(Tag.Div); h.Class("tg-track"u8); if (today) h.Class("today"u8); h.Class(ColumnClass(column)); h.Class(RowClass(1)); h.Class(SpanClass(rows)); h.Set(Attr.AriaHidden, "true");
        if (slot is not null) h.Set(SlotAttr, slot);
        if (date is { } d) h.Set(DateAttr, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        h.Close(Tag.Div);
    }

    private static readonly Attr SlotAttr = Attr.Data("slot"), DateAttr = Attr.Data("date"), MoveAttr = Attr.Data("mv"), StartAttr = Attr.Data("start"), LenAttr = Attr.Data("len"), DraggableAttr = Attr.Of("draggable"), FromAttr = Attr.Data("from"), ToAttr = Attr.Data("to");

    /// <summary>What a grid with a <see cref="SlotHref"/> or movable blocks adds after its hours: the script's element, which holds one small form for each movable block. Nothing else is written without them.</summary>
    internal static void Actions(ref Html h, List<(TimeBlock Block, DateOnly Date)>? moves, bool slot, int from, int to)
    {
        if (moves is null && !slot) return;
        h.Use("c/TimeGridActions.css"); h.Use("c/TimeGrid.js"); h.Use("c/DialogHost.js");
        h.Open(Tag.BTimeGrid); h.Flag(Attr.Hidden); h.Set(FromAttr, Int(from * 60)); h.Set(ToAttr, Int(to * 60));
        if (moves is not null)
            foreach (var (block, _) in moves)
            {
                var move = block.Move!;
                Form.Begin(ref h, move.Action, "", dialog: true);
                Hidden(ref h, BlockMove.IdField, move.Id);
                foreach (var (name, value) in move.Fields) Hidden(ref h, name, value);
                Hidden(ref h, BlockMove.DayField, ""); Hidden(ref h, BlockMove.StartField, ""); Hidden(ref h, BlockMove.EndField, "");
                h.Close(Tag.Form);
            }
        h.Close(Tag.BTimeGrid);
    }

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }

    internal static void Block(ref Html h, in TimeBlock block, int column, int from, int to, int lane, int lanes, int move = -1)
    {
        var row = Row(block.Start, from, to);
        var seen = block.Minutes - Math.Max(0, from * 60 - block.Start);      // a block that began before the grid ends where it ends
        h.Open(block.Href is null ? Tag.Div : Tag.A); h.Class("tg-block"u8); h.Class(PartWords.Category(block.Cat)); h.Class(ColumnClass(column)); h.Class(RowClass(row)); h.Class(SpanClass(Span(seen, row, from, to)));
        StateClass(ref h, block.State); EdgeClass(ref h, block.Edge); if (block.Alert is not null) h.Class("alerted"u8);
        if (lanes > 1) h.Class(LaneClass(lane, lanes));
        if (block.Href is not null) h.Set(Attr.Href, block.Href);
        if (block is { Href: not null, Dialog: true }) OpensDialog(ref h);
        if (move >= 0) { h.Set(MoveAttr, Int(move)); h.Set(StartAttr, Int(block.Start)); h.Set(LenAttr, Int(block.Minutes)); h.Set(DraggableAttr, "false"); }
        h.Open(Tag.B);
        Marks(ref h, block.Mark, block.State);
        h.Text(block.Title);
        StateWord(ref h, block.State);
        h.Close(Tag.B);
        // the end is an element of its own: a narrow block drops it, then the whole time, so a time is never cut (TimeGrid.css)
        h.Open(Tag.Span); h.Open(Tag.I); h.Text(Clock(block.Start)); h.Open(Tag.I); h.Text("–"); h.Text(Clock(block.Start + block.Minutes)); h.Close(Tag.I); h.Close(Tag.I);
        if (block.Sub is { Length: > 0 } sub) { h.Open(Tag.Small); h.Text(" · "); h.Text(sub); h.Close(Tag.Small); } h.Close(Tag.Span);
        // the grip that stretches a movable block stands from the start (decision 878); TimeGrid.js drags it
        if (move >= 0) { h.Open(Tag.I); h.Class("tg-grip"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.I); }
        if (block.Alert is { } alert)
        {
            h.Open(Tag.Em); h.Class("tg-alert"u8); h.AttrT(Attr.Title, alert.TextKey, alert.Values);
            Icon.WriteSmall(ref h, Ic.Alert);
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T(alert.TextKey, alert.Values); h.Close(Tag.Span);
            h.Close(Tag.Em);
        }
        h.Close(block.Href is null ? Tag.Div : Tag.A);
    }

    /// <summary>The link just opened leads to a card that comes as a dialog over the page.</summary>
    internal static void OpensDialog(ref Html h) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }

    internal static void StateClass(ref Html h, BlockState state)
    {
        switch (state)
        {
            case BlockState.Done: h.Class("is-done"u8); break;
            case BlockState.Skipped: h.Class("is-skipped"u8); break;
            case BlockState.Busy: h.Class("is-busy"u8); break;
        }
    }

    /// <summary>The small icons before a title: the mark of the entry, and a check when it is done.</summary>
    internal static void Marks(ref Html h, string? mark, BlockState state)
    {
        if (!string.IsNullOrEmpty(mark)) Icon.WriteSmall(ref h, mark, "bm");
        if (state == BlockState.Done) Icon.WriteSmall(ref h, Ic.Check, "bm");
    }

    /// <summary>The state in words for a screen reader (the colour and the icon say it to the eye).</summary>
    internal static void StateWord(ref Html h, BlockState state)
    {
        var key = state switch { BlockState.Done => "time.done", BlockState.Skipped => "time.skipped", BlockState.Busy => "time.busy", _ => null };
        if (key is null) return;
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" ("); h.T(key); h.Text(")"); h.Close(Tag.Span);
    }

    // the rows of the all-day row where a way to the rest is given: three on a wide screen, two on a phone; what has no room is counted in "+n"
    private const int WideRows = 3, PhoneRows = 2;
    private static readonly string[] BarClasses = [.. Enumerable.Range(0, 8).Select(i => "wd-w" + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>
    /// The all-day row: the label in the gutter and, for each day, a cell of small plates and task chips, one below the other. Entries with the same <see cref="AllDayItem.Span"/> on days that follow each other are one bar
    /// (<see cref="SpanLanes"/>). With <paramref name="more"/> the row holds at most three lines (two on a phone) and "+n" leads to the day; without it every entry is written. Nothing is written when no day has an item.
    /// </summary>
    internal static void AllDayRow(ref Html h, IReadOnlyList<IReadOnlyList<AllDayItem>>? perDay, int days, Func<int, string>? more = null)
    {
        if (perDay is null || days < 1) return;
        var any = false;
        for (var d = 0; d < Math.Min(days, perDay.Count) && !any; d++) any = perDay[d] is { Count: > 0 };
        if (!any) return;
        IReadOnlyList<AllDayItem> Of(int d) => d < perDay.Count && perDay[d] is { } items ? items : [];
        var lanes = SpanLanes.Place([.. Enumerable.Range(0, days).Select(d => (IReadOnlyList<string?>)[.. Of(d).Select(i => i.Span)])]);
        h.Open(Tag.Div); h.Class("wd"u8);
        h.Open(Tag.Span); h.Class("wd-label"u8); h.T("time.allday"); h.Close(Tag.Span);
        for (var d = 0; d < days; d++)
        {
            h.Open(Tag.Div); h.Class("wd-cell"u8);
            var hiddenWide = 0; var hiddenPhone = 0;
            for (var lane = 0; lane < lanes[d].Length; lane++)
            {
                var (index, width) = lanes[d][lane];
                string? over = null;
                if (more is not null)
                {
                    if (lane >= WideRows) over = "wd-x"; else if (lane >= PhoneRows) over = "wd-p";
                    if (index >= 0) { if (lane >= WideRows) hiddenWide++; if (lane >= PhoneRows) hiddenPhone++; }
                }
                if (index < 0 || width == 0)
                {
                    h.Open(Tag.Div); h.Class("wd-chip"u8); h.Class("wd-gap"u8); if (over is not null) h.Class(over);
                    if (index < 0) h.Set(Attr.AriaHidden, "true");
                    else { h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(Of(d)[index].Title); h.Close(Tag.Span); }
                    h.Close(Tag.Div);
                }
                else AllDayChip(ref h, Of(d)[index], width, over);
            }
            if (more is not null)
            {
                More(ref h, more, d, hiddenWide, "wd-more-w"u8);
                More(ref h, more, d, hiddenPhone, "wd-more-p"u8);
            }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    private static void More(ref Html h, Func<int, string> href, int day, int n, ReadOnlySpan<byte> cls)
    {
        if (n < 1) return;
        h.Open(Tag.A); h.Class("wd-more"u8); h.Class(cls); h.Set(Attr.Href, href(day)); h.AttrT(Attr.AriaLabel, "time.more", ("n", n)); h.T("month.more", ("n", n)); h.Close(Tag.A);
    }

    // the classes of a plate that is a bar and of one in a line that has no room
    private static void Lane(ref Html h, in AllDayItem item, int width, string? over)
    {
        if (over is not null) h.Class(over);
        if (item.Span is null) return;
        h.Class("wd-bar"u8); if (width > 1) h.Class(BarClasses[Math.Min(width, 7)]); if (item.Before) h.Class("wd-cl"u8); if (item.After) h.Class("wd-cr"u8);
    }

    private static void AllDayChip(ref Html h, in AllDayItem item, int width, string? over)
    {
        if (item.TickAction is { } action)
        {
            h.Open(Tag.Div); h.Class("wd-chip"u8); h.Class("wd-task"u8); if (item.Done) h.Class("is-done"u8); Lane(ref h, item, width, over); TimeGrid.EdgeClass(ref h, item.Edge);
            Form.Begin(ref h, action, "wd-form");
            if (item.TickFields is { } fields)
                foreach (var f in fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, TickButton.Field); h.Set(Attr.Value, item.Done ? "false" : "true");
            h.Open(Tag.Button); h.Class("wd-tick"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.AriaPressed, item.Done ? "true" : "false");
            var tickKey = "time.tick"; if (item.Done) tickKey = "time.untick";
            h.AttrT(Attr.AriaLabel, tickKey, ("title", item.Title));
            if (item.Done) Icon.WriteSmall(ref h, Ic.Check);
            h.Close(Tag.Button);
            h.Close(Tag.Form);
            h.Open(item.Href is null ? Tag.Span : Tag.A); h.Class("wd-t"u8); if (item.Href is not null) h.Set(Attr.Href, item.Href); if (item is { Href: not null, Dialog: true }) TimeGrid.OpensDialog(ref h);
            h.Text(item.Title);
            h.Close(item.Href is null ? Tag.Span : Tag.A);
            h.Close(Tag.Div);
            return;
        }
        h.Open(item.Href is null ? Tag.Div : Tag.A); h.Class("wd-chip"u8); if (item.Early) h.Class("wd-early"u8); h.Class(PartWords.Category(item.Cat)); Lane(ref h, item, width, over); TimeGrid.EdgeClass(ref h, item.Edge);
        if (item.Href is not null) h.Set(Attr.Href, item.Href);
        if (item is { Href: not null, Dialog: true }) TimeGrid.OpensDialog(ref h);
        h.Open(Tag.Span); h.Class("wd-t"u8); h.Text(item.Title); h.Close(Tag.Span);
        h.Close(item.Href is null ? Tag.Div : Tag.A);
    }

    private static readonly string[] ColsClasses = [.. Enumerable.Range(0, 9).Select(i => "tg-cols-" + i.ToString(CultureInfo.InvariantCulture))];
    internal static string ColsClass(int days) => ColsClasses[Math.Clamp(days, 1, 7)];

    private static string LaneClass(int lane, int lanes) => (lanes, lane) switch { (2, 0) => "tg-l2-0", (2, _) => "tg-l2-1", (_, 0) => "tg-l3-0", (_, 1) => "tg-l3-1", _ => "tg-l3-2" };

    /// <summary>The line of now in a column, when now is inside the window.</summary>
    internal static void Now(ref Html h, int? nowMinute, int column, int from, int to)
    {
        if (nowMinute is not { } now || now < from * 60 || now >= to * 60) return;
        h.Open(Tag.Div); h.Class("tg-now"u8); h.Class(ColumnClass(column)); h.Class(RowClass(Row(now, from, to))); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div);
    }
}

/// <summary>
/// A day as a time rail (<c>tg</c>): the hours at the left, the blocks of the day at the right, each as high as it lasts, and a line where it is now. Server markup and style only, no script. Blocks that overlap stand side by side
/// (up to three). <see cref="Now"/> is the minute of the day to mark (null: no mark).
/// </summary>
public sealed class DayRail(string labelKey, IReadOnlyList<TimeBlock> blocks) : IComponent
{
    public int FromHour { get; init; } = 8;
    public int ToHour { get; init; } = 18;
    public int? Now { get; init; }

    /// <summary>The all-day items of the day (small plates and task chips between the hours and the top); null or empty: no row.</summary>
    public IReadOnlyList<AllDayItem>? AllDay { get; init; }

    /// <summary>The date of the day; needed for <see cref="BlockMove"/> and for <c>{date}</c> in <see cref="SlotHref"/>.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>A tap on an empty time opens this address as a dialog (decision 947); null: nothing happens.</summary>
    public SlotHref? SlotHref { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TimeGrid.css");
        var (from, to) = TimeGrid.Window(FromHour, ToHour);
        var rows = (to - from) * 4;
        var lanes = TimeGrid.Lanes(blocks);
        h.Open(Tag.Div); h.Class("calgrid"u8); h.Class(TimeGrid.ColsClass(1)); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        TimeGrid.AllDayRow(ref h, AllDay is null ? null : [AllDay], 1);
        h.Open(Tag.Div); h.Class("tg"u8); h.Class("tg-day"u8); h.Class(TimeGrid.RowsClass(rows));
        TimeGrid.Rail(ref h, from, to);
        List<(TimeBlock, DateOnly)>? moves = null;
        var slot = SlotHref?.For(0, Date);
        TimeGrid.Track(ref h, 2, rows, false, slot, slot is not null || blocks.Any(static b => b.Move is not null) ? Date : null);
        for (var i = 0; i < blocks.Count; i++)
        {
            var index = -1;
            if (blocks[i].Move is not null) { index = (moves ??= []).Count; moves.Add((blocks[i], Date ?? throw new ArgumentException("A movable block needs the Date of its day."))); }
            TimeGrid.Block(ref h, blocks[i], 2, from, to, lanes[i].Lane, lanes[i].Lanes, index);
        }
        TimeGrid.Now(ref h, Now, 2, from, to);
        h.Close(Tag.Div);
        TimeGrid.Actions(ref h, moves, slot is not null, from, to);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// One to seven days as columns with blocks (<c>wk</c>): day, three days and week are this one part. The head of each day is Google's: the weekday in small capitals over a round date (today filled in the accent), then the all-day row
/// (<see cref="AllDay"/>), the hours at the left and each block in its day, as high as it lasts. <see cref="Blocks"/> are the pairs of the index of a day (0 to 6, as in <c>days</c>) and its block. The columns follow the number of
/// days (class <c>tg-cols-N</c>). On a phone the columns are narrow; a block shows what fits of its title, small.
/// </summary>
public sealed class WeekGrid(string labelKey, IReadOnlyList<DayHead> days, IReadOnlyList<(int Day, TimeBlock Block)> blocks) : IComponent
{
    public int FromHour { get; init; } = 8;
    public int ToHour { get; init; } = 18;

    /// <summary>The minute of the day to mark in the column of today (null: no mark).</summary>
    public int? Now { get; init; }

    /// <summary>The all-day items of each day, in the order of <c>days</c> (a day without any: an empty list or none); null: no row.</summary>
    public IReadOnlyList<IReadOnlyList<AllDayItem>>? AllDay { get; init; }

    /// <summary>The address of a day (its index in <c>days</c>) when its all-day entries have no room: the row then holds three lines (two on a phone) and "+n" leads there. Null: every entry is written.</summary>
    public Func<int, string>? AllDayMoreHref { get; init; }

    /// <summary>A tap on an empty time opens this address as a dialog (decision 947); null: nothing happens.</summary>
    public SlotHref? SlotHref { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TimeGrid.css");
        var (from, to) = TimeGrid.Window(FromHour, ToHour);
        var rows = (to - from) * 4;
        var n = Math.Clamp(days.Count, 1, 7);
        h.Open(Tag.Div); h.Class("wk"u8); h.Class("calgrid"u8); h.Class(TimeGrid.ColsClass(n)); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Div); h.Class("gh"u8);
        h.Open(Tag.Span); h.Close(Tag.Span);
        for (var i = 0; i < Math.Min(7, days.Count); i++) TimeGrid.Head(ref h, days[i]);
        h.Close(Tag.Div);
        TimeGrid.AllDayRow(ref h, AllDay, n, AllDayMoreHref);
        h.Open(Tag.Div); h.Class("tg"u8); h.Class(n == 1 ? "tg-day" : "tg-week"); h.Class(TimeGrid.RowsClass(rows));
        TimeGrid.Rail(ref h, from, to);
        var movable = blocks.Any(static b => b.Block.Move is not null);
        for (var d = 0; d < Math.Min(7, days.Count); d++)
        {
            var slot = SlotHref?.For(d, days[d].Date);
            TimeGrid.Track(ref h, d + 2, rows, days[d].Today, slot, slot is not null || movable ? days[d].Date : null);
        }
        List<(TimeBlock, DateOnly)>? moves = null;
        for (var d = 0; d < Math.Min(7, days.Count); d++)
        {
            var mine = new List<TimeBlock>();
            foreach (var (day, block) in blocks) if (day == d) mine.Add(block);
            var lanes = TimeGrid.Lanes(mine);
            for (var i = 0; i < mine.Count; i++)
            {
                var index = -1;
                if (mine[i].Move is not null) { index = (moves ??= []).Count; moves.Add((mine[i], days[d].Date ?? throw new ArgumentException("A movable block needs the Date of its day."))); }
                TimeGrid.Block(ref h, mine[i], d + 2, from, to, lanes[i].Lane, lanes[i].Lanes, index);
            }
            if (days[d].Today) TimeGrid.Now(ref h, Now, d + 2, from, to);
        }
        h.Close(Tag.Div);
        TimeGrid.Actions(ref h, moves, SlotHref is not null && days.Count > 0, from, to);
        h.Close(Tag.Div);
    }
}

/// <summary>One day of a <see cref="WeekStrip"/>: its head, how many things are due (shown as up to three dots), whether it is the day chosen, and where a press leads (the page of that day; null: not a link).</summary>
public readonly record struct StripDay(DayHead Head, int Due = 0, bool Chosen = false, string? Href = null)
{
    /// <summary>What the day holds is done: a small check stands in place of the dots, with words for a screen reader. Off by default: a dot says "something is on this day".</summary>
    public bool Done { get; init; }
}

/// <summary>
/// The days of one week in a row (<c>wstrip</c>): the weekday, the date in a round mark (today in the colour of the accent, the chosen day filled) and, under it, a dot for each thing that is due (at most three), or a check when the day is <see cref="StripDay.Done"/>. Both are also in words for a screen
/// reader. A day with an address is a link, so the choice lives in the address and works without script.
/// </summary>
public sealed class WeekStrip(string labelKey, IReadOnlyList<StripDay> days) : IComponent
{
    private static readonly string[] WeekdayKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];

    /// <summary>The text key of the count in words for a screen reader (with <c>.one</c> and <c>.other</c>).</summary>
    public string DueKey { get; init; } = "strip.due";

    /// <summary>How many things a day has stands under it as the number in a small tag of the accent, not as plain figures (the calendar of releases).</summary>
    public bool Numbers { get; init; }

    /// <summary>How many things of a day count for its mark: none, one, two or three and more.</summary>
    public static int Dots(int due) => Math.Clamp(due, 0, 3);

    public void Write(ref Html h)
    {
        if (Numbers) h.Use("c/StripNumbers.css");
        h.Open(Tag.Nav); h.Class("wstrip"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var d in days)
        {
            var link = d.Href is not null;
            h.Open(link ? Tag.A : Tag.Div); h.Class("ws-day"u8); if (d.Head.Today) h.Class("today"u8); if (d.Chosen) { h.Class("on"u8); h.Set(Attr.AriaCurrent, "page"); }
            if (link) h.Set(Attr.Href, d.Href!);
            h.Open(Tag.Span); h.Class("ws-name"u8); h.T(WeekdayKeys[Math.Clamp(d.Head.Weekday, 1, 7)]); h.Close(Tag.Span);
            h.Open(Tag.B); h.Class("ws-num"u8); h.Number(d.Head.DayOfMonth); h.Close(Tag.B);
            if (Numbers && !d.Done)
            {
                h.Open(Tag.Span); h.Class("ws-much"u8); h.Set(Attr.AriaHidden, "true");
                if (d.Due > 0) { h.Open(Tag.Span); h.Class("ws-count"u8); h.Number(d.Due); h.Close(Tag.Span); }
                h.Close(Tag.Span);
            }
            else
            {
                h.Open(Tag.Span); h.Class("ws-dots"u8); h.Set(Attr.AriaHidden, "true");
                if (d.Done) Icon.Write(ref h, Ic.Check);
                else if (d.Due > 0) h.Number(d.Due);      // how many are due, as a number, never as dots
                h.Close(Tag.Span);
            }
            if (d.Done) { h.Open(Tag.Span); h.Class("sr-only"u8); h.T("strip.done"); h.Close(Tag.Span); }
            else if (d.Due > 0) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Plural(DueKey, d.Due); h.Close(Tag.Span); }
            h.Close(link ? Tag.A : Tag.Div);
        }
        h.Close(Tag.Nav);
    }
}

/// <summary>
/// A year as one square for each week (<c>ygrid</c>): the weeks of the ISO year in order, wrapping as the width allows, each square in one of five shades by how much there was that week, and the week of today ringed. The picture is one image for
/// a screen reader (the summary text); a page that needs each week in words gives a list as well.
/// </summary>
public sealed class YearGrid(string labelKey, int year, IReadOnlyList<int> values) : IComponent
{
    /// <summary>The week of today (1 to 53) to ring; 0 for none.</summary>
    public int CurrentWeek { get; init; }

    /// <summary>The number of weeks of an ISO year (52 or 53).</summary>
    public static int Weeks(int year) => System.Globalization.ISOWeek.GetWeeksInYear(Math.Clamp(year, 1, 9999));

    /// <summary>The shade, 0 to 4, of a value on the scale of <paramref name="top"/>: 0 is nothing, 4 is the top quarter.</summary>
    public static int Level(int value, int top) => value <= 0 || top <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(Math.Min(value, top) * 4.0 / top), 1, 4);

    private static readonly string[] LevelClasses = ["yl-0", "yl-1", "yl-2", "yl-3", "yl-4"];

    public void Write(ref Html h)
    {
        var top = values.Count == 0 ? 0 : values.Max();
        var weeks = Weeks(year);
        h.Open(Tag.Div); h.Class("ygrid"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, labelKey);
        for (var w = 1; w <= weeks; w++)
        {
            h.Open(Tag.I); h.Class(LevelClasses[w <= values.Count ? Level(values[w - 1], top) : 0]); if (w == CurrentWeek) h.Class("now"u8); h.Close(Tag.I);
        }
        h.Close(Tag.Div);
    }
}
