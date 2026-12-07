using System.Globalization;

namespace Base.Ui;

/// <summary>
/// One block of a day or a week: its title, when it starts (minutes after midnight), how long it lasts (minutes), a category colour (0 to 9, <see cref="Avatar"/>'s colours) and, perhaps, the page it leads to. The grid places it by
/// its start and its duration in steps of a quarter of an hour; a block that is shorter is as high as one step.
/// </summary>
public readonly record struct TimeBlock(string Title, int Start, int Minutes, int Cat = 0, string? Href = null);

/// <summary>The head of a day column of a <see cref="WeekGrid"/> or a <see cref="WeekStrip"/>: the weekday (1 Monday to 7 Sunday) and the day of the month, and whether it is today.</summary>
public readonly record struct DayHead(int Weekday, int DayOfMonth, bool Today = false);

/// <summary>The pure part of the time grids: where a block stands, how high it is, which blocks share a column (<c>tg</c>). The grid has one row for each quarter of an hour; a page writes no style, so a place is a class.</summary>
public static class TimeGrid
{
    public const int Step = 15;
    public const int MaxRows = 96;

    /// <summary>The row (from 1) a moment stands in on a grid that starts at <paramref name="fromHour"/>: the quarter of an hour it falls in; a moment before the grid is the first row, one after it the last.</summary>
    public static int Row(int minute, int fromHour, int toHour) => Math.Clamp((minute - fromHour * 60) / Step + 1, 1, Math.Max(1, (toHour - fromHour) * 60 / Step));

    /// <summary>How many rows a block of <paramref name="minutes"/> covers from <paramref name="row"/>: whole quarters up, at least one, and never past the last row of the grid.</summary>
    public static int Span(int minutes, int row, int fromHour, int toHour) => Math.Clamp((Math.Max(1, minutes) + Step - 1) / Step, 1, Math.Max(1, (toHour - fromHour) * 60 / Step - row + 1));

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

    internal static void Track(ref Html h, int column, int rows, bool today)
    {
        h.Open(Tag.Div); h.Class("tg-track"u8); if (today) h.Class("today"u8); h.Class(ColumnClass(column)); h.Class(RowClass(1)); h.Class(SpanClass(rows)); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div);
    }

    internal static void Block(ref Html h, in TimeBlock block, int column, int from, int to, int lane, int lanes)
    {
        var row = Row(block.Start, from, to);
        h.Open(block.Href is null ? Tag.Div : Tag.A); h.Class("tg-block"u8); h.Class(PartWords.Category(block.Cat)); h.Class(ColumnClass(column)); h.Class(RowClass(row)); h.Class(SpanClass(Span(block.Minutes, row, from, to)));
        if (lanes > 1) h.Class(LaneClass(lane, lanes));
        if (block.Href is not null) h.Set(Attr.Href, block.Href);
        h.Open(Tag.B); h.Text(block.Title); h.Close(Tag.B);
        h.Open(Tag.Span); h.Text(Range(block.Start, block.Minutes)); h.Close(Tag.Span);
        h.Close(block.Href is null ? Tag.Div : Tag.A);
    }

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

    public void Write(ref Html h)
    {
        var (from, to) = TimeGrid.Window(FromHour, ToHour);
        var rows = (to - from) * 4;
        var lanes = TimeGrid.Lanes(blocks);
        h.Open(Tag.Div); h.Class("tg"u8); h.Class("tg-day"u8); h.Class(TimeGrid.RowsClass(rows)); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        TimeGrid.Rail(ref h, from, to);
        TimeGrid.Track(ref h, 2, rows, false);
        for (var i = 0; i < blocks.Count; i++) TimeGrid.Block(ref h, blocks[i], 2, from, to, lanes[i].Lane, lanes[i].Lanes);
        TimeGrid.Now(ref h, Now, 2, from, to);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A week as seven columns with blocks (<c>wk</c>): the head of each day (the weekday and the date, today marked), the hours at the left and each block in its day, as high as it lasts. <see cref="Blocks"/> are the pairs of the index of a day
/// (0 to 6, as in <c>days</c>) and its block. On a phone the columns are narrow; a block shows what fits of its title.
/// </summary>
public sealed class WeekGrid(string labelKey, IReadOnlyList<DayHead> days, IReadOnlyList<(int Day, TimeBlock Block)> blocks) : IComponent
{
    private static readonly string[] WeekdayKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];

    public int FromHour { get; init; } = 8;
    public int ToHour { get; init; } = 18;

    /// <summary>The minute of the day to mark in the column of today (null: no mark).</summary>
    public int? Now { get; init; }

    public void Write(ref Html h)
    {
        var (from, to) = TimeGrid.Window(FromHour, ToHour);
        var rows = (to - from) * 4;
        h.Open(Tag.Div); h.Class("wk"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Div); h.Class("wk-head"u8);
        h.Open(Tag.Span); h.Close(Tag.Span);
        foreach (var d in days)
        {
            h.Open(Tag.Span); h.Class("wk-day"u8); if (d.Today) { h.Class("today"u8); h.Set(Attr.AriaCurrent, "date"); }
            h.Open(Tag.Span); h.T(WeekdayKeys[Math.Clamp(d.Weekday, 1, 7)]); h.Close(Tag.Span);
            h.Open(Tag.B); h.Number(d.DayOfMonth); h.Close(Tag.B);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("tg"u8); h.Class("tg-week"u8); h.Class(TimeGrid.RowsClass(rows));
        TimeGrid.Rail(ref h, from, to);
        for (var d = 0; d < Math.Min(7, days.Count); d++) TimeGrid.Track(ref h, d + 2, rows, days[d].Today);
        for (var d = 0; d < Math.Min(7, days.Count); d++)
        {
            var mine = new List<TimeBlock>();
            foreach (var (day, block) in blocks) if (day == d) mine.Add(block);
            var lanes = TimeGrid.Lanes(mine);
            for (var i = 0; i < mine.Count; i++) TimeGrid.Block(ref h, mine[i], d + 2, from, to, lanes[i].Lane, lanes[i].Lanes);
            if (days[d].Today) TimeGrid.Now(ref h, Now, d + 2, from, to);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>One day of a <see cref="WeekStrip"/>: its head, how many things are due (shown as up to three dots), whether it is the day chosen, and where a press leads (the page of that day; null: not a link).</summary>
public readonly record struct StripDay(DayHead Head, int Due = 0, bool Chosen = false, string? Href = null);

/// <summary>
/// The days of one week in a row (<c>wstrip</c>): the weekday, the date in a round mark (today in the colour of the accent, the chosen day filled) and, under it, a dot for each thing that is due (at most three). The count is also in words for a screen
/// reader. A day with an address is a link, so the choice lives in the address and works without script.
/// </summary>
public sealed class WeekStrip(string labelKey, IReadOnlyList<StripDay> days) : IComponent
{
    private static readonly string[] WeekdayKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];

    /// <summary>How many dots a day with <paramref name="due"/> things shows: none, one, two or three.</summary>
    public static int Dots(int due) => Math.Clamp(due, 0, 3);

    public void Write(ref Html h)
    {
        h.Open(Tag.Nav); h.Class("wstrip"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var d in days)
        {
            var link = d.Href is not null;
            h.Open(link ? Tag.A : Tag.Div); h.Class("ws-day"u8); if (d.Head.Today) h.Class("today"u8); if (d.Chosen) { h.Class("on"u8); h.Set(Attr.AriaCurrent, "page"); }
            if (link) h.Set(Attr.Href, d.Href!);
            h.Open(Tag.Span); h.Class("ws-name"u8); h.T(WeekdayKeys[Math.Clamp(d.Head.Weekday, 1, 7)]); h.Close(Tag.Span);
            h.Open(Tag.B); h.Class("ws-num"u8); h.Number(d.Head.DayOfMonth); h.Close(Tag.B);
            h.Open(Tag.Span); h.Class("ws-dots"u8); h.Set(Attr.AriaHidden, "true");
            for (var i = 0; i < Dots(d.Due); i++) { h.Open(Tag.I); h.Close(Tag.I); }
            h.Close(Tag.Span);
            if (d.Due > 0) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Plural("strip.due", d.Due); h.Close(Tag.Span); }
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
