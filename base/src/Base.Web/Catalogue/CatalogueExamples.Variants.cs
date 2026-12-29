using System.Globalization;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The variants of cards and lists (L2, decision 387): what an app may choose as its default in <c>Look.Cards</c> and <c>Look.Lists</c>, and what a single card, list or table may name for itself. Every example names its variant,
/// so it shows the same whatever the app's default is. The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.
/// </summary>
internal static partial class CatalogueExamples
{
    [Example("Frame", "Card variants", "Soft is the card as it was (a light ground on a soft shadow), Flat the quiet fill without a shadow, Open no ground at all (title and content), Fill the accent as the ground with on-accent text, for the one number that matters on a page. The app chooses its default in Look.Cards (data-cards); Variant names a single card's own. No variant has a line.", typeof(CardVariant))]
    private static IComponent CardVariantsExample()
    {
        // show
        IComponent Body() => new El(Tag.Div,
            new El(Tag.P, new T("catalog.var.card.text")).Class("muted"),
            new Meter(61, 100) { LabelKey = "catalog.var.card.meter" });
        return new El(Tag.Div,
            new Card("catalog.var.card.soft", Body()) { Variant = CardVariant.Soft },
            new Card("catalog.var.card.flat", Body()) { Variant = CardVariant.Flat },
            new Card("catalog.var.card.open", Body()) { Variant = CardVariant.Open },
            new Card("catalog.var.card.fill", Body()) { Variant = CardVariant.Fill }).Class("stack");
        // end
    }

    [Example("Lists", "Dense list", "Low rows (--row-h of the look), the tile is a small status dot in the tone of the row, every second row tinted with the quiet fill instead of a line between them. RowList { Variant = ListVariant.Dense }; the app's default is Look.Lists (data-lists).", typeof(ListVariant))]
    private static IComponent DenseListExample()
    {
        // show
        return new Card("catalog.var.list.dense",
            new RowList(
                new ListRow(new Lead(Ic.Cpu, "c"), new Text("web-server"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done")),
                new ListRow(new Lead(Ic.Memory, "c"), new Text("database"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done")),
                new ListRow(new Lead(Ic.Disk, "d"), new Text("backups"), new T("catalog.var.sub.late"), Badge.Danger("catalog.badge.failed")) { Danger = true },
                new ListRow(new Lead(Ic.Inbox), new Text("queue"), new T("catalog.var.sub.idle"), Badge.Wait("catalog.badge.new")),
                new ListRow(new Lead(Ic.Check, "c"), new Text("report"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done"))
            ) { Variant = ListVariant.Dense });
        // end
    }

    [Example("Lists", "Grouped list", "Rows in groups: a small title and its rows in one block, the groups parted by space only. A RowGroup holds the rows; the RowList says Variant = ListVariant.Group. In a card the block is the quiet fill, on its own it is card-like.", typeof(RowGroup))]
    private static IComponent GroupedListExample()
    {
        // show
        return new RowList(
            new RowGroup("catalog.var.group.running",
                new ListRow(new Lead(Ic.Cpu, "c"), new Text("web-server"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done")),
                new ListRow(new Lead(Ic.Memory, "c"), new Text("database"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done"))),
            new RowGroup("catalog.var.group.attention",
                new ListRow(new Lead(Ic.Disk, "d"), new Text("backups"), new T("catalog.var.sub.late"), Badge.Danger("catalog.badge.failed")) { Danger = true },
                new ListRow(new Lead(Ic.Inbox), new Text("queue"), new T("catalog.var.sub.idle"), Badge.Wait("catalog.badge.new")))
        ) { Variant = ListVariant.Group };
        // end
    }

    [Example("Lists", "List as tiles", "One tile per row in a grid, two columns on a phone: the tile holds the lead and the tag on its first line, the name and the lines under them. For apps, files and pictures, where a person looks more than reads. RowList { Variant = ListVariant.Tiles }.", typeof(ListVariant))]
    private static IComponent TilesListExample()
    {
        // show
        return new RowList(
            new ListRow(new Lead(Ic.Cpu, "c"), new Text("web-server"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done")),
            new ListRow(new Lead(Ic.Memory, "c"), new Text("database"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done")),
            new ListRow(new Lead(Ic.Disk, "d"), new Text("backups"), new T("catalog.var.sub.late"), Badge.Danger("catalog.badge.failed")) { Danger = true },
            new ListRow(new Lead(Ic.Inbox), new Text("queue"), new T("catalog.var.sub.idle"), Badge.Wait("catalog.badge.new"))
        ) { Variant = ListVariant.Tiles };
        // end
    }

    [Example("Lists", "Tiles with app icons", "A row whose lead is an app: AppLead(name, symbol) is the app's themed icon (KIT-04), the symbol of the kit's icon set or, for a null or unknown symbol, the first letter of the name; Image = \"/path\" shows a picture of this server (KIT-04, decision 824) over it, the letter stays as the fallback. It keeps its place at the start of the tile; the name stands next to it, the icon is decoration.", typeof(AppLead), typeof(ListVariant))]
    private static IComponent AppTilesExample()
    {
        // show
        return new RowList(
            new ListRow(new AppLead("Mail", Ic.Inbox), new Text("Mail"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done")),
            new ListRow(new AppLead("Notes", "no-such-symbol"), new Text("Notes"), new T("catalog.var.sub.up"), Badge.Wait("catalog.badge.new")),
            new ListRow(new AppLead("Zeta"), new Text("Zeta"), new T("catalog.var.sub.idle"), Badge.Wait("catalog.badge.new")),
            new ListRow(new AppLead("Photos") { Image = "/icon-192.png" }, new Text("Photos"), new T("catalog.var.sub.up"), Badge.Ok("catalog.badge.done"))
        ) { Variant = ListVariant.Tiles };
        // end
    }

    [Example("Lists", "Raised rows in a tray", "Every row is a raised plate in a set-in tray, as in the explorer table: RowList { Variant = ListVariant.Tray }, on the page itself and not in a card. A row that leads on has an arrow; a menu or an amount stands at the edge. Slot holds a bar: beside the text on a wide row, under it on a narrow one. Keys with a word (RowEnd) go under the name on a narrow row, over its whole width.", typeof(ListVariant), Wide = true)]
    private static IComponent TrayListExample()
    {
        // show
        const string Here = "/base/catalog";
        IComponent Menu(string name) => new Menu("table.actions", MenuItem.Link("common.edit", Here, Ic.Edit), MenuItem.Separator(), MenuItem.Link("common.delete", Here, Ic.Trash, danger: true)) { RowName = name };
        return new RowList([
            new ListRow(new Avatar("Alex"), new Text("Alex asks for the calendar of the whole house"), new Text("today 09:12"),
                new RowEnd(new LinkButton(Here, "common.save", ButtonKind.Tonal) { IconName = Ic.Check }, new LinkButton(Here, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X })),
            new ListRow(new Lead(Ic.Folder, "cat-6 cat-soft"), new Text("Food"), new Text("7 subcategories"), new RowAmount(new Text("52 left"), new Text("5.20 a day")))
                { Href = Here, Slot = new Meter(298, 350) { LabelText = "Spent", Text = "298 of 350", Cat = 6 } },
            new ListRow(new Lead(Ic.Globe, "cat-5 cat-soft"), new Text("Travel, holidays and every trip that has a very long category name"), new Text("25 bookings"), new RowAmount(new Text("1,204.50")))
                { Fold = [new El(Tag.P, new Text("Train: 958.00")), new El(Tag.P, new Text("Bus: 246.50"))] },
            new ListRow(new Lead(Ic.Calendar, "cat-3 cat-soft"), new Text("Leisure"), new Text("7 months"), new RowAmount(new Text("1,029.00 left")))
                { Href = Here, Slot = new Meter(91, 120) { LabelText = "Spent", Text = "91 of 120", Cat = 3 } },
            new ListRow(new Lead(Ic.Info, "cat-1 cat-soft"), new Text("Other"), new Text("no budget"), new RowAmount(new Text("48"))),
            new ListRow(new Lead(Ic.Disk, "d"), new Text("backups"), new T("catalog.var.sub.late"), Badge.Danger("catalog.badge.failed"), Menu("backups")) { Danger = true },
            .. Enumerable.Range(1, 2).Select(i => new ListRow(new Lead(Ic.Inbox), new Text("statement-of-the-account-" + i + ".example.csv"), new Text("12 new, " + i + " completed"), Menu("statement " + i)))
        ]) { Variant = ListVariant.Tray };
        // end
    }

    [Example("Lists", "Raised rows in two columns", "RowList { Variant = ListVariant.Tray, Two = true }: a second column where each has 26rem, never a third, filled from the left to the right; one column on a phone. The rows of one line are equally high, also where only one has a bar (ListRow.Extra keeps the bar under the text at every width). AddRow is a row like the others.", typeof(ListVariant), typeof(AddRow), Wide = true)]
    private static IComponent TrayColumnsExample()
    {
        // show
        const string Here = "/base/catalog";
        return new RowList([
            .. Enumerable.Range(2026, 3).Select(y => new ListRow(null, new Text(y.ToString(CultureInfo.InvariantCulture)), new Text("Interest 2,716 · paid back 3,043"), new RowAmount(new Text((80 - 3 * (y - 2025)) + ",009")))
                { Extra = y == 2028 ? null : [new Meter(50 + (y - 2026) * 4, 100) { LabelText = "Paid back", Bare = true, Tone = "ok" }] }),
            new AddRow(Here, "table.add")
        ]) { Variant = ListVariant.Tray, Two = true };
        // end
    }

    private static string StateOf(Route r) { if (r.On) return "ok"; return "hidden"; }

    [Example("Lists", "Explorer table", "The table as a file explorer (decisions 421, 423): a card with ONE bar on top (search, filter chips that swipe on a phone, Select on a phone, a status with one action), dense rows, headers that sort by plain links (checked against the page's TableSort.Parse), check boxes, groups in the same columns with their switch, the state as a tag with icon and word, small switches, one menu per row (a link to the row's page without script) that a right click or a long press opens, a foot, and a side panel on a click (Panel; ?panel=id without script). Columns can be widened and hidden by script, kept per Key.", typeof(Table<>), typeof(TableSort), typeof(TablePanel<>), typeof(TableMenu<>), typeof(TableStatus), typeof(StateTag), Wide = true)]
    private static IComponent ExplorerExample()
    {
        // show
        // the state is a tag with an icon and a word in a column of its own (C2), the same width for every state; StateTag.Write makes no object per row
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)) { Link = static (ref Html h, Route r) => h.SetUrl(Attr.Href, "/base/catalog#", r.Id), SortKey = "name" },
            new("catalog.p7d.table.target", static (ref Html h, Route r) => { h.Open(Tag.Code); h.Text(r.Target); h.Close(Tag.Code); }) { SortKey = "target", Hideable = true },
            new("catalog.p7d.table.state", static (ref Html h, Route r) => StateTag.Write(ref h, StateOf(r), r.On ? "catalog.p7d.table.online" : "catalog.p7d.table.off")) { From = ColumnFrom.M, State = true, Hideable = true },
        ];
        TableGroup<Route>[] groups =
        [
            new("example.com", [Plain[0], Plain[1]]) { Count = 2, Active = new TableSwitch("/base/catalog", true, "table.active", "/base/catalog"), Actions = static (ref Html h) => { RowAction.Gap(ref h); RowAction.Gap(ref h); RowAction.Link(ref h, "/base/catalog#", "new", "", "table.add", Ic.Plus); } },
            new("example.net", [Plain[2]]) { Count = 1, Active = new TableSwitch("/base/catalog", false, "table.active", "/base/catalog") },
        ];
        // ONE bar: the search and the chips as the page writes them, the status with its action at the right end; the table adds the "Select" toggle of a phone
        var head = new El(Tag.Div,
            new Toolbar("catalog.p7d.table.label", "/base/catalog") { SearchPlaceholderKey = "common.search" },
            new Chips("catalog.p7d.table.label", new Chip("/base/catalog", "catalog.p7d.table.all", On: true), new Chip("/base/catalog", "catalog.p7d.table.online"), new Chip("/base/catalog", "catalog.p7d.table.off"))).Class("table-bar-head");
        return new Table<Route>(new TableGroups<Route>(groups), columns, "catalog.empty.title")
        {
            LabelKey = "catalog.p7d.table.label",
            Explorer = true,
            Head = head,
            Status = new TableStatus(new Say("catalog.p7d.table.changes", ("n", "26")), "/base/catalog", "catalog.p7d.table.review", 16),
            Sort = new TableSort("name", false, Here),
            Selection = new TableSelection<Route>(Here, "route", static (ref Html h, Route r) => h.SetValue(Attr.Value, r.Id), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
            // the actions are icons in fixed places (UI-19): open, edit, add a child; a row without a child place has a Gap, and the group head's "+" stands above the rows' "+"
            Actions = static (ref Html h, Route r) =>
            {
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "table.open", Ic.External, RowKind.Quiet, newTab: true);
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "common.edit", Ic.Edit);
                if (r.Target.Contains(".11:", StringComparison.Ordinal)) RowAction.Gap(ref h); else RowAction.Link(ref h, "/base/catalog#", r.Id, "", "table.add", Ic.Plus);
            },
            // the "⋯" is dropped because every action is visible; the menu holds the same actions and delete (UI-19), and a right click, a long press or the menu key still opens the row's menu
            RowMenu = new TableMenu<Route>(static r => r.Id, MenuItem.Link("table.open", "/base/catalog#" + TableMenu<Route>.IdMark, Ic.External), MenuItem.Link("common.edit", "/base/catalog#" + TableMenu<Route>.IdMark, Ic.Edit), MenuItem.Link("table.add", "/base/catalog#" + TableMenu<Route>.IdMark, Ic.Plus), MenuItem.Separator(), MenuItem.Link("common.delete", "/base/catalog#" + TableMenu<Route>.IdMark, Ic.Trash, danger: true)) { Button = false },
        };
        // end
    }

    [Example("Parts with script", "Table with details under the row", "Opt-in in place of the side panel (TablePanel.Under = new TableUnder(page, details), decision 882): a click or Enter on a row, or on the chevron at its end, folds its details open directly under it, on a phone at full width; again closes it, another row closes the first; the speaker, links, buttons and forms do not. With script the panel's Part answers the details alone and the address gets ?panel=<id>; without it the chevron is a link to the same address and the server writes the details.", typeof(TableUnder<>), typeof(TablePanel<>), typeof(SpeakButton), Wide = true)]
    private static IComponent TableUnderExample()
    {
        var open = Catalogue.Pick(TablePanel<Route>.Query);
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            // the next three fold away on a narrower table; opening a row moves none of the columns that stay
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { From = ColumnFrom.M },
            new("catalog.p7d.table.port", static (ref Html h, Route r) => h.Text(r.Target[(r.Target.LastIndexOf(':') + 1)..])) { From = ColumnFrom.L, PhoneHide = true },
            new("catalog.p7d.table.state", static (ref Html h, Route r) => StateTag.Write(ref h, StateOf(r), r.On ? "catalog.p7d.table.online" : "catalog.p7d.table.off")) { State = true, Priority = ColumnPriority.Medium },
            new("speak.label", static (ref Html h, Route r) => new SpeakButton(r.Name, "en").Write(ref h)) { End = true, PhoneHide = true },
        ];
        return new Table<Route>(Plain, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.p7d.table.label",
            Explorer = true,
            // the Part at /base/catalog/under/{id} answers UnderDetails(route) alone; IsOpen reads ?panel= of the page
            Panel = new TablePanel<Route>("/base/catalog/under/", "", static r => r.Id)
            {
                IsOpen = r => r.Id.ToString() == open,
                Under = new TableUnder<Route>(Here, static (ref Html h, Route r) => UnderDetails(r).Write(ref h)),
            },
        };
        // end
    }

    private static IComponent UnderDetails(Route r) => new Facts(("catalog.p7d.table.target", new Text(r.Target)), ("catalog.p7d.table.state", new T(r.On ? "catalog.p7d.table.online" : "catalog.p7d.table.off")));

    internal static IComponent? UnderDetails(Guid? id) => Plain.FirstOrDefault(r => r.Id == id) is { } route ? UnderDetails(route) : null;

    [Example("Lists", "Table with card rows", "The rows of an explorer are small raised cards with an even gap, their check box and actions inside the card, also at 375 px. The header is a set-in strip with a raised key per label.", typeof(Table<>))]
    private static IComponent TableCardRowsExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)) { Link = static (ref Html h, Route r) => h.SetUrl(Attr.Href, "/base/catalog#", r.Id) },
            new("catalog.p7d.table.target", static (ref Html h, Route r) => { h.Open(Tag.Code); h.Text(r.Target); h.Close(Tag.Code); }),
            new("catalog.p7d.table.state", static (ref Html h, Route r) => StateTag.Write(ref h, StateOf(r), r.On ? "catalog.p7d.table.online" : "catalog.p7d.table.off")) { From = ColumnFrom.M, State = true },
        ];
        return new Table<Route>(Plain, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.p7d.table.label",
            Explorer = true,
            Selection = new TableSelection<Route>(Here, "route", static (ref Html h, Route r) => h.SetValue(Attr.Value, r.Id), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
            Actions = static (ref Html h, Route r) => RowAction.Link(ref h, "/base/catalog#", r.Id, "", "common.edit", Ic.Edit),
        };
        // end
    }

    [Example("Lists", "Table with tinted rows", "Every second row is tinted with the quiet fill instead of a line between rows; Variant = ListVariant.Table (or Dense) on the table, or the app's default Look.Lists. On a phone each row is two lines, and a column that is not needed there drops out (PhoneHide; From = ColumnFrom.M shows a column only on a wide panel).", typeof(ListVariant))]
    private static IComponent TableZebraExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)),
            new("catalog.p7d.table.state", static (ref Html h, Route r) => h.Text(r.On ? "Online" : "Off")) { From = ColumnFrom.M, PhoneHide = true },
        ];
        Route[] rows = [.. Plain, new(RouteId(14), "blog.example.com", "192.0.2.13:2368", true), new(RouteId(15), "mail.example.com", "192.0.2.14:25", true)];
        return new Card(null, new Table<Route>(rows, columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label", Variant = ListVariant.Table }) { Flush = true };
        // end
    }
    [Example("Lists", "Explorer table that keeps its title", "Opt-in per column, nothing changes for a table that does not set it: KeepWide on the first column keeps the title at 14rem or more however many fixed-width columns stand beside it (without it the title can shrink toward nothing); Priority = ColumnPriority.Medium or Low on the other columns folds them away on a narrower panel (below 900 or 1100 px) before the title is squeezed. PhoneText gives a column its own short text in the second line of a phone row (here the address without its port; a progress column writes \"45 %\"); null writes the cell as on a wide table.", typeof(ColumnPriority))]
    private static IComponent ExplorerKeepWideExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)) { KeepWide = true },
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { Width = ColumnWidth.Medium, Priority = ColumnPriority.Low, PhoneText = static r => r.Target.Split(':')[0] },
            new("catalog.p7d.table.state", static (ref Html h, Route r) => StateTag.Write(ref h, StateOf(r), r.On ? "catalog.p7d.table.online" : "catalog.p7d.table.off")) { State = true, Priority = ColumnPriority.Medium },
        ];
        return new Table<Route>(Plain, columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label", Explorer = true };
        // end
    }
    [Example("Parts with script", "Table with pinned columns", "For a list with many columns that must all stay (decision 941): Pinned = true on an explorer. From 640 px of its own width the table scrolls sideways inside its card, the check box and the name stay at the left and the row actions at the right, with one quiet edge at each side while something is under it. The app gives the table its least width with the CSS property --t-min (here 1760px). Not for a table that fits; the head does not stick to the window here.", typeof(Table<>), Wide = true)]
    private static IComponent TablePinnedExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)) { Link = static (ref Html h, Route r) => h.SetUrl(Attr.Href, "/base/catalog#", r.Id) },
            new("catalog.p7d.pin.image", static (ref Html h, Route r) => h.Text("example.com/web:1")),
            new("catalog.p7d.table.state", static (ref Html h, Route r) => StateTag.Write(ref h, StateOf(r), r.On ? "catalog.p7d.table.online" : "catalog.p7d.table.off")) { State = true },
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { PhoneHide = true },
            new("catalog.p7d.pin.uptime", static (ref Html h, Route r) => h.Text("21 d")) { End = true, PhoneHide = true },
            new("catalog.p7d.pin.restarts", static (ref Html h, Route r) => h.Text("0")) { End = true, PhoneHide = true },
            new("catalog.p7d.pin.cpu", static (ref Html h, Route r) => h.Text("0.4 %")) { End = true, PhoneHide = true },
            new("catalog.p7d.pin.memory", static (ref Html h, Route r) => h.Text("128 MB")) { End = true, PhoneHide = true },
            new("catalog.p7d.pin.network", static (ref Html h, Route r) => h.Text("1.2 MB/s")) { End = true, PhoneHide = true },
            new("catalog.p7d.pin.disk", static (ref Html h, Route r) => h.Text("3.4 GB")) { End = true, PhoneHide = true },
            new("catalog.p7d.table.port", static (ref Html h, Route r) => h.Text(r.Target[(r.Target.LastIndexOf(':') + 1)..])) { End = true, PhoneHide = true },
            new("catalog.p7d.pin.created", static (ref Html h, Route r) => h.Text("2026-12-01")) { PhoneHide = true },
        ];
        Route[] rows = [.. Enumerable.Range(0, 6).Select(static i => new Route(RouteId(20 + i), $"web-{i + 1}.example.com", $"192.0.2.{20 + i}:8080", i % 5 != 4))];
        var table = new Table<Route>(rows, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.p7d.table.label",
            Explorer = true,
            Pinned = true,
            Key = "catalog-pinned",
            Selection = new TableSelection<Route>(Here, "route", static (ref Html h, Route r) => h.SetValue(Attr.Value, r.Id), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
            Actions = static (ref Html h, Route r) =>
            {
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "table.open", Ic.External, RowKind.Quiet, newTab: true);
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "common.edit", Ic.Edit);
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "table.add", Ic.Plus);
            },
        };
        // the class of the example sets --t-min
        return new El(Tag.Div, table).Class("cat-pinned");
        // end
    }

    [Example("Parts with script", "Live table: list changed", "A live table (Live) also says when its rows changed: the server sends the mark of the whole list (LiveHub.PublishRows, never an id; TableLive.AllIds names the list before paging); if it differs from the page's, a polite status line in the card shows \"The list has changed.\" and a \"Show\" link that reloads. Hidden without script. This example has no stream.", typeof(TableLive<>))]
    private static IComponent TableLiveExample()
    {
        // show
        Column<Route>[] columns = [new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)) { LiveKey = "name" }];
        // with a stream: Live = new TableLive<Route>("/api/live/routes", r => r.Id.ToString()), and on the server PublishRows(topic, allIds)
        return new Table<Route>(Plain[..2], columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label" };
        // end
    }
}

/// <summary>The details of one row of the catalogue's "details under the row" table: the content alone, as the script puts it under the row.</summary>
[Part("/base/catalog/under/{id}", Base.Service.Permissions.Session)]
internal sealed class CatalogueUnderPart : Part
{
    private IComponent? _details;

    public override ValueTask Load(PageContext c)
    {
        _details = CatalogueExamples.UnderDetails(c.RouteGuid("id"));
        if (_details is null) c.Fail(Base.Core.Error.NotFound());
        return ValueTask.CompletedTask;
    }

    public override string? TitleKey => "catalog.title";

    public override IComponent Define() => _details!;
}
