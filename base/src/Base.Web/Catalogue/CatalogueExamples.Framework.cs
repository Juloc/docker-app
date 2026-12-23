using Base.Web.Settings;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of what the framework added for the first real app (1.0 step 7d): the forms of the table. The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c> of the method.</summary>
internal static partial class CatalogueExamples
{
    private sealed record Route(Guid Id, string Name, string Target, bool On, IReadOnlyList<Route>? Kids = null);

    private static Guid RouteId(int n) => new($"00000000-0000-7000-8000-{n:000000000000}");

    private static readonly Route[] Plain =
    [
        new(RouteId(11), "files.example", "192.0.2.10:8080", true),
        new(RouteId(12), "wiki.example", "192.0.2.11:3000", true),
        new(RouteId(13), "old.example.com", "192.0.2.12:80", false),
    ];

    [Example("Lists", "Table with groups", "Rows in folding blocks. Each group has a head with a title, a count, buttons at its right and a switch; a group that is switched off greys its rows. A group is a tbody and folds with a check box inside the fold button, so it works without script.", typeof(Table<>), typeof(TableGroup<>), typeof(TableGroups<>), typeof(TableSwitch), typeof(GroupCell))]
    private static IComponent TableGroupsExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { From = ColumnFrom.M },
        ];
        TableGroup<Route>[] groups =
        [
            new("example.com", [Plain[0], Plain[1]])
            {
                Count = 2,
                Actions = static (ref Html h) =>
                {
                    h.Open(Tag.A); h.Class("btn"u8); h.Class("tbl"u8); h.Class("quiet"u8); h.Class("icon-only"u8); h.Set(Attr.Href, "/base/catalog"); h.AttrT(Attr.AriaLabel, "table.add"); h.AttrT(Attr.Title, "table.add");
                    Icon.Write(ref h, Ic.Plus);
                    h.Close(Tag.A);
                },
                Active = new TableSwitch("/base/catalog", true, "table.active", "/base/catalog"),
            },
            new("old.example.net", [Plain[2]]) { Head = new El(Tag.Span, new Text("old.example.net"), new El(Tag.Span, new T("catalog.p7d.table.mark")).Class("badge").Class("no")), Count = 1, Active = new TableSwitch("/base/catalog", false, "table.active", "/base/catalog") },
            new("a-very-long-name-of-a-domain.internal.subdomain.example.org", [Plain[1]])
            {
                Count = 1,
                Actions = static (ref Html h) => { new Menu("common.more_choices", MenuItem.Link("common.edit", "/base/catalog", Ic.Edit), MenuItem.Link("common.delete", "/base/catalog", Ic.Trash, danger: true)).Write(ref h); },
                Active = new TableSwitch("/base/catalog", true, "table.active", "/base/catalog"),
            },
            new("lab.example.net", [Plain[0]])
            {
                Count = 1,
                Actions = static (ref Html h) => { new Menu("common.more_choices", MenuItem.Link("common.edit", "/base/catalog", Ic.Edit)).Write(ref h); },
                Active = new TableSwitch("/base/catalog", true, "table.active", "/base/catalog"),
            },
            new("closed.example.org", [Plain[0]]) { Count = 1, Open = false },
        ];
        return new Table<Route>(new TableGroups<Route>(groups), columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label" };
        // end
    }

    [Example("Lists", "Table as a tree", "A row with children: the children lie in a soft block under it, a second level in a block inside it, and the page gives the lists. Written straight into the buffer; the block's corners are found while it is written, without a second pass.", typeof(Table<>))]
    private static IComponent TableTreeExample()
    {
        // show
        Route[] tree =
        [
            new(RouteId(21), "files.example", "192.0.2.10:8080", true,
            [
                new(RouteId(22), "/static", "192.0.2.10:8081", true),
                new(RouteId(23), "/api", "192.0.2.10:9000", true, [new(RouteId(24), "/api/v1", "192.0.2.10:9001", true), new(RouteId(25), "/api/v2", "192.0.2.10:9002", true)]),
            ]),
            new(RouteId(26), "wiki.example", "192.0.2.11:3000", true),
            new(RouteId(27), "a-very-long-name-of-a-route.internal.subdomain.example.com", "192.0.2.12:3000", true, [new(RouteId(28), "/a-long-path/that-goes-on-and-on/for-a-while/without-end", "192.0.2.12:3001", true)]),
        ];
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { From = ColumnFrom.M },
        ];
        return new Table<Route>(tree, columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label", Children = static r => r.Kids };
        // end
    }

    [Example("Forms", "Problem of a form", "A failure that belongs to no field (a name that is taken, a lockout) is the answer PageResult.Again(error) gives: the first form of the page shows it at its top as a danger notice, in the words of err.<code> of the texts (err.failed when there is none), without the page mapping it by hand. ProblemText writes those words, for a page that places the notice itself (it then reads Form.Problem).", typeof(ProblemText))]
    private static IComponent ProblemTextExample()
    {
        // show
        return Notice.Danger(new ProblemText(Base.Core.Error.Conflict("people.last_admin", "The last administrator cannot lose the role.")));
        // end
    }

    [Example("Lists", "Table with a line of its own on a phone", "On a phone a row is two lines: the title and the other columns side by side. A column with OwnLine stands on a line of its own under the title, so a cell that is a status with parts (a name, a state, a time) has a line each instead of one that runs on. PhoneOrder chooses its place there without moving it on a wide table: here the state is last on a phone though it stands before the target. Wide, it is a column like the others.", typeof(Table<>), typeof(Column<>))]
    private static IComponent TableOwnLineExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.state", static (ref Html h, Route r) => { h.Open(Tag.Span); h.Text(r.On ? "Online" : "Off"); h.Close(Tag.Span); h.Open(Tag.Span); h.Text("checked a minute ago"); h.Close(Tag.Span); }) { OwnLine = true, PhoneOrder = 9 },
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)),
        ];
        return new Table<Route>(Plain, columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label" };
        // end
    }

    [Example("Lists", "Table with detail", "A row folds open to a body that is already in the page. The fold button is a check box in a label, so it works without script; with script a click anywhere on the row opens it. DetailOpen says which rows are open when the page comes.", typeof(Table<>))]
    private static IComponent TableDetailExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { From = ColumnFrom.M },
        ];
        return new Table<Route>(Plain, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.p7d.table.label",
            Detail = static (ref Html h, Route r) =>
            {
                h.Open(Tag.P); h.Class("muted"u8); h.Text("Last checked a minute ago. The answer came in 12 ms."); h.Close(Tag.P);
                h.Open(Tag.P); h.Text(r.Name); h.Text(" forwards to "); h.Open(Tag.Code); h.Text(r.Target); h.Close(Tag.Code); h.Close(Tag.P);
            },
            DetailOpen = static r => r.Name.StartsWith("wiki", StringComparison.Ordinal),
        };
        // end
    }

    [Example("Lists", "Table with a switch", "The last column is a switch. It is one small form per row that posts the opposite state, with the form token, so it works without script and without a page of its own. A row that is off is greyed, and so are its children. A row may say it has no switch (Has; the same for the check box of a selection, Choosable): its cell stays empty and keeps its room. Here the second row has none.", typeof(Table<>), typeof(TableActive<>))]
    private static IComponent TableSwitchExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { From = ColumnFrom.M },
        ];
        return new Table<Route>(Plain, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.p7d.table.label",
            Active = new TableActive<Route>("table.active", static r => r.On, static r => r.Id, "/base/catalog/", "/active", "/base/catalog") { Has = static r => r.Name != "wiki.example" },
        };
        // end
    }

    // ---- Small parts ----

    [Example("Lists", "Short date", "The date in words for a list of days: weekday, day and month name in the person's language and zone (Sun 22 Nov, German So., 22. Nov.), the year only when it is not this year. h.ShortDate takes a DateOnly (a calendar day) or a moment (DateTimeOffset), and writes a time element with datetime. The names are the texts fmt.weekday.1 to 7 and fmt.month.1 to 12.", typeof(FormatWriters))]
    private static IComponent ShortDateExample()
    {
        // show
        return new ShortDateDemo();
        // end
    }

    [Example("Forms", "Copy text", "A text with a button that copies it, for a key or a link that is shown once. The text is always selectable with one press; with script a button appears and says Copied in place, and when copying is not allowed it selects the text.", typeof(CopyText))]
    private static IComponent CopyTextExample()
    {
        // show
        return new El(Tag.Div,
            new CopyText("https://example.com/invite/4f9c2a7e"),
            new CopyText("bk_live_192.0.2.1_9c3f2e7a41d5")).Class("stack");
        // end
    }

    [Example("Forms", "Hub sign-in in its own window", "The hub's sign-in form of an installed app (decision 749): in an app on the home screen a press opens the hub's flow in a window of its own, whose way back ends on the small page of HubWindowDone; that page tells the app's window and closes, and the app goes on signed in. In a browser tab, in a frame and without script the form posts in place. HubWindowDone is shown only on that page, never here, because it closes its window.", typeof(HubWindow), typeof(HubWindowDone))]
    private static IComponent HubWindowExample()
    {
        // show
        return new HubWindow(new Form(Here, [new Button("catalog.btn.primary", ButtonKind.Primary)]));
        // end
    }

    [Example("Forms", "Hub sign-in in a frame of another site", "The hub's button of an app in a frame of another site's desk (decision 759): the press opens a window with the normal top-level flow, which posts a one-time code back to this frame (its own origin only); the second form trades the code for the frame's own session. Without script the first form posts in place.", typeof(HubFrame))]
    private static IComponent HubFrameExample()
    {
        // show
        return new HubFrame(new Form(Here, [new Button("catalog.btn.primary", ButtonKind.Primary)]), null);
        // end
    }

    [Example("Forms", "Start by script", "A form that is pressed for the person once the page is there (decision 463): the sign-in page of an app linked to the hub, where the hub's button is the only way in. Without script the button waits for a press. A page that must not start again writes the form without the part. Paused here, so this page does not leave.", typeof(AutoStart))]
    private static IComponent AutoStartExample()
    {
        // show
        return new AutoStart(new Form(Here, [new Button("catalog.btn.primary", ButtonKind.Primary)])) { Paused = true };
        // end
    }

    [Example("Forms", "Secret shown once", "A key or codes that are shown only once (decision 460; the look of the recovery codes): the values in a fixed-width box, Copy (with script) and Download (a plain link to a small text file the server wrote into the address, so it works without script). One value breaks anywhere instead of leaving the box. The page that shows it answers no-store.", typeof(ShownOnceBox))]
    private static IComponent ShownOnceExample()
    {
        // show
        return new ShownOnceBox(["RK-7Q4M-2XWD-9FHC-K3TB-8NVA-6PJE-5LRG"], "recovery-key.txt", "Example app\n2026-12-10\n\nRK-7Q4M-2XWD-9FHC-K3TB-8NVA-6PJE-5LRG\n");
        // end
    }

    [Example("Forms", "Passkey button", "The button of the passkey ceremony: sign in, add a passkey to the account, or confirm a step instead of typing the password. It is written only where the instance has an address (PasskeySite) and is shown only with script and a browser that has WebAuthn; without them the password way is the page.", typeof(Passkey))]
    private static IComponent PasskeyExample()
    {
        // show
        return new El(Tag.Div,
            new Passkey(PasskeyMode.SignIn) { Next = "/", DividerKey = "passkey.or_password" },
            new Passkey(PasskeyMode.Add)).Class("stack");
        // end
    }

    [Example("Forms", "Push switch", "The switch \"Push on this device\" of the account page (decision 403): it asks the browser for the permission and makes the subscription for the phone push, then tells the app's doors. It is written only where push can work (the app has an address and the base's worker) and is shown only with script and a browser that has service workers and push; without script the account page lists the devices with a form to remove each. Here it is the real one: it subscribes this browser for the signed-in person, as on the account page.", typeof(PushSwitch))]
    private static IComponent PushSwitchExample()
    {
        // show
        return new El(Tag.Div, new PushSwitch()).Class("stack");
        // end
    }

    [Example("Frame", "Dialog in two columns", "The body of a large dialog (size l, 940 px) in two columns. Wide the columns stand side by side; below 760 px the second stands under the first.", typeof(DialogCard), typeof(DialogCols))]
    private static IComponent DialogColsExample()
    {
        // show
        var state = FormState.Empty;
        return new DialogCard("catalog.p7d.dialog.title", "/base/catalog",
            [new DialogCols(
                [new FormControl("a", "catalog.p7d.dialog.name", state, start: "files.example"), new FormControl("b", "catalog.p7d.dialog.target", state, start: "192.0.2.10:8080")],
                [new FormSwitch("c", "catalog.p7d.dialog.tls", state, true, "catalog.p7d.dialog.tls_hint"), new FormControl("d", "catalog.p7d.dialog.note", state, ControlKind.Multiline)])],
            [],
            [new LinkButton("/base/catalog", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, Button.Primary("common.save", Ic.Check)],
            'l');
        // end
    }

    [Example("Frame", "Dialog with a notice", "A notice in the body of a dialog, above its foot, with buttons of its own, and a foot with a start and an end side. The foot keeps its own place and padding: the buttons stand at the same edges as without the notice, on a phone and wide.", typeof(DialogCard), typeof(Notice))]
    private static IComponent DialogNoticeExample()
    {
        // show
        const string id = "demo-dialog-notice-form";
        var notice = Notice.Warn(new T("catalog.p7d.dialog.notice"),
            new El(Tag.Div, new Button("catalog.p7d.dialog.take", ButtonKind.Tonal) { FormId = id }, new Button("catalog.p7d.dialog.keep", ButtonKind.Tonal) { FormId = id }).Class("cluster"));
        return new DialogCard("catalog.p7d.dialog.title", "/base/catalog",
            [new Form(Here, notice, new FormControl("a", "catalog.p7d.dialog.name", FormState.Empty, start: "files.example")) { Id = id }],
            [new Button("catalog.p7d.dialog.pause", ButtonKind.Quiet) { FormId = id, IconName = Ic.Clock }, new LinkButton("/base/catalog", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }],
            [new LinkButton("/base/catalog", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("common.save", ButtonKind.Primary) { FormId = id, IconName = Ic.Check }],
            'l');
        // end
    }

    [Example("Frame", "Menu badge", "A small icon (something new), a count or a mark on a place of the menu, given by the page from what it has already read (page.Badge). A count is red; an app can ask for the accent or amber instead (MenuBadge.Of(n, MenuBadgeTone.Amber)). It costs no trip. This page gives a count of 3 to the first place and the icon to the third (never a dot, the owner forbids a dot as a status): look at the side list, or at the bar of a phone.", typeof(MenuBadge), typeof(MenuBadgeTone))]
    private static IComponent MenuBadgeExample()
    {
        // show
        // a page says it from its own data, in Define:   page.Badge("/inbox", MenuBadge.Of(unread));   page.Badge("/jobs", MenuBadge.Dot);   page.Badge("/alerts", MenuBadge.Mark);
        return Notice.Info("catalog.p7d.badge.text");
        // end
    }

    private static readonly SettingField[] ProxyFields =
    [
        SettingField.Number("proxy.cert_warn_days", "catalog.p7d.set.warn", 1, 90, 14, "catalog.p7d.set.warn_hint"),
        SettingField.Switch("proxy.stats", "catalog.p7d.set.stats", true),
        SettingField.Text("proxy.email", "catalog.p7d.set.email", 120),
        SettingField.OneOf("proxy.level", "catalog.p7d.set.level", [new("low", "catalog.p7d.set.level_low"), new("high", "catalog.p7d.set.level_high")], "low"),
        SettingField.List("proxy.hosts", "catalog.p7d.set.hosts", 10, 80, "catalog.p7d.set.hosts_hint"),
    ];

    [Example("Forms", "Settings group in error", "The same card after a post with two wrong fields (a number out of range, a list line the rule refuses): both are named at once under their fields and nothing of the card is saved.", typeof(SettingsGroup))]
    private static IComponent SettingsGroupErrorExample()
    {
        // show
        var failed = FormState.Failed(
            new Dictionary<string, string> { ["proxy.cert_warn_days"] = "500", ["proxy.hosts"] = "a.example.com\nnot a host" },
            new Dictionary<string, string> { ["proxy.cert_warn_days"] = "out_of_range", ["proxy.hosts"] = "invalid" }, focus: false);
        return new SettingsGroup("catalog.p7d.set.title", ProxyFields, new Dictionary<string, string>(), failed, "/base/catalog");
        // end
    }

    [Example("Forms", "Settings under one form", "Several cards under ONE form and no button of their own: the page's action pill saves it (a Button with FormId = SettingsForm.DefaultId). A section may have a note under its card. SettingsForm { Save = true } puts a Save at the end instead.", typeof(SettingsForm), typeof(SettingsSection))]
    private static IComponent SettingsFormExample()
    {
        // show
        // the page's action pill holds the button that sends the form: it names it, so the form works without script (PAGE-01)
        return new El(Tag.Div,
            new SettingsForm(
                [new SettingsSection("catalog.p7d.set.title", [ProxyFields[0], ProxyFields[1]]) { NoteKey = "catalog.p7d.set.warn_hint" }, new SettingsSection("catalog.p7d.set.title", [ProxyFields[2], ProxyFields[3]])],
                new Dictionary<string, string>(), FormState.Empty, "/base/catalog"),
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary) { FormId = SettingsForm.DefaultId, IconName = Ic.Check }) { Pill = true }).Class("stack");
        // end
    }

    [Example("Forms", "Settings groups on one page", "Several cards, each with its own form id (SettingsGroup.Id): the post says which card was sent, so only that card shows what was entered and its failure and the other keeps its own values. Here the first card was sent and has a wrong number.", typeof(SettingsGroup))]
    private static IComponent SettingsGroupsExample()
    {
        // show
        var failed = FormState.Failed(
            new Dictionary<string, string> { ["_form"] = "limits", ["proxy.cert_warn_days"] = "500" },
            new Dictionary<string, string> { ["proxy.cert_warn_days"] = "out_of_range" }, focus: false);
        SettingField[] limits = [ProxyFields[0]];
        SettingField[] contact = [ProxyFields[2]];
        return new El(Tag.Div,
            new SettingsGroup("catalog.p7d.set.title", limits, new Dictionary<string, string>(), failed, "/base/catalog") { Id = "limits" },
            new SettingsGroup("catalog.p7d.set.contact", contact, new Dictionary<string, string> { ["proxy.email"] = "\"ops@example.com\"" }, failed, "/base/catalog") { Id = "contact" }).Class("stack");
        // end
    }

    [Example("Forms", "Settings with a placeholder", "A setting's default can show in the empty field: PlaceholderKey is a text key, PlaceholderValue is a value of the data (encoded), such as the default itself. The placeholder is no value: saving the empty field still takes the setting back to its default.", typeof(SettingsGroup), typeof(SettingField))]
    private static IComponent SettingsPlaceholderExample()
    {
        // show
        SettingField[] fields =
        [
            SettingField.Text("proxy.listen", "catalog.p7d.set.listen", 80) with { PlaceholderValue = "caddy:443" },
            SettingField.Text("proxy.email", "catalog.p7d.set.email", 120) with { PlaceholderKey = "catalog.p7d.set.email_ph" },
            SettingField.Number("proxy.cert_warn_days", "catalog.p7d.set.warn", 1, 90, 14) with { PlaceholderValue = "14" },
        ];
        return new SettingsGroup("catalog.p7d.set.title", fields, new Dictionary<string, string>(), FormState.Empty, "/base/catalog");
        // end
    }

    [Example("Forms", "Settings group", "A group of the installation's settings as one card, drawn from their declared fields (number, switch, text, choice, and a list: one value to a line) with what is stored or the default; SettingsGroup.Read turns the form back into the changes the service takes, whose rules decide what is stored. Read(form, fields, rules, scope) asks the rules too, so every wrong field of the card is named at once and nothing of it is saved.", typeof(SettingsGroup), typeof(SettingField), typeof(SettingKind))]
    private static IComponent SettingsGroupExample()
    {
        // show
        var stored = new Dictionary<string, string> { ["proxy.cert_warn_days"] = "30", ["proxy.email"] = "\"ops@example.com\"", ["proxy.hosts"] = "[\"a.example.com\",\"b.example.com\"]" };
        return new SettingsGroup("catalog.p7d.set.title", ProxyFields, stored, FormState.Empty, "/base/catalog");
        // end
    }

    [Example("Lists", "Item bar over the pages of one thing", "The bar over the pages of one item (decision 652, from the machine bar of Rechner): a switch between the items (Chips whose chips are links to the same page for another item, so it works without script), a line of facts (a wrapped line under the bar, hidden below 900 px), the Live mark (a dot and the word, never colour alone) and icon buttons that lead somewhere (aria-label and title from a text key, 44 px on a phone). The second bar has no switch: a bold name with an icon and one summary fact that stays on the phone. Empty parts are not written. The words are the app's own texts (here: bar.live of the base and the catalogue's own).", typeof(ItemBar), typeof(Markup), typeof(BarFact), typeof(BarButton))]
    private static IComponent ItemBarExample()
    {
        // show
        var items = new Chips("catalog.bar_switch",
            new Chip("/base/catalog", null, true, "Alpha", "monitor"), new Chip("/base/catalog", null, false, "Beta", "monitor"), new Chip("/base/catalog", null, false, "Gamma", "monitor"));
        var one = new ItemBar
        {
            Switch = items,
            Facts = [new BarFact("catalog.bar_fact", ("what", "Alpha")), new BarFact("catalog.bar_fact", ("what", "8 cores")), new BarFact("catalog.bar_fact", ("what", "16 GB"))],
            Live = true,
            Buttons = [new BarButton("/base/catalog", "refresh", "catalog.bar_restart"), new BarButton("/base/catalog", "power", "catalog.bar_stop")],
        };
        var all = new ItemBar { NameIcon = "monitor", Name = new BarFact("catalog.bar_all", ("n", "3")), Summary = new BarFact("catalog.bar_fact", ("what", "2 on, 1 off")) };
        var up = new Markup((ref Html h) => { h.Duration(TimeSpan.FromHours(50)); h.Gap(); h.Rate(1_250_000); });   // a few lines need no class: Markup (decision 651)
        return new El(Tag.Div, one, all, up).Class("stack");
        // end
    }

    [Example("Frame", "Workspace, first state", "The four things that are script by nature (PAGE-01): an app's desktop, a remote picture, a terminal and a file explorer. A page names which one it is in its attribute, [Page(route, permission) { Workspace = Workspace.Terminal }], and writes a WorkspaceStart: the server's first state, which is all a person sees without script. The desktop shows its app grid or links, each app opening in its own tab; the other three a notice that they need script and the links to the server pages around them.", typeof(WorkspaceStart), typeof(WorkspaceLinks), typeof(WorkspaceLink), typeof(Workspace))]
    private static IComponent WorkspaceStartExample()
    {
        // show
        WorkspaceLink[] apps = [new("https://files.example/", new Text("Files"), NewTab: true), new("https://wiki.example/", new Text("Wiki"), NewTab: true)];
        WorkspaceLink[] around = [new("/base/catalog", new Text("Settings"))];
        return new El(Tag.Div,
            new WorkspaceStart(Workspace.Desktop, new WorkspaceLinks(apps)) { Sample = true },
            new WorkspaceStart(Workspace.Terminal, links: around) { Sample = true }).Class("stack");
        // end
    }

    [Example("Lists", "App grid with a folder", "The apps of a desktop (decision 389, KIT-04): a search field that is a GET form (?q=, filtered on the server, case and accents folded; the name that starts with it first, then a word that starts with it, then anywhere), the favourites on top, then the person's folders and the other apps by name. An app's icon is an image of this server in one shape (AppIcon: the variable --ico-r, a rounded square, a circle on a phone). A folder is a tile whose button opens its apps in the browser's own popover, so it works without script; an app of another address opens in its own tab.", typeof(AppGrid), typeof(AppTile), typeof(AppFolder), typeof(AppIcon), typeof(AppEntry), typeof(DeskState), typeof(DeskFolder))]
    private static IComponent AppGridExample()
    {
        // show
        AppEntry[] apps =
        [
            new("todo", "Todo", "/icon.svg", "/base/catalog", Symbol: "check"), new("calendar", "Calendar", "/icon.svg", "/base/catalog", Symbol: "calendar"), new("files", "Files", "/icon.svg", "https://files.example/", Symbol: "folder"),
            new("notes", "School notes", "/icon.svg", "/base/catalog", "school", Symbol: "school"), new("docker", "Docker", "/icon.svg", "/base/catalog", Symbol: "cpu"), new("caddy", "Caddy", "/icon.svg", "/base/catalog", Symbol: "shield"),
        ];
        var desk = DeskState.Empty with { Favourites = ["todo", "calendar"], Folders = [new DeskFolder("System", ["docker", "caddy"])] };
        return new AppGrid(apps, desk, null, "/base/catalog");
        // end
    }

    [Example("Frame", "Desktop shell: dock, window, launcher", "The desktop shell of a page with Workspace.Desktop (SHELL-03, decision 389; the whole thing is at /base/catalog/desk). From 600 px wide a page is framed by DeskFrame instead of the side menu and the pill: the menu bar, the wallpaper with its windows, and the dock (DeskDock) with the pinned apps at the bottom, left or right as the person chose (DeskState.Dock). A window (DeskWin) is where the desk left it, with its title bar and menu; a phone gets the launcher (Launcher): at a glance, the favourites, the search pill that opens the app drawer, and the recent apps as cards, all of it the browser's own popovers and a GET form, so it works without script. With script the switcher (b-switch, decision 395) adds Alt+` (never Alt+Tab), the overview and the phone's swipe cards of the live windows. Here the dock and the launcher stand in the flow of the page.", typeof(DeskFrame), typeof(DeskDock), typeof(DeskWin), typeof(Launcher), typeof(DeskWindow))]
    private static IComponent DeskShellExample()
    {
        // show
        AppEntry[] apps = [new("todo", "Todo", "/icon.svg", "/base/catalog", Symbol: "check"), new("calendar", "Calendar", "/icon.svg", "/base/catalog", Symbol: "calendar"), new("files", "Files", "/icon.svg", "https://files.example/", Symbol: "folder")];
        var desk = DeskState.Empty with { Pinned = ["todo", "files"], Favourites = ["todo", "calendar"], Windows = [new DeskWindow("todo", "/base/catalog", 0.1, 0.1, 0.5, 0.5, "normal")] };
        return new El(Tag.Div,
            new DeskDock([apps[0], apps[2]], "/base/catalog") { Inline = true },
            new DeskWin(apps[0], desk.Windows[0], new Text("The page of the app, with its own shell.")) { Focus = true },
            new Launcher(desk, apps, "/base/catalog") { Inline = true, Glance = new Text("Mon, 7 Dec, 2 tasks open") }).Class("stack");
        // end
    }

    [Example("Frame", "Taskbar: windows of an app", "The list of an app's windows above its key in the taskbar and in its right-click menu (decisions 500 and 817; Desk.js): one WindowRow per window, its title (it activates the window) and the small round X (RoundClose, it closes only that window, without switching to it); the row of the active window is coloured; a tick for the active window (a minimised one says so), no app head, no \u22ee. The windows list on a click; the same rows with their X are in the right-click menu. An app in a window asks the desk for another window of its own with baseDesk.open(url, title) and sets its title with baseDesk.title(text) (Kit/dock.js, decision 501; BaseAppOptions.Dock); the desk takes the message only from that window's own frame and exact origin, only for an address of that origin, and draws the title as text. A remote window is a row of the same shape: its X is bound to the session and the window id. The markup here is what the script makes, written with the same parts; with no script the key is the link of the app.", typeof(DeskDock), typeof(WindowRow))]
    private static IComponent TaskbarWindowsExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div,
                new WindowRow("Session 1 \u00b7 build") { Current = true },
                new WindowRow("Session 2 \u00b7 logs") { Minimised = true },
                new WindowRow("Session 3 \u00b7 a page with a very long title that is cut")).Class("d-wlist").Class("inline").Set(Attr.Role, "menu")).Class("stack");
        // end
    }

    [Example("Frame", "Taskbar: the list of a click and the lines of a menu", "What a click on a key of an app with several windows lists (WindowChoice: the app's icon, the window's title in bold, under it small Active, Open or Minimised, a tick for the active one; no X) and the lines of the right-click menu over a key (TaskMenuLine: an icon and a word, then the pin line). Desk.js copies both from templates and fills them with textContent; nothing opens by hovering.", typeof(WindowChoice), typeof(TaskMenuLine))]
    private static IComponent TaskbarChoiceExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div,
                new WindowChoice { Title = "Todo \u00b7 shopping", State = "Active", Current = true },
                new WindowChoice { Title = "Todo", State = "Minimised" }).Class("d-wlist").Class("inline").Set(Attr.Role, "menu"),
            new El(Tag.Div,
                new TaskMenuLine { Icon = Ic.Minus, Text = "Minimise" },
                new TaskMenuLine { Icon = Ic.X, Text = "Close window" },
                new TaskMenuLine { Icon = Ic.Pin, Text = "Pin to taskbar" }).Class("d-wlist").Class("inline").Set(Attr.Role, "menu")).Class("stack");
        // end
    }

    [Example("Frame", "Round close button", "The small round X (RoundClose, decision 817): an icon only, a 28 px raised circle with a 44 px hit area and an accessible name (\"Close Session 2\" when it names the thing it closes). It carries no action itself; the part that owns the row listens for data-act=\"close\". Used in the window list of the taskbar and free for a tab, a chip or a file row.", typeof(RoundClose))]
    private static IComponent RoundCloseExample()
    {
        // show
        return new El(Tag.Div, new RoundClose(), new RoundClose { Name = "Session 2" }).Class("stack");
        // end
    }

    [Example("Frame", "Popover anchored to a button", "A popover that opens at its button (AnchoredPopover, decision 817): the browser's own popover, opened by popovertarget without script, put above (or, with Below, under) the button and aligned to its start, centre or end, kept inside the window (Anchored.js). The clock of the taskbar opens one with the notices above a calendar. A button outside the taskbar keeps the place its class gives it; give the button's box the class anchor-here to have it placed.", typeof(AnchoredPopover))]
    private static IComponent AnchoredPopoverExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div, new El(Tag.Button, new Text("Open the panel")).Set(Attr.Type, "button").Set(Attr.PopoverTarget, "anchor-demo").Class("btn")).Class("anchor-here"),
            new AnchoredPopover("anchor-demo", new Text("Anything small: a few lines, a list, a calendar.")) { Align = PopoverAlign.Start, Below = true, Class = "anchor-demo" }).Class("stack");
        // end
    }

    [Example("Frame", "Taskbar key with strokes", "The key of an app in the taskbar (TaskKey, decision 817), the same for a local and a remote app: one long accent stroke for the ACTIVE app, two short ones when it has several open windows, a short grey stroke for an app that is open in the background, a number only for notices. The active app's key is filled with the accent tint. Desk.js writes the strokes from the windows; the parts here show the three states.", typeof(TaskKey))]
    private static IComponent TaskKeyExample()
    {
        // show
        AppEntry todo = new("todo", "Todo", "/icon.svg", "/base/catalog", Symbol: "check"), files = new("files", "Files", "/icon.svg", "/base/catalog", Symbol: "folder"), notes = new("notes", "Notes", "/icon.svg", "/base/catalog", Symbol: "school");
        return new El(Tag.Div, new El(Tag.Nav, new TaskKey(todo), new TaskKey(files) { Background = true }, new TaskKey(notes) { Strokes = 3, Notices = 2 }, new TaskKey(files) { Strokes = 5 }).Class("d-dock").Class("inline").Class("bottom")).Class("stack");
        // end
    }

    [Example("Frame", "Tray, the status area", "The status area (Tray, decision 850) at the right of the taskbar: the status the host gives (a battery or CPU load), the number of unread notices, and the time over the date; the whole key opens the notices above the calendar (Notify and the calendar of the desk). The same data (TrayData) writes the compact form for a phone's status bar: the time and date in one line, the apps that have notices as small icons with their count, and a chip for an open remote session. The number is for notices only; the clock keeps itself current (b-clock).", typeof(Tray), typeof(TrayData))]
    private static IComponent TrayExample()
    {
        // show
        AppEntry mail = new("mail", "Mail", "/icon.svg", "/base/catalog", Symbol: "check"), files = new("files", "Files", "/icon.svg", "/base/catalog", Symbol: "folder");
        var data = new TrayData { Notices = 3, Apps = [new(mail, 2), new(files, 1)], Status = new Text(TrayText.Percent(24.4)), Remote = "Office PC" };
        return new El(Tag.Div, new El(Tag.Nav, new Tray(data)).Class("d-dock").Class("inline").Class("bottom"), new El(Tag.Div, new Tray(data) { Compact = true })).Class("stack");
        // end
    }

    [Example("Frame", "Drag helper", "The one drag helper of the desk (Drag.js, decision 817): a window by its title bar or edge, an icon of the wall and anything that wants a drag use dragGesture(event, { onStart, onMove, onEnd, onTap }). A mouse starts after 4 px, a finger after a long press (a swipe before that stays a scroll) with a short buzz, and a finger that lets go without moving gets onTap (the callers open their menu there); during the drag nothing is selected and no ghost picture starts, Escape cancels, onMove runs once a frame and the click after a drop is swallowed once. The chip here follows the pointer inside its box.", typeof(RoundClose))]
    private static IComponent DragHelperExample()
    {
        // show
        return new DragDemo();
        // end
    }

    [Example("Frame", "Widget tiles", "The presets of a widget tile on the desk and on a phone's home (SHELL-04, decisions 402 and 900): small is 2x2 cells, medium 4x2 and large 4x4 (a tile may have any W x H of the free grid, from 1x1 to the whole area), each a box of a fixed size, so a tile never changes its room (SHELL-02). WidgetFrame(entry, size, action) writes one: a skeleton of the exact box, the content, a grip that only the script shows (Widgets.js moves and sizes the tiles in the free grid) and the context menu (the sizes the widget has, remove; posts to the desktop page, kind widget). The content of an app's widget is its own Widget part (a Part that draws for ?size=), shown in a sandboxed frame of the tile's size, never as foreign markup in the desk; a host's own tile may pass its own content (WidgetEntry.Content) as here. The person chooses at /base/catalog/desk?widgets=1.", typeof(WidgetFrame), typeof(WidgetNumber), typeof(WidgetEntry), typeof(Widget), typeof(WidgetSize))]
    private static IComponent WidgetTilesExample()
    {
        // show
        var number = new WidgetEntry("todo", "Todo", "open", "Open tasks", [WidgetSize.Small, WidgetSize.Wide], "/base/catalog", new WidgetNumber(new Text("7"), new Text("tasks open")));
        var dates = new WidgetEntry("calendar", "Calendar", "today", "Today", [WidgetSize.Wide, WidgetSize.Large], "/base/catalog", new RowList(new ListRow(null, new Text("Dentist"), new Text("10:30")), new ListRow(null, new Text("Training"), new Text("18:30"))) { Variant = ListVariant.Dense });
        return new El(Tag.Div,
            new WidgetFrame(number, WidgetSize.Small, "/base/catalog"),
            new WidgetFrame(dates, WidgetSize.Wide, "/base/catalog"),
            new WidgetFrame(dates, WidgetSize.Large, "/base/catalog")).Class("wg-showcase");
        // end
    }

    [Example("Frame", "Glance parts", "What a phone's home shows at a glance, as parts an app only fills with data (decision 852): GlanceCard is the big time, the date and \"Up next\" with the next appointment (a bar in its colour, the title, time and place; the part picks the next one from the appointments the app gives); TasksCard is a card of tasks (the title, a chip with how many are open, the first three open ones with a round tick, \"+n more\"); AgendaCard is a day's card (the number and weekday, the first two appointments, \"+n more\"). GlanceCard goes into Launcher.Glance (DeskFrame.Glance); the two cards are the content of a widget tile (WidgetEntry.Content, or the Content of an app's own Widget). They are for display: the app's own page changes the data. The colours are the ten category colours of the base.", typeof(GlanceCard), typeof(TasksCard), typeof(AgendaCard), typeof(AgendaEvent), typeof(TaskLine), typeof(GlanceText))]
    private static IComponent GlanceExample()
    {
        // show
        AgendaEvent[] Events(DateTimeOffset at) => [new("Doctor's appointment", at.AddHours(2), "15:00", "Park Clinic", 0), new("Weekly market", at.AddHours(5), "17:30", "Market square", 2), new("Training", at.AddHours(8), "20:00", "Sports hall", 5)];
        var tasks = new WidgetEntry("todo", "Todo", "today", "Today", [WidgetSize.Small], "/base/catalog", new TasksCard("Today", [new("Tidy up"), new("Take out trash"), new("Gift for Olivia"), new("Call the dentist")]));
        var agenda = new WidgetEntry("calendar", "Calendar", "today", "Today", [WidgetSize.Small], "/base/catalog", new ByLanguage((_, now) => new AgendaCard(DateOnly.FromDateTime(now.UtcDateTime), Events(now))));
        return new El(Tag.Div,
            new El(Tag.Div, new ByLanguage((_, now) => new GlanceCard(Events(now)))).Class("l-top"),
            new El(Tag.Div, new WidgetFrame(tasks, WidgetSize.Small, "/base/catalog"), new WidgetFrame(agenda, WidgetSize.Small, "/base/catalog")).Class("wg-showcase")).Class("stack");
        // end
    }

    [Example("Actions", "Context menu", "The Menu of an app tile, a dock item, a window's title bar or the desktop, opened where the person points (decision 389 part 5): a right click, a long press on a touch screen (about half a second) or the Menu key / Shift+F10; Escape and a press outside close it. ContextMenu(kind, menu, host) writes the custom element b-context around the host and its existing Menu; kind is app, dock, window or desk. Without script the Menu's own \"⋯\" is there, so nothing needs the script (PAGE-01). The changes of the desk post to the page of the desktop, which hands the fields to ChangeDesk (DeskChange.FromForm).", typeof(ContextMenu), Files = ["c/DeskFrame.css"])]
    private static IComponent ContextMenuExample()
    {
        // show
        var app = new AppEntry("todo", "Todo", "/icon.svg", "/base/catalog", Symbol: "check");
        var menu = new Menu("desk.app_menu",
            MenuItem.Link("desk.open", app.Href, Ic.External),
            MenuItem.Separator(),
            MenuItem.Post("desk.pin", Here, Ic.Grid, false, ("kind", "pin"), ("value", "todo"), ("on", "1")));
        return new ContextMenu("app", menu, new AppTile(app)) { Class = "d-tile" };
        // end
    }
}

/// <summary>Loads the demo script of the drag helper (the chip of the catalogue's example).</summary>
internal sealed class DragDemo : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/TaskParts.css");
        h.Use("c/DragDemo.js");
        h.Open(Tag.BDragDemo); h.Class("drag-box"u8);
        h.Open(Tag.Span); h.Class("drag-chip"u8); h.Text("Drag me"); h.Close(Tag.Span);
        h.Close(Tag.BDragDemo);
    }
}

/// <summary>What a page writes for a day in a list: <c>h.ShortDate</c> of a day, of a moment, and of a day of another year.</summary>
internal sealed class ShortDateDemo : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("stack"u8);
        h.Open(Tag.Li); h.ShortDate(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(h.Context.Now, h.Context.Zone).DateTime)); h.Close(Tag.Li);
        h.Open(Tag.Li); h.ShortDate(h.Context.Now.AddDays(-3)); h.Close(Tag.Li);
        h.Open(Tag.Li); h.ShortDate(h.Context.Now.AddYears(-1)); h.Close(Tag.Li);
        h.Close(Tag.Ul);
    }
}
