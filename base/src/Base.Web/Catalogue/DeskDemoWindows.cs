using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The content of the demo desk's windows (decision 850): what a Files window and a To-Do window look like when they are made of the kit's own parts: the side list (<c>nav</c>, <c>nav-item</c>), a toolbar with a search field and
/// buttons, tabs, and list rows with a lead. Made-up data only; every word is a text of the <c>deskdemo.*</c> keys, so the window follows the person's language. A real app draws its own window content; this is only for a look at the desk.
/// </summary>
internal static class DeskDemoWindows
{
    private static T W(string key) => new("deskdemo." + key);

    private static string K(string key) => "deskdemo." + key;

    /// <summary>An element with a label by key (<c>aria-label</c>), so the label too is in the person's language; a link (<see cref="Href"/>), the current one (<see cref="Current"/>) or a button.</summary>
    private sealed class Named(Tag tag, string cls, string labelKey, params IComponent[] children) : IComponent
    {
        public string? Href { get; init; }
        public bool Current { get; init; }
        public bool Button { get; init; }
        public string? Act { get; init; }      // data-rm: what a press of this button asks of the pretend remote window (min, close)

        public void Write(ref Html h)
        {
            h.Open(tag); h.Class(cls); h.AttrT(Attr.AriaLabel, labelKey);
            if (Act is not null) h.Set(Attr.Data("rm"), Act);
            if (Button) h.Set(Attr.Type, "button");
            if (Href is not null) h.Set(Attr.Href, Href);
            if (Current) h.Set(Attr.AriaCurrent, "page");
            foreach (var c in children) c.Write(ref h);
            h.Close(tag);
        }
    }

    /// <summary>The search field: an icon and an input whose placeholder and label are a text key.</summary>
    private sealed class Find(string key) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Label); h.Class("d-find"); Icon.WriteSmall(ref h, Ic.Search);
            h.Open(Tag.Input); h.Set(Attr.Type, "search"); h.AttrT(Attr.Placeholder, key); h.AttrT(Attr.AriaLabel, key);
            h.Close(Tag.Input); h.Close(Tag.Label);
        }
    }

    private static El Side(string current, params (string Icon, string Key)[] places)
    {
        var nav = new El(Tag.Nav).Class("nav");
        foreach (var (icon, key) in places)
        {
            var a = new El(Tag.A, new Icon(icon) { Small = true }, new El(Tag.Span, W(key))).Class("nav-item").Set(Attr.Href, "#");
            if (key == current) a.Set(Attr.AriaCurrent, "page");
            nav.Add(a);
        }
        return nav;
    }

    private static El Label(string key) => new El(Tag.Div, W(key)).Class("nav-label");

    private static El Button(string key, string icon, bool primary) => new El(Tag.A, new Icon(icon) { Small = true }, new El(Tag.Span, W(key))).Class(primary ? "btn go" : "btn ghost").Set(Attr.Href, "#");

    private static Say Count(string key, int n) => new(K(key), ("n", n.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    private static IComponent Span(string cls, IComponent inner) => new El(Tag.Span, inner).Class(cls);

    /// <summary>The three dots of a row (<c>d-ic</c>): one quiet button.</summary>
    private static IComponent More() => new Named(Tag.Button, "btn ghost d-ic", K("more"), new Icon(Ic.More)) { Button = true };

    /// <summary>A row of Files: the picture, the name, when it changed, the size (a folder has none) and the three dots; the heads of the columns above it have the same widths.</summary>
    private static ListRow Item(string icon, string tone, string name, string when, string? size) => new(new Lead(icon, tone), W(name), null, Span("d-c when", W(when)), Span("d-c size", size is null ? new Text("\u2013") : W(size)), More());

    /// <summary>A Files window: the places at the left with the storage at its foot, the toolbar with the list and tiles switch, the heads of the columns and the rows of a folder.</summary>
    public static IComponent Files() => new El(Tag.Div,
        new El(Tag.Aside, Side("mine", (Ic.Folder, "mine"), (Ic.Clock, "recent"), (Ic.Star, "fav"), (Ic.Inbox, "downloads")), Label("folders"), Side("", (Ic.Folder, "documents"), (Ic.Folder, "pictures"), (Ic.Folder, "projects")), Label("locations"), Side("", (Ic.Disk, "server"), (Ic.Trash, "bin")),
            new El(Tag.Div, new Meter(39, 100) { Bare = true, LabelKey = K("storagename") }, new El(Tag.Span, Count("storage", 39))).Class("d-store")).Class("d-app-side"),
        new El(Tag.Div,
            new El(Tag.Div, new El(Tag.H2, W("mine")), new Find(K("search"))).Class("d-app-head"),
            new El(Tag.Div, Button("newfolder", Ic.Plus, true), Button("sort", Ic.Sort, false),
                new Named(Tag.Nav, "tabbar d-view", K("views"), new Named(Tag.A, "tabbar-item", K("view.list"), new Icon(Ic.List)) { Href = "#", Current = true }, new Named(Tag.A, "tabbar-item", K("view.tiles"), new Icon(Ic.Grid)) { Href = "#" })).Class("d-app-bar"),
            new El(Tag.Div, Span("d-c-name", W("col.name")), Span("d-c when", W("col.when")), Span("d-c size", W("col.size"))).Class("d-cols"),
            new RowList(Item(Ic.Folder, "f", "pictures", "mon", null), Item(Ic.Folder, "f", "documents", "yest", null), Item(Ic.Music, "f", "music", "sun", null), Item(Ic.Folder, "f", "projects", "today", null),
                Item(Ic.Video, "f", "videos", "fri", null), Item(Ic.Disk, "c", "budget", "yest", "s1"), Item(Ic.Image, "c", "sunset", "mon", "s2"), Item(Ic.Draft, "d", "plan", "todaytime", "s3")),
            new El(Tag.Div, Count("count", 8)).Class("d-app-foot")).Class("d-app-main")).Class("d-app");

    /// <summary>A task row: a round tick (ticked when done), the title, the second line and a star.</summary>
    private static ListRow TaskRow(string n, bool done, bool star = false) => new(new El(Tag.Span, done ? new Icon(Ic.Check) { Small = true } : new Text("")).Class(done ? "d-tick on" : "d-tick"), W(n), W(n + "s"),
        new Named(Tag.Button, star ? "btn ghost d-ic d-star on" : "btn ghost d-ic d-star", K("star"), new Icon(Ic.Star)) { Button = true });

    /// <summary>The days of the week of <paramref name="today"/>, Monday first, today chosen; a few days have things due (made-up).</summary>
    public static IReadOnlyList<StripDay> Week(DateOnly today)
    {
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var days = new List<StripDay>();
        for (var i = 0; i < 7; i++)
        {
            var d = monday.AddDays(i);
            days.Add(new StripDay(new DayHead(i + 1, d.Day, d == today), i % 3 == 0 ? 1 : i % 3, d == today, "#"));
        }
        return days;
    }

    /// <summary>The week strip with an arrow at each end: the week of today in the person's calendar.</summary>
    private sealed class WeekBar : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Div); h.Class("d-week"u8);
            new Named(Tag.Button, "btn ghost d-ic", K("prevweek"), new Icon(Ic.Left)) { Button = true }.Write(ref h);
            new WeekStrip(K("week"), Week(DateOnly.FromDateTime(h.Context.Now.UtcDateTime))).Write(ref h);
            new Named(Tag.Button, "btn ghost d-ic", K("nextweek"), new Icon(Ic.Right)) { Button = true }.Write(ref h);
            h.Close(Tag.Div);
        }
    }

    /// <summary>The input at the foot of the To-Do window: a round plus and the placeholder.</summary>
    private sealed class AddField(string key) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Label); h.Class("d-addbar"u8);
            h.Open(Tag.Span); h.Class("d-plus"u8); Icon.WriteSmall(ref h, Ic.Plus); h.Close(Tag.Span);
            h.Open(Tag.Input); h.Set(Attr.Type, "text"); h.AttrT(Attr.Placeholder, key); h.AttrT(Attr.AriaLabel, key); h.Close(Tag.Input);
            h.Close(Tag.Label);
        }
    }

    /// <summary>A To-Do window: tabs, the week, the day's open tasks, the group of the done ones that folds, and the input to add one.</summary>
    public static IComponent Todo() => new El(Tag.Div,
        new El(Tag.Div,
            new Named(Tag.Nav, "tabbar", K("lists"), Tab("inbox", false), Tab("today", true), Tab("next", false), Tab("all", false)),
            new WeekBar(),
            new El(Tag.Div, new El(Tag.H2, W("today")), new El(Tag.Span, new Say(K("openlate"), ("n", "3"), ("m", "1"))).Class("d-app-count")).Class("d-app-head"),
            new RowList(TaskRow("t1", false), TaskRow("t2", false, true), TaskRow("t3", false)),
            new El(Tag.Details, new El(Tag.Summary, new Icon(Ic.Down) { Small = true }, new Say(K("done"), ("n", "2"))), new RowList(TaskRow("t4", true), TaskRow("t5", true))).Class("d-doneg").Flag(Attr.Open),
            new AddField(K("add"))).Class("d-app-main")).Class("d-app single");

    private static El Tab(string key, bool current)
    {
        var a = new El(Tag.A, new El(Tag.Span, W(key))).Class("tabbar-item").Set(Attr.Href, "#");
        if (current) a.Set(Attr.AriaCurrent, "page");
        return a;
    }

    // ---- the Remote and Updates mock apps (only for a look at the taskbar with a remote session and at updates; a real host draws its own) ----

    private static El Tool(string icon, string key, bool chevron = false, bool count = false)
    {
        var t = new El(Tag.Span, new Icon(icon) { Small = true }, new El(Tag.Span, W(key))).Class("rm-tool");
        if (count) t.Add(new El(Tag.B, new Text("")).Class("rm-n"));
        if (chevron) t.Add(new Icon(Ic.Down) { Small = true });
        return t;
    }

    /// <summary>One small window of the pretend remote screen: its session and id match the host's list (<c>DeskDemoRemote</c>), its place is the stylesheet's.</summary>
    private static El RemoteWin(string session, string rid, string icon, string titleKey, params IComponent[] body) =>
        new El(Tag.Section,
            new El(Tag.Div, new Icon(icon) { Small = true }, new El(Tag.B, W(titleKey)), new El(Tag.Span).Class("d-grow"),
                new Named(Tag.Button, "rm-ctl", "desk.minimize", new Icon(Ic.Minus) { Small = true }) { Button = true, Act = "min" },
                new Named(Tag.Button, "rm-ctl", "common.close", new Icon(Ic.X) { Small = true }) { Button = true, Act = "close" }).Class("rm-bar2"),
            new El(Tag.Div, body).Class("rm-body")).Class("rm-win").Set(Attr.Data("session"), session).Set(Attr.Data("rid"), rid);

    private static El Folder(string key) => new El(Tag.Span, new Icon(Ic.Folder), new El(Tag.Span, W(key))).Class("rm-folder");

    private static El Desk(string icon, string key) => new El(Tag.Span, new Icon(icon), new El(Tag.Span, W(key))).Class("rm-di");

    /// <summary>The Remote window: the toolbar of a remote session (the pill with its green dot and name, the count of its windows, keys, view, clipboard, more) over its screen: a landscape, a column of desktop icons and the session's windows.</summary>
    /// <summary>The session's bar in the title bar of the Remote window (<see cref="DeskWin.Bar"/>): the session pill, the windows, the keys, the view, the clipboard and more; one bar as in the owner's reference.</summary>
    public static IComponent RemoteBar() => new El(Tag.Span,
            new Named(Tag.Button, "rm-pill", K("rm.session"), new El(Tag.Span).Class("rm-dot"), new El(Tag.B, new Text("Office PC")).Class("rm-name"), new Icon(Ic.Down) { Small = true }) { Button = true },
            new El(Tag.Span).Class("d-grow"), Tool(Ic.Grid, "rm.windows", count: true), Tool(Ic.Keyboard, "rm.keys"), Tool(Ic.Monitor, "rm.view", chevron: true),
            new Named(Tag.Span, "rm-ic", K("rm.clip"), new Icon(Ic.Clipboard) { Small = true }), new Named(Tag.Span, "rm-ic", K("more"), new Icon(Ic.More) { Small = true })).Class("rm-bar");

    public static IComponent Remote() => new El(Tag.Div,
        new Named(Tag.Div, "rm-screen", K("rm.screen"),
            new El(Tag.Div, Desk(Ic.User, "rm.home"), Desk(Ic.Folder, "rm.projects"), Desk(Ic.Draft, "rm.notes")).Class("rm-icons"),
            RemoteWin("office", "1", Ic.Inbox, "rm.inbox", new El(Tag.Div, W("rm.l1")).Class("rm-h"), new El(Tag.Div, W("rm.l2")).Class("rm-sub")),
            RemoteWin("office", "2", Ic.Draft, "rm.draft", new El(Tag.Div, W("rm.l1")).Class("rm-h"), new El(Tag.Div, W("rm.l2")).Class("rm-sub")),
            RemoteWin("office", "3", Ic.Folder, "rm.projects", Folder("rm.f1"), Folder("rm.f2"), Folder("rm.f3")),
            RemoteWin("laptop", "1", Ic.Inbox, "rm.inbox", new El(Tag.Div, W("rm.l2")).Class("rm-sub")))).Class("rm-app");

    /// <summary>The root of the Updates window: the script (<c>DeskDemo.js</c>, <c>b-deskupdates</c>) with the words of its steps.</summary>
    private sealed class UpdatesRoot(params IComponent[] children) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("c/DeskDemo.css"); h.Use("c/DeskDemo.js");
            h.Open(Tag.BDeskUpdates); h.Class("up"u8); h.AttrT(Attr.Data("steps"), K("upd.steps"));
            foreach (var c in children) c.Write(ref h);
            h.Close(Tag.BDeskUpdates);
        }
    }

    private static El Progress() => new El(Tag.Progress).Class("up-bar").Set(Attr.Max, "100").Set(Attr.Value, "0");

    private static El UpdateRow(string id, AppEntry app) => new El(Tag.Div,
        new AppIcon(app),
        new El(Tag.Div, new El(Tag.B, new Text(app.Name)), new El(Tag.Span, new Text("1.0.1 \u2192 1.0.2")).Class("up-ver"),
            new El(Tag.Div, Progress(), new El(Tag.Span).Class("up-step")).Class("up-prog").Flag(Attr.Hidden),
            new El(Tag.Span, new Icon(Ic.Check) { Small = true }, W("upd.done")).Class("up-ok").Flag(Attr.Hidden)).Class("up-info"),
        new El(Tag.Button, W("upd.go")).Class("btn up-go").Set(Attr.Type, "button")).Class("up-row").Set(Attr.Data("id"), id);

    /// <summary>
    /// The Updates window: three rows (JulOS, Docker, Finance), one button each and one for all. A press runs a SIMULATED progress (back up, download, install, restart, check), then "Up to date". Updating JulOS itself covers the whole window with an overlay.
    /// A real host gets the progress by polling its OWN server's status endpoint; the browser never talks to the update agent (the script of <c>DeskDemo.js</c> only plays the steps).
    /// </summary>
    public static IComponent Updates()
    {
        var julos = new AppEntry("julos", "JulOS", "/icon.svg", "/", ImageHref: AppIcons.FamilyPath("julos"));
        var docker = new AppEntry("docker", "Docker", "/icon.svg", "/", Symbol: "cpu", ImageHref: AppIcons.FamilyPath("docker"));
        var finance = new AppEntry("finance", "Finanzen", "/icon.svg", "/", Symbol: "coin", ImageHref: AppIcons.FamilyPath("finance"));
        return new UpdatesRoot(
            new El(Tag.Div, new El(Tag.H2, new Say(K("upd.head"), ("n", "3"))), new El(Tag.Button, W("upd.all")).Class("btn go up-all").Set(Attr.Type, "button")).Class("up-top"),
            new El(Tag.Div, UpdateRow("julos", julos), UpdateRow("docker", docker), UpdateRow("finance", finance)).Class("up-list"));
    }

    /// <summary>The made-up address of the Updates app; its window is one of the desk's own programs, so nothing is asked there.</summary>
    public const string UpdatesOrigin = "https://updates.example.com/";
}
