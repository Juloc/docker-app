using Base.Ui;

namespace Base.Web.Catalogue;

internal static partial class CatalogueForms
{
    /// <summary>Choices the example's own instance cannot take (the part turns the value into something else when it is built, or the example makes it only while it is written): one is made for each value.</summary>
    private static readonly Dictionary<string, Func<object, IComponent>> Factories = new(StringComparer.Ordinal)
    {
        ["Badge.Kind"] = v => Badge.OfText(v.ToString()!, (BadgeKind)v),
        ["Notice.Kind"] = v => new Notice((NoticeKind)v, new T("catalog.card.text")),
        ["LineColumn.Kind"] = v => Lines(new LineColumn("kind", "catalog.lines.kind", (LineKind)v, Options: [new("item", "catalog.lines.item")])),
        ["LineColumn.Wide"] = v => Lines(new LineColumn("name", "catalog.lines.name", Wide: (bool)v), new LineColumn("qty", "catalog.lines.qty", LineKind.Number)),
        ["MediaChoice.Current"] = v => new MediaPlace("catalog.title", new MediaChoice("catalog.media.tab.top", "/base/catalog", Ic.Film, (bool)v)).Choices,
        ["PickList.Search"] = v => new PickList("form-category", CatalogueExamples.CategoryRows()) { Search = (bool)v, Submits = false },
        ["Capsule.IconsOnly"] = v => new Capsule("catalog.nav.label",
            [new NavLink("/base/catalog", "catalog.btn.primary", true, Ic.Check), new NavLink("/base/catalog", "catalog.btn.quiet", false, Ic.X)]) { IconsOnly = (bool)v },
        ["DayHead.Today"] = v => Days(today: (bool)v),
        ["DayMark.State"] = v => Days(new DayMark((MarkState)v)),
        ["DayMark.Dialog"] = v => Days(new DayMark(MarkState.Planned) { Href = "/base/catalog", Dialog = (bool)v }),
        ["DayMarks.Small"] = v => Days(small: (bool)v),
        ["MarkRow.Dialog"] = v => Days(row: r => r with { Href = "/base/catalog", Dialog = (bool)v }),
        ["MarkRow.Pale"] = v => Days(row: r => r with { Pale = (bool)v }),
        ["MarkRow.Selected"] = v => Days(row: r => r with { Href = "/base/catalog", Selected = (bool)v }),
        ["MediaCard.Started"] = v => new MediaCard("The Long Night", "/base/catalog") { Started = (bool)v, Progress = 40, ProgressText = "S3, E1" },
        ["RateChoice.Rating"] = v => new LearnCard(new T("catalog.learn.front"))
        {
            Back = new T("catalog.learn.back"), Revealed = true, RevealHref = "/base/catalog",
            Rate = new RateButtons("/base/catalog", new RateChoice((Base.Core.Rating)v, TimeSpan.FromDays(2))),
        },
    };

    /// <summary>Choices a part takes in a method or inside a value it is given, not in its constructor or a property of its own.</summary>
    private static (Choice, Func<object, IComponent>?)[] ByMethod =>
    [
        (new(typeof(RowAction), "Kind", typeof(RowKind)), v => new RowActionForm((RowKind)v)),
        (new(typeof(MenuBadge), "Tone", typeof(MenuBadgeTone)), null),
        (new(typeof(NumberBox), "ChangeDirection", typeof(ChangeDirection)), v => new NumberBox(Ic.Down, "1.3 GB", "catalog.nav.size") { Change = new NumberChange("+12 %", (ChangeDirection)v) }),
        (new(typeof(FilterItem), "Kind", typeof(FilterKind)), v => new FilterBar("catalog.nav.label", "/base/catalog", [OneFilter((FilterKind)v)])),
        (new(typeof(DayList<>), "ColumnWidth", typeof(DayColumnWidth)), v => new DayList<string>(["Rent"], static _ => new DateOnly(2026, 12, 21), "catalog.nav.label", static (ref Html h, string row) => h.Text(row))
        {
            Today = new DateOnly(2026, 12, 24), Dense = true,
            Columns = [new ColumnCell<string>("catalog.nav.size", static (ref Html h, string _) => h.Text("950.00"), (DayColumnWidth)v)],
        }),
    ];

    private static FilterItem OneFilter(FilterKind kind) => kind switch
    {
        FilterKind.Select => FilterItem.Select("kind", "catalog.nav.label", [new("a", "catalog.btn.primary")], ""),
        FilterKind.Range => FilterItem.Range("from", "to", "catalog.nav.size", "", ""),
        FilterKind.Toggle => FilterItem.Toggle("on", "catalog.btn.quiet", false),
        _ => FilterItem.Multi("kinds", "catalog.nav.label", [new("a", "catalog.btn.primary")]),
    };

    private sealed class RowActionForm(RowKind kind) : IComponent
    {
        public void Write(ref Html h) => RowAction.Link(ref h, "/base/catalog#", Guid.Empty, "", "common.edit", Ic.Edit, kind);
    }

    // one row of three days: the whole example of the day marks is too large to draw once per value
    private static IComponent Days(DayMark? first = null, bool today = false, bool small = false, Func<MarkRow, MarkRow>? row = null)
    {
        var made = new MarkRow("form", "Stretching") { Cells = [first ?? new DayMark(MarkState.Done), new DayMark(MarkState.Planned), new DayMark(MarkState.None)] };
        return new DayMarks("catalog.daymarks.label", [new(1, 21, false), new(2, 22, today), new(3, 23, false)], [row?.Invoke(made) ?? made]) { Small = small };
    }

    /// <summary>The instance of an example that takes a choice, where the first one refuses it or shows nothing of it (0 is the first): "Part.Member" or "Part".</summary>
    private static readonly Dictionary<string, int> Nth = new(StringComparer.Ordinal) { ["Column<>"] = 1, ["MenuItem"] = 1 };

    /// <summary>The example a part's forms are made from, where another one would show nothing (a chart without data, a key that is off).</summary>
    private static readonly Dictionary<string, string> Home = new(StringComparer.Ordinal) { ["Chart"] = "chart-bars", ["LinkButton"] = "buttons" };

    private static IComponent Lines(params LineColumn[] columns) => new LineEditor("f", "catalog.lines.label", FormState.Empty, columns, [], max: 3);

    /// <summary>What is not drawn, and why: "Part.Member" for one choice, "Part" for all of a part's.</summary>
    internal static readonly Dictionary<string, string> NotShown = new(StringComparer.Ordinal)
    {
        ["BoardChange"] = "the data a press on a widget board posts; nothing draws it",
        ["MenuBadge.Tone"] = "drawn by the frame on a place of the menu (see the menu badge example)",
        ["DialogCard.Over"] = "over the whole window: it would cover the catalogue",
        ["FormDialog<>.Over"] = "over the whole window: it would cover the catalogue",
        ["WakeAsk.Over"] = "over the whole window: it would cover the catalogue",
        ["FloatWindowView.Inline"] = "without it the window floats over the whole page",
        ["Launcher.Inline"] = "without it the launcher is the whole phone screen",
        ["SidePanel.Held"] = "without it the panel is fixed to the window's side",
        ["AutoStart.Paused"] = "without it the form sends itself: the page would load for ever",
        ["OutsideFinish.Paused"] = "without it the form sends itself: the page would load for ever",
        ["JobPanel.Live"] = "it asks the server and loads the page again when the job is done",
        ["StepTimeline.Live"] = "it asks the server and loads the page again when the run is done",
        ["DocView.Full"] = "the full form takes the whole window",
        ["WorkspaceStart.Sample"] = "without the sample it needs a page of that workspace",
        ["ZoneChoice.WithDevice"] = "each form holds every time zone (36 kB); the examples show it",
        ["Place"] = "the app's registration of a page; the frame and the menus are made from it",
        ["DeskFrame"] = "the whole desktop in the whole window: see /base/catalog/desk",
        ["MonthChip.Muted"] = "a value inside a month grid's days; the month grid's examples show it",
        ["PartForms"] = "the app's setting of the forms; each part's own Form is shown at the part",
        ["PickList.Submits"] = "no look of its own: with script a press on a row sends the form",
        ["ReleaseStrip.Jump"] = "no look of its own: only where a day's link leads",
        ["SettingsAreas"] = "written by the frame from the app's places; the part itself writes nothing",
        ["SwipeAction.Tone"] = "the colour shows only while a finger swipes a row",
        ["SearchField.Focus"] = "it would take the focus of the catalogue page",
        ["WhenRow.Autofocus"] = "it would take the focus of the catalogue page",
        ["WidgetBoardEdit.Device"] = "one board per page; the board's own bar switches the device",
    };

    /// <summary>Public enums of Base.Ui that no part takes as a constructor parameter or a property, so there is no form to draw.</summary>
    internal static readonly Dictionary<string, string> NoPartTakes = new(StringComparer.Ordinal)
    {
        ["DiffKind"] = "computed from the two texts of a DiffView; its example shows the kinds",
        ["RelativeKind"] = "the result of a time calculation; written as words",
        ["AppFrame"] = "the app's setting of its frame", ["PageWindow"] = "how a link to a page opens; no look",
        ["Radius"] = "the app's look (BaseAppOptions.Look)", ["Density"] = "the app's look (BaseAppOptions.Look)", ["Elevation"] = "the app's look (BaseAppOptions.Look)", ["Hover"] = "the app's look (BaseAppOptions.Look)",
        ["Font"] = "the app's look (BaseAppOptions.Look)", ["Side"] = "the app's look (BaseAppOptions.Look)",
        ["ChatState"] = "where an answer of a chat stands; the Chat example and /base/catalog/chat show them", ["ChatWho"] = "who wrote a message; the two sides of the Chat example",
    };
}
