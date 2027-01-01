using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The example of the list beside its opened entry (<c>SplitView</c>, <c>SplitList</c>). Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Frame", "List and entry side by side", "The list at the left, the opened entry at the right, each with its heading and its own scrolling, from 1280 px of window; below that only the entry, an ordinary page. With <c>Divider</c> the person drags the line between the two (beside each other, or the entry below the list from 700 px of height): arrow keys, Home and End work too, double click or Enter goes back to the default, and this browser keeps the size. A click on a row loads a whole page, so a small classic script sets the list's place again before the first paint and moves between rows with Up and Down; without script the anchor of the row's address brings it into view.", typeof(SplitView), typeof(SplitPane), typeof(SplitList), typeof(SplitRow), typeof(SplitMark), typeof(SplitDivider), Wide = true)]
    private static IComponent SplitViewExample()
    {
        // show
        (string Name, string When, string Subject, string Text)[] mails =
        [
            ("Lena Example", "18:37", "Meeting on Thursday", "Does 3 pm suit you? I bring the papers and we go through them together."),
            ("Example Utilities", "15:49", "Your yearly bill", "Dear customer, your bill for meter 4711 is attached. Credit: 42.10."),
            ("Example Team", "12:49", "Plan for next week", "Monday we agree, Wednesday we hand in."),
            ("Parcel Service", "Sat", "Your parcel comes tomorrow", "Delivery between 9 and 13, tracking number 00340 4343 2112."),
            ("Max Example", "Fri", "Photos of the weekend", "Here are the pictures you wanted. The group photo is the best."),
            ("Example Club", "11 Dec", "Invitation to the assembly", "Dear members, we invite you on 15 January at 7 pm."),
        ];
        var rows = mails.Select((m, i) => new SplitRow($"mail-{i}", $"/base/catalog?mail={i}", m.Name, m.When)
        {
            Lead = new Avatar(m.Name) { Cat = i, Size = AvatarSize.Row },
            Line = m.Subject,
            Third = m.Text,
            Unread = i < 2,
            Current = i == 0,
            Marks = i == 1 ? [new(Ic.Folder, "catalog.split.attachment")] : null,
        });
        return new SplitView(
            new SplitPane(new SplitList("/base/catalog", "catalog.split.list", rows) { MoreHref = "/base/catalog?after=6" }) { TitleKey = "catalog.split.list" },
            new SplitPane(new Card("catalog.nav.open", new El(Tag.P, new Text("Hello Alex, does Thursday at 3 pm suit you? I bring the papers, then we go through them together. If you prefer, we can also talk by video. The list of open points is attached to this mail. Kind regards, Lena (lena@example.com)")))) { Title = "Meeting on Thursday" }) { Divider = SplitDivider.Side };
        // end
    }

    [Example("Frame", "List and entry, the open look", "<c>Look = SplitLook.Open</c>: the list without a card from 1280 px, the name, the bar and the rows beginning at the same x, a start width of 40 %, dense rows and a title that grows with the window. <c>SplitRow.Group</c> writes a day's name before its first row (seen where the list stands alone), <c>SplitPane.Line</c> a quiet line under the entry's title, and <c>Alone = SplitAlone.List</c> shows the list, not the empty entry, where there is room for one pane.", typeof(SplitLook), typeof(SplitAlone), typeof(RowGestures), typeof(SwipeAction), typeof(SwipeTone), typeof(ActionPlace), Wide = true)]
    private static IComponent SplitViewOpenExample()
    {
        // show
        SplitRow[] rows =
        [
            new("open-0", "/base/catalog/mail-split?m=1", "Lena Example", "18:37") { Group = Words.Key("catalog.split.today"), Lead = new Avatar("Lena Example"), Line = "Meeting on Thursday", Unread = true },
            new("open-1", "/base/catalog/mail-split?m=2", "Example Utilities", "15:49") { Group = Words.Key("catalog.split.today"), Lead = new Avatar("Example Utilities") { Cat = 1 }, Line = "Your yearly bill", Current = true },
            new("open-2", "/base/catalog/mail-split?m=3", "Max Example", "Fri") { Group = Words.Key("catalog.split.earlier"), Lead = new Avatar("Max Example") { Cat = 2 }, Line = "Photos of the weekend" },
        ];
        return new SplitView(
            new SplitPane(new SplitList("/base/catalog/mail-split", "catalog.split.list", rows)) { TitleKey = "catalog.split.list" },
            new SplitPane(new Card(null, new El(Tag.P, new Text("Dear customer, your bill for meter 4711 is attached.")))) { Title = "Your yearly bill", Line = new Text("2 mails · Private") })
        { Look = SplitLook.Open };
        // end
    }
}

internal static partial class CatalogueExamples
{
    [Example("Frame", "Actions of a row in a list", "<c>SplitList.Actions</c>: the app names its actions once (word, symbol, the value its form says, when each holds). With a mouse up to four of them stand as small keys in the place of the time, on hover and on keyboard focus; one press posts the row's own form and <c>SwapParts</c> keeps the list where it is. A touch device shows no keys. Here a mail list and a file list.", typeof(SplitActions), typeof(SplitAction), Wide = true)]
    private static IComponent SplitActionsExample()
    {
        // show
        var mail = new SplitActions("/base/catalog/mail-split",
            new("read", "catalog.split.mark_read", Ic.Eye) { When = r => r.Unread },
            new("unread", "catalog.split.mark_unread", Ic.EyeOff) { When = r => !r.Unread },
            new("star", "catalog.split.flag", Ic.Star),
            new("archive", "catalog.split.archive", Ic.Archive),
            new("delete", "catalog.split.delete", Ic.Trash) { Danger = true },
            new("move", "catalog.split.move", Ic.Folder));
        var mails = new SplitList("/base/catalog/acts-mail", "catalog.split.list",
        [
            new("a1", "/base/catalog/mail-split?m=1", "Lena Example", "18:37") { Line = "Meeting on Thursday, and the long list of open points we still have to go through together", Third = "Does 3 pm suit you? I bring the papers.", Unread = true, Lead = new Avatar("Lena Example") },
            new("a2", "/base/catalog/mail-split?m=2", "Example Utilities Company for Water and Electricity", "15:49") { Line = "Your yearly bill", Marks = [new(Ic.Paperclip, "catalog.split.attachment")], Lead = new Avatar("Example Utilities") { Cat = 1 } },
            new("a3", "/base/catalog/mail-split?m=3", "Parcel Service", "Sat") { Line = "Your parcel comes tomorrow", Lead = new Avatar("Parcel Service") { Cat = 2 } },
            new("a4", "/base/catalog/mail-split?m=6", "Example Bank", "Fri") { Line = "Your sign-in code for the new device, valid for ten minutes from now", Copy = "482 913", Lead = new Avatar("Example Bank") { Cat = 3 } },
        ]) { Actions = mail };
        var files = new SplitList("/base/catalog/acts-files", "catalog.split.files",
        [
            new("f1", "/base/catalog/mail-split?m=4", "Holiday photos.zip", "2 MB") { Line = "Shared with Max" },
            new("f2", "/base/catalog/mail-split?m=5", "Tax documents and receipts of the whole year 2026.pdf", "840 KB") { Line = "Yesterday" },
        ]) { Actions = new SplitActions("/base/catalog/mail-split", new("move", "catalog.split.move", Ic.Folder), new("delete", "catalog.split.delete", Ic.Trash) { Danger = true }) };
        // end
        return new SplitPane2(mails, files);
    }

    [Example("Frame", "One right click", "A right click, a long press on a touch device or the menu key opens at the pointer the same list a \"⋯\" or a row's named actions hold: a table row, an app tile, a row of a <c>SplitList</c>, a card with a \"⋯\". Nothing to write: whatever has such a list brings the script. Fields, marked words and a link held with Shift keep the browser's own menu.", typeof(Menu), typeof(SplitActions))]
    private static IComponent PointerMenuExample()
    {
        // show
        var card = new Card("catalog.split.files", new El(Tag.P, new Text("Holiday photos, tax documents and the receipts of the whole year. Right click anywhere on this card.")))
        {
            Action = new Menu("catalog.split.files", MenuItem.Link("catalog.split.move", "/base/catalog/mail-split?m=1", Ic.Folder), MenuItem.Link("catalog.split.archive", "/base/catalog/mail-split?m=2", Ic.Archive)),
        };
        // end
        return card;
    }

    [Example("Frame", "Search with suggestions", "<c>FilterBar.SuggestAt</c> names a part that answers what was typed with <c>SearchResults { Suggest = true }</c>: groups of links with the typed part marked. Arrow keys, Enter and Escape as in the search of the desk; the empty field shows the last searches. Without script the field is the plain one.", typeof(FilterBar), typeof(SearchResults), Wide = true)]
    private static IComponent SuggestExample()
    {
        // show
        var bar = new FilterBar("catalog.split.list", "/base/catalog/mail-split", []) { SearchPlaceholderKey = "common.search", SuggestAt = "/base/catalog/suggest" };
        // end
        return bar;
    }

    private sealed class SplitPane2(IComponent first, IComponent second) : IComponent
    {
        public void Write(ref Html h) { first.Write(ref h); second.Write(ref h); }
    }
}

/// <summary>The suggestions of the example's search, from made-up data.</summary>
[Part("/base/catalog/suggest", Base.Service.Permissions.Session)]
internal sealed class CatalogueSuggestPart : Part
{
    private static readonly (string Group, string Title, string? Sub, string Icon)[] All =
    [
        ("people", "Lena Example", "lena@example.com", Ic.User), ("people", "Max Example", "max@example.com", Ic.User), ("people", "Example Utilities Company for Water and Electricity", "bills@example.com", Ic.User),
        ("mails", "Meeting on Thursday", "Lena Example · 18:37", Ic.Send), ("mails", "Your yearly bill", "Example Utilities · 15:49", Ic.Send), ("mails", "Photos of the weekend", "Max Example · Fri", Ic.Send),
        ("files", "Tax documents and receipts of the whole year 2026.pdf", "840 KB", Ic.Folder), ("files", "Holiday photos.zip", "2 MB", Ic.Folder),
    ];

    private string _q = "";

    public override string? TitleKey => "catalog.split.list";

    public override ValueTask Load(PageContext c)
    {
        _q = (c.Query("q") ?? "").Trim();
        return ValueTask.CompletedTask;
    }

    public override IComponent Define()
    {
        var groups = All.Where(x => _q.Length > 0 && x.Title.Contains(_q, StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.Group)
            .Select(g => new SearchGroup(g.Key, "catalog.split." + g.Key, [.. g.Select(x => new SearchHit(x.Title, "/base/catalog/mail-split?q=" + Uri.EscapeDataString(x.Title)) { Sub = x.Sub, Icon = x.Icon })])).ToArray();
        return new SearchResults(_q, groups) { Suggest = true };
    }
}

/// <summary>
/// A sample page of a mail-like list in the open look (<see cref="SplitLook.Open"/>): <c>?m=n</c> opens an entry, without it the list's own page (<see cref="SplitAlone.List"/>); <c>?below=1</c> puts the entry below; <c>?after=n</c>
/// is the next page of the list; <c>?way=off</c> puts the list alone, by days, and an opened entry alone with the switch at the end of its title's line. Its rows swipe (right archives, left deletes: <see cref="RowGestures"/>) and send the selection form, its bar holds the arrangement as a menu (<see cref="ViewSwitch.AsMenu"/>) and an opened entry has its keys under the newest
/// mail (<see cref="ActionPlace.Under"/>; <c>?long=1</c> makes that mail long).
/// </summary>
[Page("/base/catalog/mail-split", Base.Service.Permissions.Session)]
internal sealed class CatalogueMailSplitPage : Page
{
    private const int Total = 45, Step = 15;
    private int _entry, _after;
    private bool _below, _long, _off;
    private const string Select = "mail-act";

    public override ValueTask Load(PageContext c)
    {
        _entry = Math.Clamp(c.QueryInt("m") ?? 0, 0, Total);
        _after = Math.Clamp(c.QueryInt("after") ?? 0, 0, Total);
        _below = c.Query("below") == "1" || c.Query("way") == "below";
        _off = c.Query("way") == "off";
        _long = c.Query("long") == "1";
        return ValueTask.CompletedTask;
    }

    // the sample keeps nothing: the address says what was asked of which rows
    public override ValueTask<PageResult> Post(PageContext c, FormData form) =>
        ValueTask.FromResult(PageResult.Redirect("/base/catalog/mail-split?did=" + Uri.EscapeDataString(form.Get("do") ?? "") + "&rows=" + Uri.EscapeDataString(string.Join(",", form.GetAll("m")))));

    private static string Subject(int n) => n % 3 == 0 ? "Your yearly bill" : n % 3 == 1 ? "Meeting on Thursday" : "Photos of the weekend";

    public override void Define(PageBody page)
    {
        var way = _off ? "&way=off" : _below ? "&below=1" : "";
        var list = "/base/catalog/mail-split" + (_off ? "?way=off" : _below ? "?below=1" : "");
        var shown = Math.Min(_after + Step, Total);
        var rows = Enumerable.Range(_after + 1, shown - _after).Select(n => new SplitRow("m" + n, "/base/catalog/mail-split?m=" + n + way, "Sender " + n + " Example", n < 9 ? "18:37" : "Mon")
        {
            Group = Words.Key(n < 9 ? "catalog.split.today" : n < 25 ? "catalog.split.yesterday" : "catalog.split.earlier"),
            Lead = new Avatar("Sender " + n) { Cat = n % 10 },
            Line = Subject(n) + " – Dear Alex, here is the text of the mail with all that belongs to it.",
            Unread = n % 4 == 1,
            Current = n == _entry,
            Marks = n % 5 == 2 ? [new(Ic.Paperclip, "catalog.split.attachment")] : null,
        });
        var pane = new SplitList(list, "catalog.split.list", rows)
        {
            MoreHref = shown < Total ? "/base/catalog/mail-split?after=" + shown + way : null,
            Actions = new SplitActions("/base/catalog/mail-split", new("unread", "catalog.split.mark_unread", Ic.EyeOff), new("archive", "catalog.split.archive", Ic.Archive), new("delete", "catalog.split.delete", Ic.Trash) { Danger = true }),
            Gestures = new RowGestures(Select) { Right = new SwipeAction("archive", "catalog.split.archive"), Left = new SwipeAction("delete", "catalog.split.delete", SwipeTone.Danger, Ic.Trash) },
        };
        var arrangement = _off ? "off" : _below ? "below" : "right";
        var views = new ViewSwitch("way", arrangement, new("right", "catalog.split.way_right", Ic.PaneRight), new("below", "catalog.split.way_below", Ic.PaneBelow), new("off", "catalog.split.way_off", Ic.PaneOff)) { AsMenu = true, HideBelow = 1280 };
        var bar = new FilterBar("catalog.split.list", "/base/catalog/mail-split", [FilterItem.Toggle("unread", "catalog.split.unread_only", false)])
        {
            SearchPlaceholderKey = "common.search",
            KeyWord = true,
            PhoneOnAsk = true,
            Views = views,
            ViewsAddress = _entry == 0 ? null : "/base/catalog/mail-split?m=" + _entry,
        };
        if (_entry == 0) page.Title("catalog.split.list");
        else page.TitleOf(Subject(_entry)).Back(list);
        Button Key(string value, string text, string icon, ButtonKind kind = ButtonKind.Quiet) => new(text, kind) { FormId = Select, Name = "do", Value = value, IconName = icon };
        LinkButton Go(string key, string icon, int to, int below = 0) => new("/base/catalog/mail-split?m=" + to + way, key, ButtonKind.Quiet) { IconName = icon, Below = below };
        var keys = new ActionBar(null, null, _entry == 0
            ? [new LinkButton(list, "catalog.split.compose", ButtonKind.Primary) { IconName = Ic.Plus }]
            :
            [
                new LinkButton(list, "catalog.split.reply", ButtonKind.Primary) { IconName = Ic.Reply }, Go("catalog.split.reply_all", Ic.ReplyAll, _entry), Go("catalog.split.forward", Ic.Forward, _entry), Key("archive", "catalog.split.archive", Ic.Archive),
                Key("unread", "catalog.split.mark_unread", Ic.EyeOff), Key("move", "catalog.split.move", Ic.Folder),
                Go("catalog.split.previous", Ic.Left, Math.Max(1, _entry - 1), _off ? 0 : 1280), Go("catalog.split.next", Ic.Right, Math.Min(Total, _entry + 1), _off ? 0 : 1280), Key("delete", "catalog.split.delete", Ic.Trash, ButtonKind.QuietDanger),
            ])
        {
            IconsWhenNarrow = true,
            Pill = true,
            Place = _entry == 0 ? ActionPlace.Dock : ActionPlace.Under,
            SelectionForm = Select,
            SelectionActions = [Key("archive", "catalog.split.archive", Ic.Archive), Key("delete", "catalog.split.delete", Ic.Trash, ButtonKind.QuietDanger)],
        };
        page.Add(keys);
        page.Add(new Form("/base/catalog/mail-split") { Id = Select, Layout = "" });
        IComponent Mail(string text) => new Card(null, new El(Tag.P, new Text(text)));
        var newest = Mail("Hello Alex, does Thursday at 3 pm suit you? I bring the papers, then we go through them together." + (_long ? " " + string.Concat(Enumerable.Repeat("The list of open points is long and every point has its own paragraph. ", 120)) : ""));
        SplitPane Entry(IComponent? end = null) => new(new El(Tag.Div, newest, keys.Here, Mail("The mail before it: here is the plan for next week.")).Class("stack")) { Title = Subject(_entry), Line = new Text("2 mails · Private"), TitleEnd = end };
        if (_off)
        {
            // one pane: the list by days, or the opened entry
            if (_entry == 0) { page.Add(bar); page.Add(new SplitView(null, new SplitPane(pane)) { Look = SplitLook.Open }); }
            else page.Add(new SplitView(null, Entry(views.At("/base/catalog/mail-split?m=" + _entry))) { Look = SplitLook.Open });
            return;
        }
        page.Add(new SplitView(
            new SplitPane(pane) { TitleKey = "catalog.split.list", Bar = bar },
            _entry == 0 ? new SplitPane(new EmptyState(Ic.Inbox, "catalog.split.none")) : Entry())
        {
            Look = SplitLook.Open,
            Alone = _entry == 0 ? SplitAlone.List : SplitAlone.Entry,
            Divider = _below ? SplitDivider.Below : SplitDivider.Side,
        });
    }
}
