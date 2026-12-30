using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>Long lists with made-up rows, served in parts: one that goes on by itself in an area, and one with page numbers (a sample page of its own, since its key stands in the page's bar).</summary>
internal static partial class CatalogueExamples
{
    internal const int LongTotal = 240, LongStep = 25;
    private static readonly string[] LongNames = ["Air the radiator", "Check an invoice", "Clean the windows", "Build a shelf", "Count the stock", "Sort the letters", "Water the plants", "File the papers", "Move a date", "Compare the list"];

    internal static ListRow LongRow(int number) =>
        new(new Lead(Ic.Folder), new Text(LongNames[number % LongNames.Length] + " " + number), new Text("Entry " + number + " of " + LongTotal)) { Href = "/base/catalog?only=long-list-in-an-area&entry=" + number, Id = "long-" + number };

    /// <summary>The rows after the first <paramref name="after"/>, as a part answers them: the items and the next pager.</summary>
    internal static IComponent LongRows(int after)
    {
        var rows = new List<IComponent>();
        for (var n = after + 1; n <= Math.Min(after + LongStep, LongTotal); n++) rows.Add(LongRow(n));
        rows.Add(LongPager(after + LongStep));
        return new El(Tag.Ul, [.. rows]).Class("list");
    }

    private static Pager LongPager(int shown) =>
        new(shown < LongTotal ? "/base/catalog?only=long-list-in-an-area&after=" + shown : null) { Part = shown < LongTotal ? "/base/catalog/long/rows?after=" + shown : null, Into = "long-area" };

    internal const int PagedTotal = 1384;

    [Example("Parts with script", "Long list with page numbers", "A list that knows its number of rows says where the person is and jumps: \"Page 3 of 28\" in the page's bar on a computer and in the three dots on a phone, with the rows shown, one stepper and 25, 50 or 100 rows per page (kept per list and browser, read by the server). ListPlace.Of bounds the page and the size; the ListSpec's Place does the rest. The sample is a page of 1,384 made-up rows.", typeof(ListPlace), typeof(PageKey))]
    private static IComponent PagedListExample()
    {
        // show
        // Load:  var place = ListPlace.Of(c, "things", total);  then read place.Size rows after place.Skip
        // Spec:  Items = rows, Rows = ..., Place = place
        return new LinkButton("/base/catalog/paged", "catalog.nav.open", ButtonKind.Tonal);
        // end
    }

    [Example("Parts with script", "Day list under what stays", "The head of a day sticks right under whatever stays on top, with nothing showing between or above, and the server says it all in the stylesheet (--day-top): no script measures. Three ways: a day list without a search bar (under the top bar of a phone, at the very top on a computer); with a list bar whose search does not stay on a phone (it is behind the key in the top bar; on a computer the search stays); and with PageBody.SearchInPage (search and filter chips stay on every width, the chips in one line).", typeof(DayList<>), typeof(Toolbar))]
    private static IComponent DayListStaysExample()
    {
        // show
        // page.SearchInPage();                                       // the search and its chips stay on a phone too
        // page.Add(new Toolbar("key", path) { Search = true, Chips = chips });      // a part of the page itself, before the list
        // page.Add(new DayList<Row>(rows, day, "key", title) { Today = today, HeadAbove = true });
        return new El(Tag.Div,
            new LinkButton("/base/catalog/days-under", "catalog.nav.open", ButtonKind.Tonal),
            new LinkButton("/base/catalog/days-under?bar=plain", "catalog.nav.open", ButtonKind.Tonal),
            new LinkButton("/base/catalog/days-under?bar=stays", "catalog.nav.open", ButtonKind.Tonal));
        // end
    }

    [Example("Parts with script", "Long list in an area", "A list in an area that scrolls by itself (an element with the class list-area, 400 px high; at its end the page scrolls on, and on a phone the list is in the page). The pager loads against the area, not the window: rows come about 600 px ahead of the end, one load at a time, a row-high line says when they are on their way or could not be loaded, and with script no link is seen.", typeof(Pager))]
    private static IComponent LongAreaExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Ul, Enumerable.Range(1, LongStep).Select(n => (IComponent)LongRow(n)).ToArray()).Class("list").Set(Attr.Id, "long-area"),
            LongPager(LongStep)).Class("list-area");
        // end
    }
}

/// <summary>The next rows of the catalogue's long list.</summary>
[Part("/base/catalog/long/rows", Base.Service.Permissions.Session)]
internal sealed class CatalogueLongRowsPart : Part
{
    private int _after;

    public override ValueTask Load(PageContext c)
    {
        _after = Math.Clamp(c.QueryInt("after") ?? 0, 0, CatalogueExamples.LongTotal);
        return ValueTask.CompletedTask;
    }

    public override string? TitleKey => "catalog.title";

    public override IComponent Define() => CatalogueExamples.LongRows(_after);
}

/// <summary>A sample page for the long list of a <see cref="ListSpec{T}"/>: made-up rows after a cursor, which go on by scrolling the page. A row leads to the entry page; <c>?bar=1</c> gives both the bar at the bottom of the frame (a soft page change).</summary>
[Page("/base/catalog/long-list", Base.Service.Permissions.Session)]
internal sealed class CatalogueLongListPage : Page
{
    private int _after;
    private bool _bar;

    public override ValueTask Load(PageContext c)
    {
        _after = Math.Clamp(c.QueryInt("after") ?? 0, 0, CatalogueExamples.LongTotal);
        _bar = c.Query("bar") == "1";
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        var shown = Math.Min(_after + CatalogueExamples.LongStep, CatalogueExamples.LongTotal);
        var bar = _bar ? "&bar=1" : "";
        new ListSpec<int>
        {
            TitleKey = "catalog.title",
            Items = [.. Enumerable.Range(_after + 1, shown - _after)],
            Rows = new() { Name = static n => "Entry " + n, Href = n => "/base/catalog/long-entry?n=" + n + bar },
            Next = shown < CatalogueExamples.LongTotal ? "/base/catalog/long-list?after=" + shown + bar : null,
        }.Apply(page);
        if (_bar) page.FrameBar(new FrameBarDemo());
    }
}

/// <summary>The entry page of the long list: the way back is the page's own back link.</summary>
[Page("/base/catalog/long-entry", Base.Service.Permissions.Session)]
internal sealed class CatalogueLongEntryPage : Page
{
    private int _n;
    private bool _bar;

    public override ValueTask Load(PageContext c)
    {
        _n = Math.Clamp(c.QueryInt("n") ?? 1, 1, CatalogueExamples.LongTotal);
        _bar = c.Query("bar") == "1";
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.title").Back(_bar ? "/base/catalog/long-list?bar=1" : "/base/catalog/long-list");
        if (_bar) page.FrameBar(new FrameBarDemo());
        page.Add(new El(Tag.P, new Text("Entry " + _n)));
    }
}

/// <summary>A sample page for a long <see cref="SplitList"/> beside an entry (from 1280 px): its rows go on by scrolling its own side.</summary>
[Page("/base/catalog/long-split", Base.Service.Permissions.Session)]
internal sealed class CatalogueLongSplitPage : Page
{
    private int _after, _entry;
    private SplitDivider? _divider;

    public override ValueTask Load(PageContext c)
    {
        _after = Math.Clamp(c.QueryInt("after") ?? 0, 0, CatalogueExamples.LongTotal);
        _entry = Math.Clamp(c.QueryInt("entry") ?? 0, 0, CatalogueExamples.LongTotal);
        _divider = c.Query("divider") switch { "side" => SplitDivider.Side, "below" => SplitDivider.Below, _ => null };
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.title");
        var shown = Math.Min(_after + CatalogueExamples.LongStep, CatalogueExamples.LongTotal);
        var rows = Enumerable.Range(_after + 1, shown - _after).Select(n => new SplitRow("s" + n, "/base/catalog/long-split?entry=" + n, "Entry " + n, "Mon") { Current = n == _entry });
        page.Add(new SplitView(
            new SplitPane(new SplitList("/base/catalog/long-split", "catalog.split.list", rows) { MoreHref = shown < CatalogueExamples.LongTotal ? "/base/catalog/long-split?after=" + shown : null }) { TitleKey = "catalog.split.list" },
            new SplitPane(new El(Tag.P, new Text(_entry == 0 ? "Choose an entry." : "Entry " + _entry))) { Title = "Entry" }) { Divider = _divider });
    }
}

/// <summary>The sample page of a long list with page numbers.</summary>
[Page("/base/catalog/paged", Base.Service.Permissions.Session)]
internal sealed class CataloguePagedPage : ListPage<int>
{
    private ListPlace _place = null!;

    public override ValueTask Load(PageContext c)
    {
        _place = ListPlace.Of(c, "catalog-paged", CatalogueExamples.PagedTotal);
        return ValueTask.CompletedTask;
    }

    protected override ListSpec<int> Spec() => new()
    {
        TitleKey = "catalog.title",
        Items = [.. Enumerable.Range((int)_place.Skip + 1, (int)(_place.To - _place.Skip))],
        Rows = new() { Name = static n => "Entry " + n, Href = static n => "/base/catalog?only=long-list-in-an-area&entry=" + n },
        Place = _place,
    };
}

/// <summary>A sample page for a long table with groups: 120 made-up rows in three groups, 25 a page after a cursor, which go on by themselves. A group goes on into the next page; a row has a check box, a menu and a detail.</summary>
[Page("/base/catalog/long-groups", Base.Service.Permissions.Session)]
internal sealed class CatalogueLongGroupsPage : Page
{
    private const int Step = 25, Total = 120, InGroup = 40;
    private int _after;
    private bool _bar;

    private Column<int>[] Columns() =>
    [
        new("catalog.split.list", static (ref Html h, int n) => h.Text("Row " + n)) { Link = (ref Html h, int n) => h.Set(Attr.Href, "/base/catalog/long-entry?n=" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + (_bar ? "&bar=1" : "")) },
        new("chart.total", static (ref Html h, int n) => h.Text("Value " + n)) { Hideable = true },
    ];

    public override ValueTask Load(PageContext c)
    {
        _after = Math.Clamp(c.QueryInt("after") ?? 0, 0, Total);
        _bar = c.Query("bar") == "1";
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.title");
        var shown = Math.Min(_after + Step, Total);
        var groups = Enumerable.Range(_after + 1, shown - _after).GroupBy(n => (n - 1) / InGroup).Select(g => new TableGroup<int>("Group " + (g.Key + 1), [.. g])).ToArray();
        var rows = new Say("table.shown", ("n", (shown - _after).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        page.Add(new Table<int>(new TableGroups<int>(groups), Columns(), "catalog.title")
        {
            Explorer = true,
            Key = "catalog-groups",
            Status = new TableStatus(new Say("catalog.split.list")),          // the bar with "Select", as a list with a search has it
            Detail = static (ref Html h, int n) => h.Text("Detail of row " + n),
            RowMenu = new TableMenu<int>(static n => new Guid(n, 0, 0, new byte[8]), MenuItem.Link("common.edit", "/base/catalog/long-entry?n=" + TableMenu<int>.IdMark, Ic.Edit)),
            Selection = new TableSelection<int>("/base/catalog/long-groups", "id", static (ref Html h, int n) => h.Set(Attr.Value, n.ToString(System.Globalization.CultureInfo.InvariantCulture)), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
            Foot = new El(Tag.Div, rows, new Pager(shown < Total ? "/base/catalog/long-groups?after=" + shown + (_bar ? "&bar=1" : "") : null)).Class("table-foot-row"),
        });
        if (_bar) page.FrameBar(new FrameBarDemo());          // a soft page change, as the long list has
    }
}

/// <summary>A sample page for a long <see cref="DayList{TRow}"/> whose earlier days have no part: 100 made-up rows, seven a day, 25 a page after a cursor, so a day goes on into the next page.</summary>
[Page("/base/catalog/long-days", Base.Service.Permissions.Session)]
internal sealed class CatalogueLongDaysPage : Page
{
    private const int Step = 25, Total = 100;
    private static readonly DateOnly First = new(2026, 12, 20);
    private int _after;

    public override ValueTask Load(PageContext c)
    {
        _after = Math.Clamp(c.QueryInt("after") ?? 0, 0, Total);
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.title");
        var shown = Math.Min(_after + Step, Total);
        page.Add(new DayList<int>([.. Enumerable.Range(_after + 1, shown - _after)], static n => First.AddDays(-((n - 1) / 7)), "catalog.live.days.label", static (ref Html h, int n) => h.Text("Row " + n))
        {
            Today = First,
            Link = static (ref Html h, int n) => h.Set(Attr.Href, "/base/catalog/long-entry?n=" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Earlier = shown < Total ? new DayMore("/base/catalog/long-days?after=" + shown) : null,
        });
    }
}

/// <summary>A sample page for the day list under what stays on top, the three ways: no list bar, <c>?bar=plain</c> (a search that does not stay on a phone) and <c>?bar=stays</c> (<see cref="PageBody.SearchInPage"/>), with a filter chip.</summary>
[Page("/base/catalog/days-under", Base.Service.Permissions.Session)]
internal sealed class CatalogueDaysUnderPage : Page
{
    private static readonly DateOnly First = new(2026, 12, 20);
    private string? _bar;

    public override ValueTask Load(PageContext c)
    {
        _bar = c.Query("bar") is "plain" or "stays" ? c.Query("bar") : null;
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.title");
        if (_bar == "stays") page.SearchInPage();
        if (_bar is not null)
            page.Add(new Toolbar("catalog.split.list", "/base/catalog/days-under") { Search = true, Keep = [("bar", _bar)], Chips = [new ToolbarChip("Groceries", "/base/catalog/days-under?bar=" + _bar)] });
        page.Add(new DayList<int>([.. Enumerable.Range(1, 60)], static n => First.AddDays(-((n - 1) / 4)), "catalog.live.days.label", static (ref Html h, int n) => h.Text("Row " + n)) { Today = First, HeadAbove = true });
    }
}
