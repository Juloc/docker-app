using System.Globalization;

namespace Base.Ui;

/// <summary>One entry of a day of an <see cref="Agenda"/>: its title, when it is ("09:00–10:30 · To-do", "all day": the page writes it), a category colour (0 to 9), where it leads, an optional icon name before the title and its <see cref="BlockState"/>.</summary>
public readonly record struct AgendaEntry(string Title, string When, int Cat = 0, string? Href = null, string? Mark = null, BlockState State = BlockState.Normal)
{
    /// <summary>The page behind <see cref="Href"/> opens as a dialog over this one (<see cref="LinkButton.Dialog"/>); without script it is a page of its own.</summary>
    public bool Dialog { get; init; }

    /// <summary>The category colour (0 to 9) of the calendar the entry is in, as a stripe at the left of its plate or line, when the entry's own colour (<see cref="Cat"/>) differs; null: no stripe.</summary>
    public int? Edge { get; init; }

    /// <summary>Where it is: a column of its own after the title on a wide screen, so the time column stays a time; on a phone a line in the plate. Write only the time in <see cref="When"/> then.</summary>
    public string? Place { get; init; }

    /// <summary>The entry whose details stand beside the list (<c>aria-current</c>).</summary>
    public bool Selected { get; init; }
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
/// An entry over several days of an <see cref="Agenda"/> with <see cref="Agenda.Runs"/>: a key that stays the same from one piece of the list to the next (1 to 60 characters of letters, digits, dash and underscore), its title, when it is as the page
/// writes it ("to 6 Jan"), its category colour, its real first and last day and where it leads.
/// </summary>
public sealed record AgendaRun(string Key, string Title, string When, int Cat, DateOnly From, DateOnly To, string? Href = null)
{
    /// <summary>As <see cref="AgendaEntry.Dialog"/>.</summary>
    public bool Dialog { get; init; }

    /// <summary>As <see cref="AgendaEntry.Selected"/>: the band is marked.</summary>
    public bool Selected { get; init; }

    /// <summary>As <see cref="AgendaEntry.Edge"/>.</summary>
    public int? Edge { get; init; }
}

/// <summary>
/// Google's schedule view (<c>sched</c>): the days in order, a heading for each month, a row for each day with the weekday over a round date at the left (today filled in the accent) and the entries of that day at the right.
/// On a wide screen an entry is a row: a dot in its colour, the time, the title; on a phone it is a coloured plate with the title over the time. A page passes only the days that have entries. Server markup and style only, no script.
/// </summary>
public sealed class Agenda(string labelKey, DateOnly today, IReadOnlyList<AgendaDay> days) : IComponent
{
    /// <summary>A narrow list, for the left side of a <see cref="SplitView"/>: at every width the title first, the time and place in a quiet line below, a dot in the colour, the <see cref="AgendaEntry.Selected"/> entry marked.</summary>
    public bool Narrow { get; init; }

    /// <summary>For a piece that is loaded later: any day of the last month the list already shows. It writes no card around the rows (they go into the list) and no heading for that month again.</summary>
    public DateOnly? After { get; init; }

    /// <summary>
    /// Entries over several days (null: none, and the list is written as ever). With it (also empty) the list is a table: a row a day, two lanes before the entries, a run one band down its rows, named once and vertically (the name stays in sight while
    /// scrolling); a band that is too short for its name, and a third run at the same time, is an entry of its first day. Days that only hold runs are one low row. <see cref="AgendaDay"/> with no entries is a row of its own. Set <see cref="RunsFrom"/>,
    /// <see cref="RunsTo"/> and, for a list that loads more, <see cref="Id"/> (the pager's <see cref="Pager.Into"/>).
    /// </summary>
    public IReadOnlyList<AgendaRun>? Runs { get; init; }

    /// <summary>With <see cref="Runs"/>: the first and the last day this list (or piece) holds; a run is cut to them and its end is flat where it goes on.</summary>
    public DateOnly RunsFrom { get; init; }

    /// <summary>See <see cref="RunsFrom"/>.</summary>
    public DateOnly RunsTo { get; init; }

    /// <summary>With <see cref="Runs"/> for a later piece: the lanes the runs before had (<see cref="LanesOf"/>; -1: it has none). A key that is not in <see cref="Runs"/> is ignored.</summary>
    public IReadOnlyDictionary<string, int>? Lanes { get; init; }

    /// <summary>With <see cref="Runs"/>: the id of the table, 1 to 40 characters of a-z, 0-9, dash, underscore.</summary>
    public string? Id { get; init; }

    private const int DayRow = 60, Line = 34, StillRow = 28, MonthRow = 36, Letter = 8, NamePadding = 16, Margin = 6;

    /// <summary>The lane (0 or 1; -1: none, two others run then) of every run of <paramref name="runs"/>: those of <paramref name="before"/> stay, the others take the first lane that is free on all their days, in the order they begin.</summary>
    public static Dictionary<string, int> LanesOf(IReadOnlyList<AgendaRun> runs, IReadOnlyDictionary<string, int>? before = null)
    {
        var lanes = new Dictionary<string, int>(runs.Count, StringComparer.Ordinal);
        var taken = new List<AgendaRun>[] { [], [] };
        foreach (var run in runs)
        {
            if (before is null || !before.TryGetValue(run.Key, out var lane) || lanes.ContainsKey(run.Key)) continue;
            lanes[run.Key] = lane is 0 or 1 ? lane : -1;
            if (lane is 0 or 1) taken[lane].Add(run);
        }
        foreach (var run in runs.OrderBy(r => r.From).ThenByDescending(r => r.To).ThenBy(r => r.Key, StringComparer.Ordinal))
        {
            if (lanes.ContainsKey(run.Key)) continue;
            var lane = -1;
            for (var i = 0; i < taken.Length && lane < 0; i++)
                if (!taken[i].Any(o => o.From <= run.To && run.From <= o.To)) lane = i;
            lanes[run.Key] = lane;
            if (lane >= 0) taken[lane].Add(run);
        }
        return lanes;
    }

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
        if (Runs is not null) { WriteRuns(ref h); return; }
        if (After is null)
        {
            h.Open(Tag.Section); h.Class("card"u8); h.Class("sched"u8); if (Narrow) h.Class("narrow"u8); if (days.Any(d => d.Cards is not null)) h.Class("has-cards"u8); h.AttrT(Attr.AriaLabel, labelKey);
            if (Title is { Length: > 0 }) { h.Open(Tag.H2); h.Class("sm-title"u8); h.Text(Title); h.Close(Tag.H2); }
        }
        var month = After is { } after ? (after.Year, after.Month) : (Year: 0, Month: 0);
        foreach (var d in days)
        {
            if (Title is null && (d.Day.Year, d.Day.Month) != month)
            {
                month = (d.Day.Year, d.Day.Month);
                h.Open(Tag.H2); h.Class("sm-title"u8); h.T(MonthKeys[d.Day.Month]); h.Text(" "); h.Text(d.Day.Year.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.H2);
            }
            h.Open(Tag.Div); h.Class("srow"u8);
            WriteDate(ref h, d.Day, d.Href);
            h.Open(Tag.Div); h.Class("se-list"u8);
            foreach (var e in d.Entries) WriteEntry(ref h, e);
            WriteRest(ref h, d);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        if (days.Count == 0 && NoneKey is not null) { h.Open(Tag.P); h.Class("se-none"u8); h.T(NoneKey); h.Close(Tag.P); }
        if (After is null) h.Close(Tag.Section);
    }

    private void WriteDate(ref Html h, DateOnly day, string? href)
    {
        var isToday = day == today;
        h.Open(href is null ? Tag.Div : Tag.A); h.Class("sd"u8); if (isToday) { h.Class("today"u8); h.Set(Attr.AriaCurrent, "date"); }
        if (href is not null) h.Set(Attr.Href, href);
        h.Open(Tag.Span); h.Class("sd-w"u8); h.T(WeekdayKeys[(((int)day.DayOfWeek + 6) % 7) + 1]); h.Close(Tag.Span);
        h.Open(Tag.B); h.Class("sd-n"u8); h.Number(day.Day); h.Close(Tag.B);
        h.Close(href is null ? Tag.Div : Tag.A);
    }

    private void WriteEntry(ref Html h, AgendaEntry e)
    {
        h.Open(e.Href is null ? Tag.Div : Tag.A); h.Class("se"u8); h.Class(PartWords.Category(e.Cat)); TimeGrid.StateClass(ref h, e.State); TimeGrid.EdgeClass(ref h, e.Edge);
        if (e.Href is not null) h.Set(Attr.Href, e.Href);
        if (e.Selected) h.Set(Attr.AriaCurrent, "true");
        if (e is { Href: not null, Dialog: true }) TimeGrid.OpensDialog(ref h);
        h.Open(Tag.B); TimeGrid.Marks(ref h, e.Mark, e.State); h.Text(e.Title); TimeGrid.StateWord(ref h, e.State); h.Close(Tag.B);
        h.Open(Tag.Span); h.Text(e.When);
        if (e.Place is { Length: > 0 } place)
        {
            if (Narrow) { h.Text(" · "); h.Text(place); }
            else { h.Close(Tag.Span); h.Open(Tag.Span); h.Class("se-place"u8); h.Text(place); }
        }
        h.Close(Tag.Span);
        h.Close(e.Href is null ? Tag.Div : Tag.A);
    }

    private static void WriteRest(ref Html h, AgendaDay d)
    {
        if (d.Cards is { Count: > 0 } cards) { h.Open(Tag.Div); h.Class("se-cards"u8); foreach (var c in cards) c.Write(ref h); h.Close(Tag.Div); }
        if (d.NoneKey is { } none && d.Entries.Count == 0 && d.Cards is not { Count: > 0 }) { h.Open(Tag.P); h.Class("se-none"u8); h.T(none); h.Close(Tag.P); }
    }

    /* ---- the table of a list with runs ---- */

    // one row of the table: a month's name, a day, or a stretch of days that only hold runs
    private sealed class Row
    {
        public DateOnly First;
        public DateOnly Last;
        public AgendaDay? Day;
        public bool Month;
        public bool Dated;
        public readonly List<AgendaEntry> RunEntries = [];

        /// <summary>The first day of a band with nothing else on it: when the band is, for its name stands alone.</summary>
        public string? When;
    }

    private sealed class Band
    {
        public required AgendaRun Run;
        public int Lane;
        public int Top;
        public int Span;
        public string? Name;
        public DateOnly First;
        public DateOnly Last;
    }

    private void WriteRuns(ref Html h)
    {
        h.Use("c/AgendaRuns.css");
        h.Use("c/AgendaRuns.js");
        if (Id is not null && !BottomSheet.IsId(Id)) throw new ArgumentException("A list id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(Id));
        var runs = Runs!.Where(r => r.From <= RunsTo && r.To >= RunsFrom && r.From <= r.To).OrderBy(r => r.From).ThenByDescending(r => r.To).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
        var lanes = LanesOf(runs, Lanes);
        var rows = Rows(runs);
        var bands = new List<Band>();
        foreach (var run in runs)
        {
            var from = run.From > RunsFrom ? run.From : RunsFrom;
            var to = run.To < RunsTo ? run.To : RunsTo;
            var top = rows.FindIndex(r => !r.Month && r.First == from);
            var end = rows.FindLastIndex(r => !r.Month && r.Last <= to);
            if (top < 0 || end < top) continue;
            // a run that goes on from the piece before was named there; a band then also covers the month's name above its first row
            var named = After is not null && run.From < RunsFrom && Lanes?.ContainsKey(run.Key) == true;
            var entry = new AgendaEntry(run.Title, run.When, run.Cat, run.Href) { Dialog = run.Dialog, Selected = run.Selected, Edge = run.Edge };
            if (lanes[run.Key] < 0)
            {
                if (!named) rows[top].RunEntries.Add(entry);
                continue;
            }
            var band = new Band { Run = run, First = RunsFrom, Last = RunsTo, Lane = lanes[run.Key], Top = After is not null && run.From < RunsFrom && top > 0 && rows[top - 1].Month ? top - 1 : top };
            band.Span = end - band.Top + 1;
            if (!named)
            {
                var room = -NamePadding - (run.From >= RunsFrom ? Margin : 0) - (run.To <= RunsTo ? Margin : 0);
                for (var i = band.Top; i <= end; i++) room += Height(rows[i]);
                var both = run.Title + " · " + run.When;
                band.Name = both.Length * Letter <= room ? both : run.Title.Length * Letter <= room ? run.Title : null;
                if (band.Name is null) rows[top].RunEntries.Add(entry);
                else if (band.Name != both && run.From >= RunsFrom) rows[top].When ??= run.When;
            }
            bands.Add(band);
        }

        if (After is null)
        {
            h.Open(Tag.Section); h.Class("card"u8); h.Class("sched"u8); if (Narrow) h.Class("narrow"u8); h.Class("has-runs"u8); h.AttrT(Attr.AriaLabel, labelKey);
            if (Title is { Length: > 0 }) { h.Open(Tag.H2); h.Class("sm-title"u8); h.Text(Title); h.Close(Tag.H2); }
            h.Open(Tag.BRuns);
        }
        h.Open(Tag.Table); h.Class("sa"u8); h.Set(Attr.Role, "presentation");
        if (After is null) { if (Id is not null) h.Set(Attr.Id, Id); }
        else h.Set(Attr.Data("id"), "sa-" + RunsFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        h.Open(Tag.Tbody);
        for (var i = 0; i < rows.Count; i++) WriteRow(ref h, rows[i], i, bands, runs);
        h.Close(Tag.Tbody);
        h.Close(Tag.Table);
        if (rows.Count == 0 && NoneKey is not null) { h.Open(Tag.P); h.Class("se-none"u8); h.T(NoneKey); h.Close(Tag.P); }
        if (After is null) { h.Close(Tag.BRuns); h.Close(Tag.Section); }
    }

    // the rows: the days given, and the other days of the runs as stretches that end where a run begins or ends and at the end of a month
    private List<Row> Rows(List<AgendaRun> runs)
    {
        var given = days.ToDictionary(d => d.Day);
        var covered = new SortedSet<DateOnly>(given.Keys);
        foreach (var run in runs)
            for (var day = run.From > RunsFrom ? run.From : RunsFrom; day <= run.To && day <= RunsTo; day = day.AddDays(1)) covered.Add(day);
        var begins = new HashSet<DateOnly>(runs.Select(r => r.From));
        var starts = new HashSet<DateOnly>(runs.Select(r => r.To.AddDays(1)));
        var rows = new List<Row>();
        var month = After is { } after ? (after.Year, after.Month) : (Year: 0, Month: 0);
        Row? still = null;
        foreach (var day in covered)
        {
            if (Title is null && (day.Year, day.Month) != month)
            {
                month = (day.Year, day.Month);
                rows.Add(new Row { First = day, Last = day, Month = true });
                still = null;
            }
            // the first day of a run has its date, so one sees where it starts (and a title beside it has its day)
            if (given.TryGetValue(day, out var d) || begins.Contains(day)) { rows.Add(new Row { First = day, Last = day, Day = d, Dated = true }); still = null; continue; }
            if (still is not null && still.Last.AddDays(1) == day && !starts.Contains(day)) { still.Last = day; continue; }
            rows.Add(still = new Row { First = day, Last = day });
        }
        return rows;
    }

    // the least height a row has (the plates of a phone and the lines of a wide screen are all at least this high)
    private static int Height(Row row)
    {
        if (row.Month) return MonthRow;
        if (!row.Dated) return StillRow;
        return Math.Max(DayRow, 12 + (Line * (row.Day?.Entries.Count ?? 0)));
    }

    private void WriteRow(ref Html h, Row row, int index, List<Band> bands, List<AgendaRun> runs)
    {
        h.Open(Tag.Tr);
        if (row.Month) h.Class("sa-month"u8);
        else
        {
            h.Class("t-row"u8);
            if (!row.Dated) h.Class("sa-quiet"u8);
            h.Set(Attr.Data("day"), row.First.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        h.Open(Tag.Td); h.Class("sa-d"u8);
        if (!row.Month && row.Dated) WriteDate(ref h, row.First, row.Day?.Href);
        h.Close(Tag.Td);
        for (var lane = 0; lane < 2; lane++)
        {
            var covering = bands.Find(b => b.Lane == lane && b.Top <= index && index < b.Top + b.Span);
            if (covering is null) { h.Open(Tag.Td); h.Class("sa-lane"u8); h.Close(Tag.Td); continue; }
            if (covering.Top == index) WriteBand(ref h, covering);
        }
        h.Open(Tag.Td); h.Class("sa-body"u8);
        if (row.Month) { h.Open(Tag.H2); h.Class("sm-title"u8); h.T(MonthKeys[row.First.Month]); h.Text(" "); h.Text(row.First.Year.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.H2); }
        else
        {
            if (!row.Dated)
            {
                h.Open(Tag.P); h.Class("sa-still"u8); WriteStretch(ref h, row.First, row.Last); h.Close(Tag.P);
            }
            else
            {
                h.Open(Tag.Div); h.Class("se-list"u8);
                foreach (var e in row.RunEntries) WriteEntry(ref h, e);
                if (row.Day is { } day) { foreach (var e in day.Entries) WriteEntry(ref h, e); WriteRest(ref h, day); }
                else if (row is { When: { } when, RunEntries.Count: 0 }) { h.Open(Tag.P); h.Class("sa-still"u8); h.Text(when); h.Close(Tag.P); }
                h.Close(Tag.Div);
            }
            // the bands are colour and a name: each day says in words what runs
            foreach (var run in runs)
                if (run.From <= row.Last && run.To >= row.First) { h.Open(Tag.Span); h.Class("sr-only"u8); h.T("agenda.running", ("title", run.Title)); h.Close(Tag.Span); }
        }
        h.Close(Tag.Td);
        h.Close(Tag.Tr);
    }

    private static void WriteBand(ref Html h, Band band)
    {
        var run = band.Run;
        h.Open(Tag.Td); h.Class("sa-lane"u8); h.Class("sa-on"u8); if (band.Span > 1) h.Set(Attr.RowSpan, band.Span.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.Data("run"), run.Key);
        // a band that only has its colour is no second way to the entry: the line with its name is
        var quiet = band.Name is null;
        h.Open(run.Href is null ? Tag.Div : Tag.A); h.Class("sa-band"u8); h.Class(PartWords.Category(run.Cat)); TimeGrid.EdgeClass(ref h, run.Edge);
        if (run.From >= band.First) h.Class("sa-s"u8);
        if (run.To <= band.Last) h.Class("sa-e"u8);
        if (run.Href is not null) h.Set(Attr.Href, run.Href);
        if (run.Selected) h.Set(Attr.AriaCurrent, "true");
        if (run is { Href: not null, Dialog: true }) TimeGrid.OpensDialog(ref h);
        if (quiet && run.Href is not null) { h.Set(Attr.Tabindex, "-1"); h.Set(Attr.AriaHidden, "true"); }
        if (band.Name is { } name) { h.Open(Tag.Span); h.Class("sa-name"u8); h.Text(name); h.Close(Tag.Span); }
        h.Close(run.Href is null ? Tag.Div : Tag.A);
        h.Close(Tag.Td);
    }

    private static void WriteStretch(ref Html h, DateOnly first, DateOnly last)
    {
        var month = h.Plain("fmt.month." + first.Month.ToString(CultureInfo.InvariantCulture));
        if (first == last) h.T("agenda.day", ("day", first.Day.ToString(CultureInfo.InvariantCulture)), ("month", month));
        else h.T("agenda.days", ("from", first.Day.ToString(CultureInfo.InvariantCulture)), ("to", last.Day.ToString(CultureInfo.InvariantCulture)), ("month", month));
    }
}
