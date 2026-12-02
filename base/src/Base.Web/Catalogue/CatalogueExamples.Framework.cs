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
        new(RouteId(11), "files.example.com", "192.0.2.10:8080", true),
        new(RouteId(12), "wiki.example.com", "192.0.2.11:3000", true),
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
                    h.Open(Tag.A); h.Class("btn"u8); h.Class("mini"u8); h.Class("quiet"u8); h.Class("icon-only"u8); h.Set(Attr.Href, "/base/catalog"); h.AttrT(Attr.AriaLabel, "table.add"); h.AttrT(Attr.Title, "table.add");
                    Icon.Write(ref h, Ic.Plus);
                    h.Close(Tag.A);
                },
                Active = new TableSwitch("/base/catalog", true, "table.active", "/base/catalog"),
            },
            new("old.example.net", [Plain[2]]) { Count = 1, Active = new TableSwitch("/base/catalog", false, "table.active", "/base/catalog") },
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
            new(RouteId(21), "files.example.com", "192.0.2.10:8080", true,
            [
                new(RouteId(22), "/static", "192.0.2.10:8081", true),
                new(RouteId(23), "/api", "192.0.2.10:9000", true, [new(RouteId(24), "/api/v1", "192.0.2.10:9001", true), new(RouteId(25), "/api/v2", "192.0.2.10:9002", true)]),
            ]),
            new(RouteId(26), "wiki.example.com", "192.0.2.11:3000", true),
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
        return new Notice("danger", new ProblemText(Base.Core.Error.Conflict("people.last_admin", "The last administrator cannot lose the role.")));
        // end
    }

    [Example("Lists", "Table with a line of its own on a phone", "On a phone a row is two lines: the title and the other columns side by side. A column with OwnLine stands on a line of its own under the title, so a cell that is a status with parts (a name, a state, a time) has a line each instead of one that runs on. Wide, it is a column like the others.", typeof(Table<>), typeof(Column<>))]
    private static IComponent TableOwnLineExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)),
            new("catalog.p7d.table.state", static (ref Html h, Route r) => { h.Open(Tag.Span); h.Text(r.On ? "Online" : "Off"); h.Close(Tag.Span); h.Open(Tag.Span); h.Text("checked a minute ago"); h.Close(Tag.Span); }) { OwnLine = true },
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
            Active = new TableActive<Route>("table.active", static r => r.On, static r => r.Id, "/base/catalog/", "/active", "/base/catalog") { Has = static r => r.Name != "wiki.example.com" },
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

    [Example("Frame", "Dialog in two columns", "The body of a large dialog (size l, 940 px) in two columns. Wide the columns stand side by side; below 760 px the second stands under the first.", typeof(DialogCard), typeof(DialogCols))]
    private static IComponent DialogColsExample()
    {
        // show
        var state = FormState.Empty;
        return new DialogCard("catalog.p7d.dialog.title", "/base/catalog",
            [new DialogCols(
                [new FormControl("a", "catalog.p7d.dialog.name", state, start: "files.example.com"), new FormControl("b", "catalog.p7d.dialog.target", state, start: "192.0.2.10:8080")],
                [new FormSwitch("c", "catalog.p7d.dialog.tls", state, true, "catalog.p7d.dialog.tls_hint"), new FormControl("d", "catalog.p7d.dialog.note", state, ControlKind.Multiline)])],
            [],
            [new LinkButton("/base/catalog", "common.cancel", ButtonKind.Quiet), new Button("common.save")],
            'l');
        // end
    }

    [Example("Frame", "Dialog with a notice", "A notice in the body of a dialog, above its foot, with buttons of its own, and a foot with a start and an end side. The foot keeps its own place and padding: the buttons stand at the same edges as without the notice, on a phone and wide.", typeof(DialogCard), typeof(Notice))]
    private static IComponent DialogNoticeExample()
    {
        // show
        const string id = "demo-dialog-notice-form";
        var notice = new Notice("warn", new T("catalog.p7d.dialog.notice"),
            new El(Tag.Div, new Button("catalog.p7d.dialog.take", ButtonKind.Tonal) { FormId = id }, new Button("catalog.p7d.dialog.keep", ButtonKind.Tonal) { FormId = id }).Class("cluster"));
        return new DialogCard("catalog.p7d.dialog.title", "/base/catalog",
            [new Form("/base/catalog", notice, new FormControl("a", "catalog.p7d.dialog.name", FormState.Empty, start: "files.example.com")) { Id = id }],
            [new Button("catalog.p7d.dialog.pause", ButtonKind.Quiet) { FormId = id }, new LinkButton("/base/catalog", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }],
            [new LinkButton("/base/catalog", "common.cancel", ButtonKind.Quiet), new Button("common.save") { FormId = id }],
            'l');
        // end
    }

    [Example("Frame", "Menu badge", "A dot, a count or a mark on a place of the menu, given by the page from what it has already read (page.Badge). It costs no trip. This page gives a count of 3 to the first place and a dot to the second: look at the side list, or at the bar of a phone.", typeof(MenuBadge))]
    private static IComponent MenuBadgeExample()
    {
        // show
        // a page says it from its own data, in Define:   page.Badge("/inbox", MenuBadge.Of(unread));   page.Badge("/jobs", MenuBadge.Dot);   page.Badge("/alerts", MenuBadge.Mark);
        return new Notice("", new T("catalog.p7d.badge.text"));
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
