using Base.Core;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Catalogue;

/// <summary>
/// The examples of the catalogue (KIT-02): every method is one living example, the real component with made-up data, in its kinds and states. The C# shown under an example is the text between
/// <c>// show</c> and <c>// end</c> of its method, read from this very file (it is embedded), so the code on the page and the code that runs cannot differ. An example names the components it covers in
/// its <see cref="ExampleAttribute"/>; the test <c>CatalogueTests</c> fails when a public component of Base.Ui is covered by none. Texts are keys of <c>catalog.*</c> (English only, the page is for people who build apps).
/// </summary>
internal static partial class CatalogueExamples
{
    /// <summary>Where a demo's action goes back to: the page, at the part it stands in (decision 545; the code shown under an example says "/base/catalog").</summary>
    private static string Here => Catalogue.Here();

    private static FormState Wrong(string field, string code, string entered = "") =>
        FormState.Failed(new Dictionary<string, string> { [field] = entered }, new Dictionary<string, string> { [field] = code }, focus: false);

    // ---- Frame ----

    [Example("Frame", "Page head", "The one heading of a page, a way back, a second line and the main action. A page does not make it: it calls Title, Sub, Back and Action on its PageBody.", typeof(PageHead))]
    private static IComponent PageHeadExample()
    {
        // show
        return new PageHead("catalog.page.title", null, "catalog.page.sub", null, "/base/catalog",
            [new LinkButton("/base/catalog", "catalog.page.action", ButtonKind.Primary) { IconName = Ic.Plus }]);
        // end
    }

    [Example("Frame", "Page head with two actions", "The head wraps: a long title keeps its line and the actions go under it when they do not fit beside it (a phone), and stand at the right when they do. Look at this at 375 px.", typeof(PageHead))]
    private static IComponent PageHeadTwoActionsExample()
    {
        // show
        return new PageHead(null, "Quarterly report of the whole family of shared accounts", "catalog.page.sub", null, "/base/catalog",
            [new LinkButton("/base/catalog", "common.edit", ButtonKind.Quiet) { IconName = Ic.Edit }, new LinkButton("/base/catalog", "catalog.page.action", ButtonKind.Primary) { IconName = Ic.Plus }]);
        // end
    }

    [Example("Frame", "Card", "A card with a title and its children stacked. Flush takes the padding away, for a table or a list inside. Id gives the card an anchor, so a link inside the page (#new-link) can lead to it. Action is a button or a link written beside the title, at the end of the head (the last card here); without it the card is as it was.", typeof(Card))]
    private static IComponent CardExample()
    {
        // show
        return new El(Tag.Div,
            new Card("catalog.card.title", new El(Tag.P, new T("catalog.card.text")).Class("muted")) { Id = "catalog-card" },
            new Card("catalog.card.flush", new EmptyState(Ic.Inbox, "catalog.empty.title")) { Flush = true },
            new Card("catalog.card.title", new El(Tag.P, new T("catalog.card.text")).Class("muted")) { Action = new LinkButton("/", "common.next", ButtonKind.Quiet) }).Class("stack");
        // end
    }

    [Example("Frame", "Action bar", "The page's actions, the same in every app (decision of 2026-12-14): a page adds an ActionBar and the frame writes it in the top bar, the page itself keeps nothing. The first primary action is the one main action (on a phone an icon beside the title, on a computer a button with its text in the page's head), every other action stands behind the three dots (a popover: it opens without script). Never more than the main action and the three dots on a phone. Nothing floats over the content, unless the app sets BaseAppOptions.ActionsDock: then a wide screen (from 900 px) shows the main action and the three dots in a floating dock at the bottom, which becomes the selection bar while rows are chosen (a phone keeps the top bar). This page's own bar (the check mark and the three dots above) is the live example; here the bar is written in place, held in its box, as it looks where a page is outside the frame.", typeof(ActionBar))]
    private static IComponent ActionBarExample()
    {
        // show
        return new ActionBar("catalog.bar.text", Ic.Info,
            new LinkButton("/base/catalog", "catalog.btn.quiet", ButtonKind.Quiet) { IconName = Ic.X },
            new LinkButton("/base/catalog", "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Check });
        // end
    }

    [Example("Actions", "A key that is off", "A LinkButton with OffKey stands in its place but cannot be used now: a disabled button, its tooltip says why (the text of the key). For a key that must stay where it is, in a row, a banner or the bar.", typeof(LinkButton))]
    private static IComponent OffKeyExample()
    {
        // show
        return new LinkButton("/base/catalog", "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Check, OffKey = "catalog.btn.off_why" };
        // end
    }

    [Example("Frame", "Action bar with selection and save", "The same ActionBar with its two extras, which the frame also puts in the top bar. SelectionForm and SelectionActions (with Pill) turn the top bar into the selection bar while a check box of that form is ticked: clear, \"n selected\", the actions as icons (more than three: two and the three dots), on a computer the floating bar at the bottom. ShowOnChangeOf names a form whose Save and Cancel stand in the top bar once something in it has changed (without script they stay). A button may send a form that stands elsewhere on the page (Button.FormId). Here the bar is held in its box.", typeof(ActionBar))]
    private static IComponent ActionPillExample()
    {
        // show
        return new ActionBar(null, null,
            new LinkButton("/base/catalog", "catalog.btn.quiet", ButtonKind.Quiet) { IconName = Ic.X },
            new LinkButton("/base/catalog", "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Check }) { Pill = true };
        // end
    }

    [Example("Frame", "Bar at the bottom of the frame", "BaseAppOptions.FrameBar: a bar of the app at the bottom of every page of its frame (a player). On a phone it is one plate with the places, on a wide screen a plate of its own over the content. The app's script shows it (takes hidden away) and, while it must live on, sets data-keep-on: links, back and forward then change the page softly and the bar keeps running. The demo at /base/catalog/bar has a number that goes on counting over a page change.", typeof(PageBody))]
    private static IComponent FrameBarExample()
    {
        // show
        return new LinkButton("/base/catalog/bar", "catalog.bardemo.open", ButtonKind.Quiet);
        // end
    }

    [Example("Frame", "Foot bar of a step flow", "The bar at the foot of a step flow (decision 768): the first action on the left (the way back), an optional text in the middle, the step's main action on the right. On a phone it is fixed above the tab pill, on a computer at the foot of the content, so the main button is never below long content; the frame leaves it where the page wrote it (it is no ActionBar, which the frame moves into the top bar), and a spacer lets the page's last line scroll clear of it. Here the bar is held in its box.", typeof(FootBar))]
    private static IComponent FootBarExample()
    {
        // show
        return new FootBar(new Text("Step 2 of 4"),
            new LinkButton("/base/catalog", "catalog.btn.quiet", ButtonKind.Quiet) { IconName = Ic.X },
            new LinkButton("/base/catalog", "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Check });
        // end
    }

    [Example("Frame", "List of settings areas", "On a phone the settings are a list of areas (icon, name, a line, an arrow) and an area is a page of its own with a way back; a wide screen has the same areas, with the same lines, in the side menu, which the settings switch to (decision 859), and goes from this list to the first area. A page puts SettingsAreas first on its settings page (SettingsAreas { Admin = true } is the administration's list); the frame writes it from the places that have a SettingsGroup. Here the markup is shown with made-up areas.", typeof(SettingsAreas))]
    private static IComponent SettingsAreasExample()
    {
        // show
        static IComponent Area(string icon, string title, string sub) =>
            new El(Tag.A, new El(Tag.Span, new Icon(icon)).Class("dot"), new El(Tag.Span, new El(Tag.B, new T(title)), new El(Tag.Span, new T(sub))).Class("area-text"), new Icon(Ic.Right)).Class("area-item").Set(Attr.Href, "/base/catalog");
        return new El(Tag.Nav, Area(Ic.Eye, "settings.appearance", "settings.sub.appearance"), Area(Ic.Shield, "account.title", "settings.sub.account"), Area(Ic.Sliders, "install.title", "settings.sub.install")).Class("area-list");
        // end
    }

    [Example("Frame", "Settings menu entry", "An area in the side menu that the settings and the administration swap to (decision 859): icon, name, the line under it (Place.SubKey, two lines at most) and an arrow; the area that holds the page is the white raised key. The frame writes it; here the markup is shown.", typeof(SettingsAreas))]
    private static IComponent SettingsMenuEntryExample()
    {
        // show
        static IComponent Entry(string icon, string title, string sub, bool current)
        {
            var entry = new El(Tag.A, new Icon(icon), new El(Tag.Span, new El(Tag.Span, new T(title)).Class("nav-area-name"), new El(Tag.Span, new T(sub)).Class("nav-area-sub")).Class("nav-area-text"), new Icon(Ic.Right))
                .Class("nav-item nav-area").Set(Attr.Href, "/base/catalog");
            return current ? entry.Set(Attr.AriaCurrent, "page") : entry;
        }
        return new El(Tag.Nav, Entry(Ic.Eye, "settings.appearance", "settings.sub.appearance", true), Entry(Ic.Shield, "account.title", "settings.sub.account", false)).Class("nav");
        // end
    }

    [Example("Frame", "Capsule and tabs", "A bar of links to states (capsule) or to pages (tabs; with Wrap they wrap onto a second line on a phone instead of swiping). The page says which one is current, so it works without script and after a reload.", typeof(Capsule), typeof(Tabs), typeof(NavLink))]
    private static IComponent CapsuleTabsExample()
    {
        // show
        NavLink[] items =
        [
            new("/base/catalog", "catalog.nav.all", Current: true),
            new("/base/catalog?open=1", "catalog.nav.open"),
            new("/base/catalog?done=1", "catalog.nav.done"),
        ];
        return new El(Tag.Div, new Capsule("catalog.nav.label", items), new Tabs("catalog.nav.label", items),
            // Wrap: on a phone the tabs wrap onto a second line instead of swiping sideways, a tab never wider than the row
            new Tabs("catalog.nav.label", items) { Wrap = true }).Class("stack");
        // end
    }

    [Example("Frame", "Pager", "The link to the next rows of a list: a cursor in the address, never an offset. Nothing is written without a next page.", typeof(Pager))]
    private static IComponent PagerExample()
    {
        // show
        return new Pager("/base/catalog?after=0194f0a0-0000-7000-8000-000000000001");
        // end
    }

    // ---- Actions ----

    [Example("Actions", "Buttons", "A button sends its form; a link button leads somewhere. Every kind, with an icon, icon only (the label stays for a screen reader), wide (the door) and a link that opens in a new tab (NewTab: with rel noopener noreferrer), and the small size of a row: LinkButton.Mini and PostButton.Mini (both default false, full size), for a small icon link beside a small post button.", typeof(Button), typeof(LinkButton), typeof(PostButton), typeof(ButtonKind))]
    private static IComponent ButtonsExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div,
                new Button("catalog.btn.primary", ButtonKind.Primary),
                new Button("catalog.btn.tonal", ButtonKind.Tonal),
                new Button("catalog.btn.quiet", ButtonKind.Quiet),
                new Button("catalog.btn.outline", ButtonKind.Outline),
                new Button("catalog.btn.neutral", ButtonKind.Neutral),
                new Button("catalog.btn.danger", ButtonKind.Danger),
                new Button("catalog.btn.quiet_danger", ButtonKind.QuietDanger)).Class("cluster"),
            new El(Tag.Div,
                new Button("catalog.btn.icon", ButtonKind.Primary) { IconName = Ic.Check },
                new Button("common.edit", ButtonKind.Quiet) { IconName = Ic.Edit, IconOnly = true },
                new LinkButton("/base/catalog", "catalog.btn.link", ButtonKind.Tonal) { IconName = Ic.Right },
                new LinkButton("https://example.com/help", "catalog.btn.new_tab", ButtonKind.Outline) { NewTab = true }).Class("cluster"),
            new El(Tag.Div,
                new LinkButton("/base/catalog", "common.edit", ButtonKind.Quiet) { IconName = Ic.Edit, IconOnly = true, Mini = true },
                new PostButton("/base/catalog", "common.delete") { Kind = ButtonKind.QuietDanger, IconName = Ic.Trash, IconOnly = true }).Class("cluster"),
            new Button("catalog.btn.wide", ButtonKind.Primary) { Wide = true }).Class("stack");
        // end
    }

    [Example("Actions", "Speak button", "A quiet icon button that speaks a text with the voice of the device in a given language (a word to learn). It is written hidden and shown by its script only where the browser can speak. It takes the voice of the exact language, else one of the same language (Indonesian also as \"in\"), and with none it says so quietly and speaks nothing: never with a wrong voice.", typeof(SpeakButton))]
    private static IComponent SpeakButtonExample()
    {
        // show
        return new El(Tag.Div, new T("catalog.speak.word"), new SpeakButton("selamat pagi", "id-ID"), new SpeakButton("guten Morgen", "de-DE")).Class("cluster");
        // end
    }

    [Example("Actions", "Keys in one pill", "What else one does with the thing above, as one raised pill (KeyPill) at the end of a line; on a phone each key stands on its own, all of one width.", typeof(KeyPill))]
    private static IComponent KeyPillExample()
    {
        // show
        return new KeyPill(
            new LinkButton("/base/catalog", "catalog.btn.link", ButtonKind.Quiet) { IconName = Ic.Right },
            new Button("common.edit", ButtonKind.Quiet) { IconName = Ic.Edit },
            new Button("common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        // end
    }

    [Example("Actions", "Quiet link", "A link that looks like a quiet text button (a second way at the door, a way on without a form).", typeof(QuietLink))]
    private static IComponent QuietLinkExample()
    {
        // show
        return new QuietLink("/base/catalog", "catalog.btn.link");
        // end
    }

    // ---- Forms ----

    [Example("Forms", "Form with fields", "A form the browser sends itself: post, and a hidden field with the session's token (SEC-04). The label stands above its field (FORM-01); a hidden field carries what travels with the form. A hint may hold words or numbers of the data ({n} in its text), encoded by the writer.", typeof(Form), typeof(FormControl), typeof(ControlKind), typeof(HiddenField))]
    private static IComponent FormExample()
    {
        // show
        var state = FormState.Empty;
        return new Form(Here,
            new FormControl("title", "catalog.field.title", state, maxLength: 100).Placeholder("catalog.field.title_ph").Required(),
            new FormControl("amount", "catalog.field.amount", state, ControlKind.Number).Range("0", "100").Hint("catalog.field.hint"),
            new FormControl("date", "catalog.field.date", state, ControlKind.Date),
            new FormControl("note", "catalog.field.note", state, ControlKind.Multiline, maxLength: 500).Hint("catalog.field.note_hint", ("n", 500)),
            new FormControl("q", "common.search", state, ControlKind.Search).LabelHidden("catalog.field.search"),
            new HiddenField("next", "/base/catalog"),
            Button.Primary("common.save"));
        // end
    }

    [Example("Forms", "Code field", "ControlKind.Code (decision 840) is a multi-line field for code, a config file or a command: a textarea like Multiline, in the fixed-width face, 8 rows, with spellcheck, autocapitalize, autocorrect and autocomplete off and no soft wrapping (the field scrolls sideways, so a line stays a line).", typeof(ControlKind))]
    private static IComponent CodeFieldExample()
    {
        // show
        var state = FormState.Empty;
        return new Form(Here,
            new FormControl("conf", "catalog.field.code", state, ControlKind.Code, start: "server {\n    listen 8080;\n}").Hint("catalog.field.code_hint"),
            Button.Primary("common.save"));
        // end
    }

    [Example("Forms", "Field, help and button in one line", "A form with Layout = \"line\": the field takes the room and its button is exactly as high, top and bottom level (UI-RULES D7). The example goes into the placeholder; a longer explanation is not a line under the field but the (i) beside it, whose text opens as a popover (InfoTip; also without script).", typeof(InfoTip))]
    private static IComponent LineFormExample()
    {
        // show
        return new Form(Here,
            new FormControl("title", "catalog.field.title", FormState.Empty, maxLength: 100).LabelHidden("catalog.field.title_ph"),
            new InfoTip("catalog-line-tip", "catalog.line.tip"),
            new HiddenField("next", "/base/catalog"),
            Button.Primary("common.save")) { Layout = "line" };
        // end
    }

    [Example("Forms", "A field in error", "A wrong field shows what was entered, its error in words with a mark, and, on a real page, the first one asks for the focus (FORM-02; this example does not, or it would scroll the catalogue to itself). Every wrong field of one post shows at once.", typeof(FormState))]
    private static IComponent FieldErrorExample()
    {
        // show
        var state = FormState.Failed(
            new Dictionary<string, string> { ["title"] = "", ["amount"] = "500" },
            new Dictionary<string, string> { ["title"] = "required", ["amount"] = "out_of_range" },
            focus: false);          // a real page leaves this out: its first wrong field takes the focus. Here it would scroll the whole catalogue to this example
        return new Form(Here,
            new FormControl("title", "catalog.field.title", state, maxLength: 100).Required(),
            new FormControl("amount", "catalog.field.amount", state, ControlKind.Number).Range("0", "100").Hint("catalog.field.hint"),
            Button.Primary("common.save"));
        // end
    }

    [Example("Forms", "Choices", "A native choice, a check box, a switch, a segmented choice and a slider. All are real inputs, so they work and post without script; the slider is a groove filled up to its knob, from the first byte.", typeof(FormSelect), typeof(FormCheck), typeof(FormSwitch), typeof(FormSegmented), typeof(FormSlider), typeof(Choice))]
    private static IComponent ChoicesExample()
    {
        // show
        var state = FormState.Empty;
        return new Form(Here,
            new FormSelect("list", "catalog.field.list", state,
                [new("home", "catalog.field.home"), new("work", "catalog.field.work"), new("later", "catalog.field.later")], start: "work").Hint("catalog.field.hint"),
            new FormCheck("remind", "catalog.field.check", state, start: true),
            new FormSwitch("notify", "catalog.field.switch", state, start: true, hintKey: "catalog.field.switch_hint"),
            new FormSwitch("trust", "catalog.field.trust", state, start: false, hintKey: "catalog.field.trust_hint"),
            new FormSegmented("view", "catalog.field.view", state,
                [new("list", "catalog.field.list_view", Ic.List), new("grid", "catalog.field.grid_view", Ic.Sliders), new("table", "catalog.field.table_view")], start: "table"),
            new FormSlider("volume", "catalog.field.slider", state, 0, 100, 70),
            Button.Primary("common.save"));
        // end
    }

    [Example("Forms", "Colour choice", "The person's own colour without script: the app's colour, the presets, and a free choice through the browser's own colour input. The page reads the answer with ColorChoice.Read.", typeof(ColorChoice), typeof(AccentPresets))]
    private static IComponent ColourExample()
    {
        // show
        return new Form(Here, new ColorChoice("catalog.colour.label", "catalog.colour.hint", FormState.Empty, current: "#00897b"), Button.Primary("common.save"));
        // end
    }

    [Example("Forms", "Mark choice", "A round mark for a category or a collection: one of the ten category colours and one symbol of the app's list, each with \"none\" first, as real radio rows. The page reads the answer with MarkChoice.Read, which refuses anything else.", typeof(MarkChoice))]
    private static IComponent MarkChoices()
    {
        // show
        string[] symbols = ["bookmark", "key", "user", "bolt"];
        return new El(Tag.Div,
            new Form(Here, new MarkChoice(FormState.Empty, symbols, color: "4", icon: "key"), Button.Primary("common.save")) { Id = "mark-chosen" },
            new Form(Here, new MarkChoice(FormState.Empty, symbols), Button.Primary("common.save")) { Id = "mark-none" },
            new Form(Here, new MarkChoice(FormState.Empty, symbols, icon: "key").SymbolsOnly("sym", "catalog.mark.symbol").NoneShows("bolt"), Button.Primary("common.save")) { Id = "mark-symbols" },
            new Form(Here, new MarkChoice(FormState.Empty, symbols, icon: "key") { Form = PartForm.B }.SymbolsOnly("sym_b", "catalog.mark.symbol"), Button.Primary("common.save")) { Id = "mark-b" });
        // end
    }

    [Example("Forms", "Text suggestions", "A text field that offers values while the person types (a datalist the browser shows); the person may type something else. Values are encoded, an empty list writes nothing.", typeof(FormControl))]
    private static IComponent SuggestionsExample()
    {
        // show
        return new Form(Here,
            new FormControl("host", "catalog.field.title", FormState.Empty).Suggestions(["alpha", "bravo", "charlie"]),
            Button.Primary("common.save")) { Id = "suggest" };
        // end
    }

    // ---- Lists ----

    private sealed record Row(Guid Id, string Title, bool Done, DateTimeOffset At);

    private static readonly Row[] Rows =
    [
        new(new Guid("00000000-0000-7000-8000-000000000001"), "Water the plants", false, new DateTimeOffset(2026, 11, 28, 9, 30, 0, TimeSpan.Zero)),
        new(new Guid("00000000-0000-7000-8000-000000000002"), "Call the plumber about the kitchen tap", true, new DateTimeOffset(2026, 11, 27, 18, 5, 0, TimeSpan.Zero)),
        new(new Guid("00000000-0000-7000-8000-000000000003"), "A long title that has to wrap on a phone because it says rather more than a title usually does", false, new DateTimeOffset(2026, 11, 26, 7, 45, 0, TimeSpan.Zero)),
    ];

    [Example("Lists", "Table", "A table over rows. Every row is written straight into the buffer (no object per row). On a narrow panel a row becomes two lines; a column may link, show from a width on, or align to the right. Row buttons come from RowAction.", typeof(Table<>), typeof(Column<>), typeof(ColumnFrom), typeof(RowAction), typeof(RowKind))]
    private static IComponent TableExample()
    {
        // show
        Column<Row>[] columns =
        [
            new("catalog.table.name", static (ref Html h, Row r) => h.Text(r.Title)) { Link = static (ref Html h, Row r) => h.SetUrl(Attr.Href, "/items/", r.Id) },
            new("catalog.table.state", static (ref Html h, Row r) =>
            {
                if (r.Done) Badge.Write(ref h, "catalog.badge.done", BadgeKind.Ok);
                else Badge.Write(ref h, "catalog.badge.open", BadgeKind.Neutral);
            }),
            new("catalog.table.created", static (ref Html h, Row r) => h.Stamp(r.At)) { From = ColumnFrom.M },
        ];
        return new Table<Row>(Rows, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.table.label",
            Actions = static (ref Html h, Row r) =>
            {
                if (r.Done) RowAction.Link(ref h, "/items/", r.Id, "/edit", "common.edit", Ic.Edit, RowKind.Quiet);
                else RowAction.Post(ref h, "/items/", r.Id, "/done", "catalog.table.tick", Ic.Check, RowKind.Main, "done", "1", Here);
            },
        };
        // end
    }

    [Example("Lists", "Table with switches", "Things with a few switches each. Wide: column heads and the switches under them; narrow: each switch says its own word at the right edge and a missing one takes no line. A cell is a switch, a pale one that cannot be pressed, a key, \"loading\" or nothing.", typeof(SwitchTable), typeof(SwitchRow), typeof(SwitchCell))]
    private static IComponent SwitchTableExample()
    {
        // show
        static SwitchCell Toggle(string name, string label, bool on) => SwitchCell.Switch(new FormSwitch(name, label, FormState.New(), on));
        return new SwitchTable("catalog.table.name", ["catalog.switches.use", "catalog.switches.act"],
        [
            new("Calendar", [Toggle("a", "catalog.switches.use", true), Toggle("b", "catalog.switches.act", false)]),
            new("Finance", [SwitchCell.None, Toggle("c", "catalog.switches.act", false)]) { NoteKey = "catalog.switches.note" },
            new("Health", [SwitchCell.Pale, SwitchCell.Pale]) { NoteKey = "catalog.switches.silent", Danger = true, Key = new Button("catalog.switches.again", ButtonKind.Tonal) { Size = ButtonSize.Small } },
            new("Machines", [SwitchCell.Key(new Button("catalog.switches.allow", ButtonKind.Tonal) { Size = ButtonSize.Small }), Toggle("d", "catalog.switches.act", false)]),
            new("Mail", [SwitchCell.Waiting, SwitchCell.Waiting]),
        ], "catalog.empty.title");
        // end
    }

    private sealed record RuleRow(string Name, string Title, bool On, bool Switchable);

    private static readonly RuleRow[] RuleRows =
    [
        new("proxy-timeout", "Proxy timeout", true, true),
        new("cert-warning", "Warn before a certificate runs out", false, true),
        new("built-in", "A rule that cannot be switched", true, false),
    ];

    [Example("Lists", "Table with row keys", "The switch column and row buttons for rows that are named, not numbered: the address is made of a fixed start, a short text key (letters, digits, dashes; a rule's name, encoded) and a fixed end. A row with nothing to switch (Has) has an empty cell that keeps its room. On a phone the main action of a row stays beside it and the quiet icon buttons are left to the row's own page.", typeof(RowAction))]
    private static IComponent TableKeysExample()
    {
        // show
        // the name leads to the row's own page: on a phone that is where the quiet buttons are reached
        Column<RuleRow>[] columns = [new("catalog.table.name", static (ref Html h, RuleRow r) => h.Text(r.Title)) { Link = static (ref Html h, RuleRow r) => h.SetUrl(Attr.Href, "/rules/", r.Name, "/edit") }];
        return new Table<RuleRow>(RuleRows, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.table.label",
            Actions = static (ref Html h, RuleRow r) =>
            {
                RowAction.Link(ref h, "/rules/", r.Name, "/edit", "common.edit", Ic.Edit, RowKind.Quiet);
                if (r.Switchable) RowAction.Post(ref h, "/rules/", r.Name, "/run", "catalog.table.tick", Ic.Check, RowKind.Main, "run", "1", Here);
            },
            Active = TableActive<RuleRow>.ByKey("catalog.table.switch", static r => r.On, static r => r.Name, "/rules/", "/active", "/base/catalog") with { Has = static r => r.Switchable },
        };
        // end
    }

    private sealed record Block(string Address, string Reason, string Until);

    private static readonly Block[] Blocks =
    [
        new("2001:db8:85a3:8d3:1319:8a2e:370:7348", "Too many failed sign-ins", "until 14:05"),
        new("192.0.2.17", "Probing for files", "until 15:30"),
    ];

    [Example("Lists", "Table with a long first line", "The main action of a row is its icon on a phone (its text stays for a screen reader and as the title of the button), so the first line keeps its room; a first column that is content and cannot be short (an IPv6 address) says Wrap and breaks over lines instead of ending in dots. On a wide table the text of the action stands beside its icon. Look at it at 375 px.", typeof(RowAction), typeof(RowKind))]
    private static IComponent TableLongFirstLineExample()
    {
        // show
        Column<Block>[] columns =
        [
            new("catalog.table.address", static (ref Html h, Block b) => h.Text(b.Address)) { Wrap = true },
            new("catalog.table.reason", static (ref Html h, Block b) => h.Text(b.Reason)),
            new("catalog.table.until", static (ref Html h, Block b) => h.Text(b.Until)) { OwnLine = true },
        ];
        return new Table<Block>(Blocks, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.table.label",
            Actions = static (ref Html h, Block b) => RowAction.Post(ref h, "/blocks/", b.Address.Replace(':', '-').Replace('.', '-'), "/release", "catalog.table.release", Ic.Check, RowKind.Main, "release", "1", Here),
        };
        // end
    }

    [Example("Lists", "Number boxes", "One to four number boxes in a row: a number and a label (a text key, or a ready text with NumberBox.OfText; the icon is not drawn in the B2 look); a box with a link leads to the list it counts. A grid of two columns on a phone. A count a list must not make itself comes in a deferred part (see Parts with script).", typeof(NumberBox), typeof(NumberStrip))]
    private static IComponent NumberBoxExample()
    {
        // show
        return new NumberStrip("number.strip",
            new NumberBox(Ic.Clock, 12, "catalog.nav.open", "/base/catalog?open=1"),
            // a label that is a text of the app's own (a name from data), encoded when written
            NumberBox.OfText(Ic.Check, 5, "Jularr Usenet"),
            new NumberBox(Ic.List, 17, "catalog.nav.all", "/base/catalog"),
            // a value of the app's own words, with the change against before: an arrow, a sign, a tone
            new NumberBox(Ic.Down, "1.3 GB", "catalog.nav.size") { Change = new NumberChange("+12 %", ChangeDirection.Up, "warn") });
        // end
    }

    [Example("Lists", "State tiles and a row of panels", "More than four number boxes (NumberStrip.Many) are tiles of equal height in a grid that fits as many as it can in one row and two columns on a phone; a box may have a tag (a Badge or a StateTag), a second line and a selected state (a link to the chosen filter says aria-current). PanelRow puts panels with weights side by side (2 next to 1), equal in height, stacked on a phone; no script.", typeof(NumberBox), typeof(NumberStrip), typeof(PanelRow))]
    private static IComponent StateTilesExample()
    {
        // show
        var tiles = new NumberStrip("number.strip",
            new NumberBox(Ic.List, 17, "catalog.nav.all", "/base/catalog") { Selected = true, Sub = "2 added today" },
            new NumberBox(Ic.Clock, 12, "catalog.nav.open", "/base/catalog?open=1") { Badge = new StateTag("waiting") },
            new NumberBox(Ic.Check, 5, "catalog.nav.done", "/base/catalog?done=1") { Badge = new StateTag("ok") },
            new NumberBox(Ic.Down, "1.3 GB", "catalog.nav.size") { Sub = "of 20 GB" },
            new NumberBox(Ic.Clock, 3, "catalog.nav.open") { Badge = new StateTag("warn") },
            new NumberBox(Ic.Check, 0, "catalog.nav.done")) { Many = true };
        // two panels: the first twice as wide as the second, as high as the row
        return new El(Tag.Div, tiles, new PanelRow(
            (2, new Card("catalog.nav.open", new El(Tag.P, new Text("Two parts of the width.")))),
            (1, new Card("catalog.nav.done", new El(Tag.P, new Text("One part.")))))).Class("stack");
        // end
    }

    [Example("Records and totals", "Cards of an overview", "RowWell is a short list in a set-in well with raised rows: a title or a head of its own (Head), the rows (ListRow), a foot (the way to the whole list) and words when it is empty; every line ends in dots. OnPhone and InPairs say how many rows show where there is little room. PanelGrid puts two or four such cards under each other on a phone, two in a row on a computer and all four on a big screen, equal in height. FlagLead puts a country's flag in the place of a row's round tile, or its icon while the country is not known. No script.", typeof(RowWell), typeof(PanelGrid), typeof(FlagLead))]
    private static IComponent OverviewCardsExample()
    {
        // show
        static IComponent Name(string name) => new Text(name);
        return new PanelGrid(
            new RowWell("catalog.nav.open", [
                new ListRow(new FlagLead("de", Ic.Shield), Name("192.0.2.14"), Name("2 hours left"), new StateTag("warn")),
                new ListRow(new FlagLead(null, Ic.Shield), Name("198.51.100.7"), Name("5 hours left"), new StateTag("waiting"))])
                { Foot = new LinkButton("/base/catalog", "catalog.nav.all", ButtonKind.Tonal) { IconName = Ic.Right } },
            new RowWell("catalog.nav.done", [])
                { Head = new NumberStrip("number.strip", new NumberBox(Ic.Check, 0, "catalog.nav.done")), Empty = new El(Tag.P, new Text("Nothing yet.")) });
        // end
    }

    [Example("Building blocks", "Raised number tiles with icon, tag and graph", "The number tiles with three opt-in options: ShowIcon draws the icon as a small round tile at the start of the first row and puts the tag (Badge) at its end; Spark (with SparkLabel for a screen reader) adds a mini graph under the second line; NumberStrip.Raised makes each tile the white raised card material, at least 14 rem wide, one column on a phone. The chosen tile takes the look of the active tab key and, as a link, says aria-current.", typeof(NumberBox), typeof(NumberStrip))]
    private static IComponent RaisedNumberTilesExample()
    {
        // show
        return new NumberStrip("number.strip",
            new NumberBox(Ic.Down, "3.4 MB/s", "catalog.nav.all", "/base/catalog") { ShowIcon = true, Selected = true, Sub = "1 active, 0 waiting", Badge = new StateTag("ok") { Text = "VPN, NL" } },
            new NumberBox(Ic.Clock, "0 B/s", "catalog.nav.open") { ShowIcon = true, Sub = "0 active, 4 waiting", Badge = new StateTag("warn") { Text = "Paused" } },
            new NumberBox(Ic.Activity, 128, "catalog.nav.done") { ShowIcon = true, Sub = "of the last hour", Spark = [3, 5, 4, 9, 7, 12, 10, 14], SparkLabel = "Requests of the last hour: 3 to 14" }) { Many = true, Raised = true };
        // end
    }

    [Example("Lists", "List with an add row and a delete row", "A list in a card: rows with a round tile (dot), a title (rn), a second line (rm) and a tag at the right, also on a phone; the entry that makes a new row is a normal row with an arrow (addrow), not a coloured link. The dangerous one is a card of its own in soft red (delrow).", typeof(Card), typeof(Icon), typeof(AddRow), typeof(DeleteRow), typeof(RowList))]
    private static IComponent AiryListExample()
    {
        // show
        return new El(Tag.Div,
            new Card("catalog.list.title",
                new RowList(
                    new ListRow(new Lead(Ic.Inbox), new T("catalog.list.first"), new T("catalog.list.first_sub"), Badge.Wait("catalog.badge.new")),
                    new ListRow(new Lead(Ic.Check, "c"), new T("catalog.list.second"), new T("catalog.list.second_sub"), Badge.Ok("catalog.badge.done")),
                    new ListRow(new Lead("folder", "f"), new T("catalog.list.third"), new T("catalog.list.third_sub"), Badge.Danger("catalog.badge.failed")),
                    new AddRow("/base/catalog", "catalog.list.add")
                )),
            new DeleteRow("/base/catalog", "catalog.list.delete", "catalog.list.delete_sub")).Class("stack");
        // end
    }

    [Example("Lists", "Values box and number trio", "A box of values to check (a name at the left, the value at the right) with a quiet line under it. Markup and CSS only; the class names are those of the Family Design page (block vals, bt, kv, quiet).", typeof(El))]
    private static IComponent ValuesExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div,
                new El(Tag.Div, new T("catalog.vals.title")).Class("bt"),
                new El(Tag.Div, new El(Tag.Span, new T("catalog.vals.name")).Class("k"), new El(Tag.Span, new T("catalog.vals.name_v")).Class("v")).Class("kv"),
                new El(Tag.Div, new El(Tag.Span, new T("catalog.vals.size")).Class("k"), new El(Tag.Span, new T("catalog.vals.size_v")).Class("v")).Class("kv")).Class("block").Class("vals"),
            new El(Tag.P, new Icon(Ic.Globe), new T("catalog.vals.note")).Class("quiet"));
        // end
    }

    [Example("Lists", "Progress and numbers", "A card with a tag and a line, the number trio (a number and its label, three side by side) and a meter under it. Markup and CSS only (card hero2, trio, meter, mfill).", typeof(El), Files = ["c/Meter.css"])]
    private static IComponent ProgressExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div, Badge.Ok("catalog.hero.badge"), new El(Tag.Span, new T("catalog.hero.sub")).Class("rm")).Class("hs"),
            new El(Tag.Div,
                new El(Tag.Div, new El(Tag.B, new T("catalog.trio.a_v")), new El(Tag.Span, new T("catalog.trio.a"))),
                new El(Tag.Div, new El(Tag.B, new T("catalog.trio.b_v")), new El(Tag.Span, new T("catalog.trio.b"))),
                new El(Tag.Div, new El(Tag.B, new T("catalog.trio.c_v")), new El(Tag.Span, new T("catalog.trio.c")))).Class("trio"),
            new El(Tag.Div, new El(Tag.I).Class("mfill").Class("meter-w-31")).Class("meter")).Class("card").Class("hero2");
        // end
    }

    [Example("Messages", "Result card", "The calm result of a step: a round mark (a tick, or a quiet one for a refusal), a line and a second line. Markup and CSS only (resbox).", typeof(Icon))]
    private static IComponent ResultCardExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Span, new Icon(Ic.Check)).Class("ring"),
            new El(Tag.Div, new El(Tag.Div, new T("catalog.res.title")).Class("rn"), new El(Tag.Div, new T("catalog.res.text")).Class("rm"))).Class("resbox");
        // end
    }

    [Example("Frame", "Pill", "The bar of a phone: one floating box with the places as round icon buttons, the current one in the colour. The real bar is fixed at the bottom of the page; this one lies in the flow (pill inline). A place has its name for a screen reader.", typeof(Icon), Files = ["c/Dock.css"])]
    private static IComponent PillExample()
    {
        // show
        static El Place(string icon, string label, bool on = false) { var a = new El(Tag.A, new El(Tag.Span, new Icon(icon)).Class("tab-pill"), new El(Tag.Span, new T(label))).Class("tab").Set(Attr.Href, "/base/catalog"); if (on) a.Set(Attr.AriaCurrent, "page"); return a; }
        return new El(Tag.Div,
            new El(Tag.Nav, new El(Tag.Div, Place("home", "catalog.side.home", true), Place("grid", "catalog.side.lists"), Place("activity", "catalog.side.usage"), Place("sliders", "catalog.side.settings")).Class("tabs-scroll")).Class("shell-tabs")).Class("pill").Class("inline");
        // end
    }

    [Example("Frame", "Side menu", "The menu of a wide screen: a card with the mark and the name of the app, the places as soft rows, the current one tinted, and the foot at the bottom. The real menu is as high as the page; this one lies in the flow (side inline).", typeof(Icon))]
    private static IComponent SideExample()
    {
        // show
        static El Item(string icon, string label, bool on = false) { var a = new El(Tag.A, new Icon(icon), new El(Tag.Span, new T(label))).Class("nav-item").Set(Attr.Href, "/base/catalog"); if (on) a.Set(Attr.AriaCurrent, "page"); return a; }
        return new El(Tag.Aside,
            new El(Tag.A, new El(Tag.Span, new Icon("spark")).Class("btile"), new El(Tag.B, new T("catalog.side.app"))).Class("brand").Set(Attr.Href, "/base/catalog"),
            new El(Tag.Nav, Item("home", "catalog.side.home", true), Item("grid", "catalog.side.lists"), Item("activity", "catalog.side.usage")).Class("nav"),
            new El(Tag.Nav, Item("sliders", "catalog.side.settings")).Class("nav").Class("nav-foot")).Class("side").Class("inline");
        // end
    }

    [Example("Lists", "Bar chart, donut and line chart", "Three small charts as markup and CSS only: bars (the current one has the colour, a height is a class h-10 to h-100), a donut (circles with dash lengths) and lines (paths). One colour for one series; several colours only for the parts of a whole and for several lines.", typeof(El))]
    private static IComponent SmallChartsExample()
    {
        // show
        static El Bar(string label, string height, bool now = false) { var d = new El(Tag.Div, new El(Tag.I).Class(height), new El(Tag.Span, new Text(label))); if (now) d.Class("now"); return d; }
        static El Seg(string cls, string dash, string offset) => new El(Tag.Circle).Class(cls).Set(Attr.Of("cx"), "60").Set(Attr.Of("cy"), "60").Set(Attr.Of("r"), "50").Set(Attr.Of("stroke-dasharray"), dash).Set(Attr.Of("stroke-dashoffset"), offset);
        static El Line(string cls, string d) => new El(Tag.Path).Class(cls).Set(Attr.Of("d"), d);
        return new El(Tag.Div,
            new El(Tag.Div, Bar("M", "h-40"), Bar("T", "h-60"), Bar("W", "h-30"), Bar("T", "h-80", true), Bar("F", "h-50"), Bar("S", "h-20")).Class("bars"),
            new El(Tag.Div,
                new El(Tag.Svg, new El(Tag.Circle).Class("t").Set(Attr.Of("cx"), "60").Set(Attr.Of("cy"), "60").Set(Attr.Of("r"), "50"),
                    Seg("s1", "126 188", "0"), Seg("s2", "75 239", "-126"), Seg("s3", "50 264", "-201")).Set(Attr.Of("viewbox"), "0 0 120 120").Set(Attr.Of("aria-hidden"), "true"),
                new El(Tag.Div, new El(Tag.Span, new El(Tag.I).Class("s1"), new T("catalog.donut.a")), new El(Tag.Span, new El(Tag.I).Class("s2"), new T("catalog.donut.b")), new El(Tag.Span, new El(Tag.I).Class("s3"), new T("catalog.donut.c"))).Class("legend")).Class("donut"),
            new El(Tag.Div, new El(Tag.Svg, Line("s1", "M0 100 C40 90 60 40 100 50 S170 90 200 40 S260 20 300 30"), Line("s2", "M0 110 C50 100 80 80 120 85 S190 60 230 70 S280 50 300 55")).Set(Attr.Of("viewbox"), "0 0 300 130").Set(Attr.Of("preserveaspectratio"), "none").Set(Attr.Of("aria-hidden"), "true")).Class("lines")).Class("stack");
        // end
    }

    [Example("Lists", "Empty state", "What a list shows when there is nothing yet: what belongs here and the first step as a link (LIST-02). Without a link when the person may not write. The same component, as a table's Empty.", typeof(EmptyState))]
    private static IComponent EmptyExample()
    {
        // show
        return new El(Tag.Div,
            new EmptyState(Ic.Bookmark, "catalog.empty.title", "catalog.empty.text", "/base/catalog", "catalog.page.action"),
            new EmptyState(Ic.Search, "catalog.empty.none", "catalog.empty.none_text")).Class("stack");
        // end
    }

    // ---- Messages ----

    [Example("Messages", "Notices and badges", "A notice stays in the page, in four tones (a danger notice is announced at once). A badge is a small label with a state; its words are a text key or, for a word from data, a ready text (Badge.OfText).", typeof(Notice), typeof(Badge))]
    private static IComponent NoticeExample()
    {
        // show
        return new El(Tag.Div,
            Notice.Info("catalog.notice.info"),
            Notice.Ok("catalog.notice.ok"),
            Notice.Warn("catalog.notice.warn"),
            Notice.Danger("catalog.notice.danger"),
            new El(Tag.Div,
                Badge.Neutral("catalog.badge.open"), Badge.Ok("catalog.badge.done"), Badge.Gone("catalog.badge.late"),
                Badge.Danger("catalog.badge.failed"), Badge.Wait("catalog.badge.new"), Badge.Fail("catalog.badge.error"),
                Badge.OfText("VPN · NL", BadgeKind.Ok)).Class("cluster")).Class("stack");
        // end
    }

    [Example("Messages", "State of a page", "The state of a whole page in one wide line under its title: Notice.State with a bold sentence, a quiet addition and at most one button (a form, or a link button). On a phone it is a card with the button in full width.", typeof(Notice), Wide = true)]
    private static IComponent NoticeStateExample()
    {
        // show
        return new El(Tag.Div,
            Notice.State(NoticeKind.Ok, "catalog.state.ok", "catalog.state.ok_more"),
            Notice.State(NoticeKind.Danger, "catalog.state.bad", "catalog.state.bad_more", new Form("/base/catalog", new Button("catalog.state.retry", ButtonKind.Primary))),
            // words of the data are a Text (encoded); a long sentence wraps
            Notice.State(NoticeKind.Warn, new T("catalog.state.long"), new Text("backup.example.com has not answered since last night, the copies of the pictures, the documents and the database of every app are waiting on this machine until it does"),
                new LinkButton("/base/catalog", "catalog.state.look", ButtonKind.Quiet))).Class("stack");
        // end
    }

    [Example("Frame", "Search results and sources", "The search of the desk (SHELL-03, decision 398): a field (a GET form, so it works without script), the hits grouped by source, and the form that switches the sources of the person. The live panel of the desk fetches the same groups from the server.", typeof(SearchField), typeof(SearchResults), typeof(SearchSourceForm))]
    private static IComponent SearchExample()
    {
        // show
        var hits = new SearchGroup[]
        {
            new("apps", "catalog.search.apps", [new SearchHit("Calendar", "/base/catalog") { Image = "/icon.svg", Sub = "App" }]),
            new("settings", "catalog.search.settings", [new SearchHit("Calendar settings", "/base/catalog") { Icon = Ic.Sliders }, new SearchHit("Time zone", "/base/catalog") { Icon = Ic.Clock, Sub = "Account" }]),
        };
        return new El(Tag.Div,
            new SearchField("/base/catalog", "cal"),
            new SearchResults("cal", hits),
            new SearchSourceForm("/base/catalog", "cal", [new("apps", "catalog.search.apps", true), new("settings", "catalog.search.settings", true), new("contents", "catalog.search.contents", false)])).Class("stack");
        // end
    }

    [Example("Messages", "Notifications", "What the bell opens, the centre of the desk and the page of the notifications: the entries grouped by app (on a phone as joined cards), newest first, an unread one with a dot, a warning or a danger tinted, a link in the title, and two small forms per entry (mark as read, dismiss) that work without script. The toast is the short line of a new one, with a ring round its sign for the time left; it waits under the pointer and then fades (an error stays until it is closed).", typeof(NoticeList), typeof(NoticeToast), typeof(NoticeEntry))]
    private static IComponent NoticeListExample()
    {
        // show
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var entries = new NoticeEntry[]
        {
            new(3, "Todo", "One entry ticked off", "Well done.", "/", "ok", now.AddMinutes(-5), false),
            new(2, "Todo", "The backup is late", "It has not run since yesterday evening.", null, "warn", now.AddHours(-3), false),
            new(1, "Calendar", "The calendar could not be read", "", "https://calendar.example/status", "danger", now.AddDays(-1), true),
        };
        return new El(Tag.Div, new NoticeList(entries, "/base/catalog"), new El(Tag.Div, new NoticeToast(entries[0])).Class("toast-demo")).Class("stack");
        // end
    }

    [Example("Messages", "Notification buttons", "An app's own notification may carry up to two buttons (decision 949): each is a form of its own that posts to a page of the app with the session's token, in the list of the bell, the centre of the desk, the sheet of the phone and the toast. A card with buttons is not a link as a whole; its title is.", typeof(NoticeAction))]
    private static IComponent NoticeButtonsExample()
    {
        // show
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var ask = new NoticeEntry(7, "Remote", "Test Ann asks to use this computer", "For 30 minutes, to install an update.", "/base/catalog", "info", now.AddMinutes(-2), false,
            [new("Allow", "/base/catalog", true, Ic.Check), new("Refuse", "/base/catalog", false, Ic.X)]);
        return new El(Tag.Div, new NoticeList([ask], "/base/catalog") { Bulk = false }, new NoticeTray([], [], [ask]), new El(Tag.Div, new NoticeToast(ask)).Class("toast-demo")).Class("stack");
        // end
    }

    [Example("Messages", "Notification keys", "The panel over the clock of an app that turns on DeskFrame.NoticeKeys (decision 1048): no head; under the list one plate with \"Mark all read\", \"Clear all\" and \"All notifications\". With nothing unread the first key is off, with no notification both posting keys are off; the plate keeps its place and height. On a phone it stands at the foot and only the list scrolls.", typeof(NoticeList), typeof(DeskFrame))]
    private static IComponent NoticeKeysExample()
    {
        // show
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        NoticeEntry[] unread = [new(2, "Todo", "The backup is late", "It has not run since yesterday evening.", null, "warn", now.AddHours(-3), false)];
        NoticeEntry[] read = [unread[0] with { Read = true }];
        return new El(Tag.Div, new NoticeList(unread, "/base/catalog") { Keys = true }, new NoticeList(read, "/base/catalog") { Keys = true }, new NoticeList([], "/base/catalog") { Keys = true }).Class("stack");
        // end
    }

    [Example("Messages", "Open an app in the desk", "For a page of the desk's own server in a window of the desk (decision 1049): a plain click on such a link opens the app of its address as a window, as a click on its tile does. Outside the desk, with a modifier or for an address the desk has no tile for, it opens a new tab.", typeof(LinkButton), typeof(MenuItem))]
    private static IComponent InDeskExample()
    {
        // show
        return new El(Tag.Div,
            new LinkButton("https://calendar.example.com/month", "catalog.nav.open", ButtonKind.Tonal) { NewTab = true, InDesk = true },
            new Menu("bar.more", MenuItem.Link(null, "https://notes.example.com/", Ic.External, text: "notes.example.com") with { NewTab = true, InDesk = true })).Class("row");
        // end
    }

    [Example("Messages", "State tag", "The state of an entry in a list: a soft tag with an icon, so the colour is never the only sign. Five states with their icon (active, attention, blocked, hidden, waiting); the words and the icon can be replaced.", typeof(StateTag))]
    private static IComponent StateTagExample()
    {
        // show
        return new El(Tag.Div,
            new StateTag("ok"), new StateTag("warn"), new StateTag("blocked"), new StateTag("hidden"), new StateTag("waiting"),
            new StateTag("ok") { Icon = Ic.Key, TextKey = "catalog.badge.done" },
            // a badge has the icon of its kind by itself (decision 422), and Fixed gives a column of them one width
            new Badge("catalog.badge.done", BadgeKind.Ok) { Fixed = true }, new Badge("catalog.badge.late", BadgeKind.Gone) { Fixed = true },
            new Badge("catalog.badge.failed", BadgeKind.Danger) { Fixed = true }, new Badge("catalog.badge.open", BadgeKind.No) { Fixed = true }).Class("cluster");
        // end
    }

    [Example("Messages", "Hint", "The short line a page shows once after an action. It is a text key the previous request left in a cookie; the pipeline places it, a page does not. It may carry whole numbers for its text ({changed}, {kept}: checked as numbers when read, never words or data) and one link of the own server (Undo). Send any form of this page to see it at the bottom.", typeof(Hint), typeof(HintAction))]
    private static IComponent HintExample()
    {
        // show
        return new El(Tag.Div,
            new Form(Here, new Button("catalog.hint.try", ButtonKind.Tonal)),
            new Form(Catalogue.Here("hint=counts"), new Button("catalog.hint.try_counts", ButtonKind.Tonal))).Class("cluster");
        // a page answers a post with PageResult.Redirect("/base/catalog", "catalog.hint");
        // or with whole numbers for the text and one link of this server:
        // PageResult.Redirect("/list", "list.moved", [("changed", 12), ("kept", 3)], new HintAction("/list/undo", "list.undo"));
        // end
    }

    [Example("Messages", "Error card", "The card of an error page, here for 404, 429 and 500. The base writes it for every failure a browser sees; the status code stays.", typeof(ErrorCard), typeof(ErrorPages))]
    private static IComponent ErrorCardExample()
    {
        // show
        return new El(Tag.Div, new ErrorCard(404), new ErrorCard(429, retryAfter: 30), new ErrorCard(500) { Retry = true }).Class("cat-grid");
        // end
    }

    [Example("Messages", "Auth card", "The card of the door, public for an app's own pages a visitor sees without the shell (\"signed in, go on\", \"refused\"): the mark of the app, a title, one line, then what the page needs. The door's own pages use this very card. Take the mark from AppMark.Of(options).", typeof(AuthCard))]
    private static IComponent AuthCardExample()
    {
        // show
        return new AuthCard(Glyph.Alert, "catalog.auth.title", new T("catalog.auth.line"), null, 0, 0,
            new El(Tag.Div, new LinkButton("/", "catalog.auth.go", ButtonKind.Primary)).Class("state-actions"));
        // end
    }

    [Example("Messages", "Hub account question", "The two questions of a sign-in through the hub for a person the app does not know yet (/sign-in/join): connect with the account the browser proves, or \"do you have an account here?\". The door writes them; they are here to be looked at.", typeof(AuthCard))]
    private static IComponent HubQuestionExample()
    {
        // show
        return new El(Tag.Div,
            Door.HubAskCards.Question(Glyph.Alert, "JulOS", "anna", "anna", Guid.Empty, Here),
            Door.HubAskCards.Choice(Glyph.Alert, Door.HubAskCards.Have(Here), Here)).Class("cat-grid");
        // end
    }

    [Example("Messages", "Step card", "One step of a wizard: \"Step n of m\" on one line with what the step is called beside it and the bar under it (StepHeader), a title and the body (StepCard), and one end row that stays on one line at 375 px (StepEnd, the way back quiet at the left, the main action at the right). The first start of an app and the guided setup use this very card, so the numbers run on from step 1 to the last.", typeof(StepCard), typeof(StepHeader), typeof(StepEnd))]
    private static IComponent StepCardExample()
    {
        // show
        return new StepCard(new StepHeader(3, 7, "catalog.step.name"), "catalog.step.title", null,
            new Muted("catalog.step.line"),
            new StepEnd(new LinkButton("/", "common.back", ButtonKind.Quiet) { IconName = Ic.Left }, new LinkButton("/", "common.next", ButtonKind.Primary) { IconName = Ic.Right }));
        // end
    }

    [Example("Forms", "Time zone pick", "The time zone picker of the welcome step, and with script the zone of the browser chosen and named under it (\"Europe/Berlin detected. You can change it.\"). A zone the person chose stays. Without script it is the select with its hint.", typeof(ZonePick))]
    private static IComponent ZonePickExample()
    {
        // show
        return new ZonePick("zone", FormState.Empty, "Europe/Berlin");
        // end
    }

    [Example("Forms", "Time zone picker", "Every zone of the system, each once, grouped by part of the world, with flag, city, offset and the time there; search, arrow keys and Enter; under the field on a computer, a sheet from below on a phone. Form A has two lines a zone (see Time zone pick), form B (PartForms(Zone: PartForm.B), or Form), shown here, is compact. Without script it is a plain select with the same groups.", typeof(ZoneChoice))]
    private static IComponent ZoneChoiceExample()
    {
        // show
        return new ZoneChoice("zone2", "settings.zone", FormState.Empty, "device") { WithDevice = true, DeviceZone = "Europe/Berlin", Form = PartForm.B };
        // end
    }

    // ---- Dialogs ----

    [Example("Dialogs", "Dialog page", "A dialog is a page of its own address: head, body and foot. Delete stands bottom left, cancel and the main action bottom right; a button outside the form names it with FormId, and a secondary one may send the form to an address of its own (FormAction; the form's token travels with it). On a phone the foot is fixed (held here). With script an ordinary link to a page that calls AddDialog opens this card as a modal dialog over the page the person is on, and the form posts by fetch; typed, reloaded, in a new tab or without script it is a page (decisions 483 and 1090). Delete is a danger button set apart at the left of the one-row foot (decision 490). A dialog's form id is made unique by the host; prefer ids of your own.", typeof(DialogCard))]
    private static IComponent DialogExample()
    {
        // show
        const string id = "demo-dialog-form";
        return new DialogCard("catalog.dialog.title", "/base/catalog",
            [new Form(Here, new FormControl("title", "catalog.field.title", FormState.Empty, start: "Buy milk")) { Id = id }],
            [new LinkButton("/base/catalog", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }],
            [new LinkButton("/base/catalog", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("catalog.dialog.save_more", ButtonKind.Tonal) { FormId = id, FormAction = "/base/catalog?more=1", IconName = Ic.Plus }, new Button("common.save", ButtonKind.Primary) { FormId = id, IconName = Ic.Check }]);
        // end
    }

    [Example("Dialogs", "Confirm", "The question before something that cannot be undone. The button names the action, never just OK; the question may hold a word of the page itself, encoded. The caller names the icon (IconName): the bin for a delete, none for Switch off or Block (a danger button has none by default). A title and a question may name the thing: TitleValues, QuestionValues (\"Delete 3 entries for good?\", decision 485). A step that can be undone asks nothing: it goes to the bin and the toast has Undo.", typeof(Confirm))]
    private static IComponent ConfirmExample()
    {
        // show
        return new Confirm("catalog.confirm.off_title", "catalog.confirm.off_question", "name", "Groceries (weekly)", "catalog.confirm.off", "/base/catalog", "/base/catalog") { IconName = Ic.XCircle };
        // a delete names the bin: new Confirm(..., "common.delete", action, back) { IconName = Ic.Trash }
        // end
    }

    [Example("Dialogs", "Confirm dialog", "The question before a step that cannot be undone, when the question is made of components (a device name is a text of the page, a person's name is data): the title, the question, an optional Problem that the logic refused (shown on top in words), a cancel link and the button that posts to the action. TitleValues fill places of the title (\"Stop {name}?\"), so the title names the thing. Muted is the quiet line of help text it uses.", typeof(ConfirmDialog), typeof(Muted))]
    private static IComponent ConfirmDialogExample()
    {
        // show
        return new ConfirmDialog("catalog.confirm.named_title",
            [new Muted(new El(Tag.Strong, new Text("Groceries (weekly)"))), new Muted("catalog.confirm.off_question2")],
            "catalog.confirm.off", "/base/catalog", "/base/catalog", danger: true, icon: Ic.XCircle) { Id = "confirm-dialog-form", TitleValues = [("name", "Groceries")] };
        // end
    }

    [Example("Messages", "Problem notice", "What went wrong, in words, at the top of a form or a dialog: the text err.<code> of the error, else a general one; a lockout says how long to wait. Nothing at all when there is no error.", typeof(ProblemNotice))]
    private static IComponent ProblemNoticeExample()
    {
        // show
        return new El(Tag.Div,
            new ProblemNotice(new Error(ErrorKind.Unavailable, "ai_off", "The AI is off.")),
            new ProblemNotice(null)).Class("stack");
        // end
    }

    // ---- Icons and marks ----

    [Example("Icons and marks", "Icons", "One icon per name from the sprite, drawn in two sizes: the 24 px drawing and one for 18 px and less. Larger with the class l. Names are checked: an unknown one stops the start.", typeof(Icon), typeof(Ic), typeof(IconSprite), typeof(IconSet))]
    private static IComponent IconsExample()
    {
        // show
        return new IconGrid();
        // end
    }

    [Example("Icons and marks", "Mark of an app", "A drawn mark from the parts of a glyph, as the door and the shell show an app's icon.", typeof(Glyph))]
    private static IComponent GlyphExample()
    {
        // show
        return new El(Tag.Span, Glyph.Alert).Class("btile");
        // end
    }

    [Example("Icons and marks", "QR code and steps", "A QR code drawn on the server as one SVG (no script), and the marker of a setup in steps.", typeof(QrCode), typeof(Qr), typeof(Steps))]
    private static IComponent QrExample()
    {
        // show
        return new El(Tag.Div, new Steps(1, 2), new QrCode("https://example.com/", "catalog.qr.label")).Class("stack");
        // end
    }

    // ---- Parts with script (step 5): script only where a view is live or the browser lacks a control; every one works without it ----

    [Example("Parts with script", "Dropdown with search", "A real select that works without script. A choice may carry a second line (Sub), a quiet tag (Badge) and a group (Group, shown as a header; search matches label and second line). With script the base's own list takes the browser's place: a sheet on a phone, hanging at the button on a wide screen, a search field that filters as you type (Search), arrows, Enter, Escape and type-ahead. The select stays the value of the form and holds the same room.", typeof(FormSelect))]
    private static IComponent DropdownExample()
    {
        // show
        Choice[] months = [.. Enumerable.Range(1, 12).Select(n => new Choice(n.ToString(System.Globalization.CultureInfo.InvariantCulture), "catalog.month." + n))];
        // nothing said: from 8 real choices on the list has its search (40 names here), under it the browser's own list stays (7 days)
        Choice[] colours = [.. "Amber Azure Beige Black Blue Bronze Brown Coral Cream Crimson Cyan Gold Grau Green Grün Indigo Ivory Jade Khaki Lavender Lilac Lime Magenta Maroon Mint Navy Ochre Olive Orange Peach Pink Plum Purple Red Rose Ruby Salmon Silver Teal Violet".Split(' ').Select(static n => new Choice(n, "", Ic.Bookmark, Text: n))];
        Choice[] days = [.. "Monday Tuesday Wednesday Thursday Friday Saturday Sunday".Split(' ').Select(static n => new Choice(n, "", Text: n))];
        return new Form(Here,
            new FormSelect("colour", "catalog.entry.colour", FormState.Empty, colours, start: "Olive"),
            new FormSelect("day", "catalog.entry.repeat", FormState.Empty, days, start: "Friday"),
            new FormSelect("month", "catalog.dd.month", FormState.Empty, months, start: "6") { Search = true }.Hint("catalog.dd.hint"),
            new FormSelect("view", "catalog.dd.view", FormState.Empty, [new("list", "catalog.field.list_view"), new("grid", "catalog.field.grid_view")], start: "list") { Dropdown = true },
            // a second line (Sub), a quiet tag (Badge) and headers (Group, equal groups next to each other); without script it is the native select with optgroups and the label alone
            new FormSelect("plan", "catalog.dd.plan", FormState.Empty,
            [
                new("free", "", Text: "Free", Sub: "One person, 3 projects", Group: "Personal"),
                new("plus", "", Text: "Plus", Sub: "Unlimited projects", Badge: "Popular", Group: "Personal"),
                new("team", "", Text: "Team", Sub: "Shared space, roles", Group: "Work"),
                new("org", "", Text: "Organisation", Sub: "Single sign-on, audit log", Badge: "New", Group: "Work"),
            ], start: "plus") { Search = true },
            Button.Primary("common.save"));
        // end
    }

    [Example("Parts with script", "Part with its own address", "Writes a Part into the page with the page; one the person may not see writes nothing, one that fails an error line.", typeof(Deferred), typeof(Part), Id = "part-that-arrives-later")]
    private static IComponent DeferredExample()
    {
        // show
        return new Deferred("/base/catalog/numbers", 40);
        // a part is a class with [Part(route, permission)]
        // end
    }

    [Example("Parts with script", "Choosing rows", "A Table with Selection: without script every row has a check box in one form beside the table, and the actions are buttons under it. With script the boxes are hidden until Select is pressed, a bar shows the count and the same buttons, and Escape or Done ends it. A click anywhere on a row opens its link. The action is a normal form post.", typeof(TableSelection<>), typeof(BulkAction))]
    private static IComponent ChoosingExample()
    {
        // show
        Column<Row>[] columns =
        [
            new("catalog.table.name", static (ref Html h, Row r) => h.Text(r.Title)) { Link = static (ref Html h, Row r) => h.SetUrl(Attr.Href, "/items/", r.Id) },
            new("catalog.table.created", static (ref Html h, Row r) => h.Stamp(r.At)) { From = ColumnFrom.M },
        ];
        return new Table<Row>(Rows, columns, "catalog.empty.title")
        {
            LabelKey = "catalog.table.label",
            Selection = new TableSelection<Row>(Here, "id", static (ref Html h, Row r) => h.SetValue(Attr.Value, r.Id), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
        };
        // end
    }

    // ---- Building blocks ----

    [Example("Building blocks", "El, Text, T, Say and SayAt", "The frame of a page is a small tree of these. An El is an element with classes and attributes (an attribute is a static value: no style, no on handler can be made); Text is encoded; T is a text of the page by key; Say is such a text with words of the page itself in it, each encoded; SayAt also has a moment in it, written in the person's zone (the writer is not there yet when the frame is made).", typeof(El), typeof(Text), typeof(T), typeof(Say), typeof(SayAt))]
    private static IComponent BuildingExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.P, new T("catalog.t.sample")),
            new El(Tag.P, new Text("<b>Encoded</b> & safe")).Class("muted"),
            new El(Tag.P, new Say("catalog.say.sample", ("name", "<Ada>"), ("app", "Start App"))),
            new El(Tag.P, new SayAt("catalog.sayat.sample", "when", new DateTimeOffset(2026, 11, 30, 13, 5, 0, TimeSpan.Zero), ("name", "Ada")))).Class("stack");
        // end
    }

    [Example("Building blocks", "MonoText", "Fixed-width text inside a line, such as a code, an address or a key: a span with the class mono (the font of code, a little smaller). A string is literal text and is written encoded; a component can be given too. It takes no colour or size of its own.", typeof(MonoText), typeof(AddressText))]
    private static IComponent MonoExample()
    {
        // show
        return new El(Tag.P, new Text("Reference "), new MonoText("INV-2026-0042"), new Text(" was sent to "), new MonoText(new AddressText("files.home.example.com/inbox")), new Muted(new Text(" (office)")) { Inline = true }, new Text("."));
        // end
    }

    [Example("Building blocks", "Appearance card", "The settings every app has, as one card an app puts on its own settings page: light or dark, the person's own colour, the language and the time zone (a short list, or as this device). It posts to the base's own address and leads back to the page it stood on. Here it posts to the catalogue, so trying it saves nothing.", typeof(AppearanceCard))]
    private static IComponent AppearanceExample()
    {
        // show
        return new AppearanceCard(FormState.Empty, "auto", "system", "", "/base/catalog") { Action = "/base/catalog" };
        // end
    }

    [Example("Building blocks", "AI card", "The person's own switch for the AI through the hub, as one card an app puts on its own settings page: the switch, the limit of calls a day and how many of today are used. Without a hub it says the AI is not available and nothing else. Both states are shown; here the form posts to the catalogue, so trying it saves nothing.", typeof(AiCard))]
    private static IComponent AiCardExample()
    {
        // show
        return new El(Tag.Div,
            new AiCard(FormState.Empty, new AiState(true, true, 3, 20), "/base/catalog") { Action = "/base/catalog" },
            new AiCard(FormState.Empty, new AiState(false, false, 0, 20), "/base/catalog")).Class("stack");
        // end
    }
}

/// <summary>The counts of the catalogue's deferred example: made up, so the example needs no data. A part like any other: its own route, its permission, one component.</summary>
[Part("/base/catalog/numbers", Base.Service.Permissions.Session)]
internal sealed class CatalogueNumbersPart : Part
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override string? TitleKey => "catalog.title";

    public override IComponent Define() => new El(Tag.P, new Text("12 · 5 · 17"));      // short: the catalogue writes it into its page
}

/// <summary>Every icon of the sprite with its name, as the 24 px drawing and as the small one. A part of the catalogue, not of the kit.</summary>
internal sealed class IconGrid : IComponent
{
    public void Write(ref Html h)
    {
        var names = IconSprite.Names.Where(n => !n.EndsWith("-filled", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
        foreach (var small in new[] { false, true })
        {
            h.Open(Tag.H3); h.Class("cat-sub"u8); h.T(small ? "catalog.icons.small" : "catalog.icons.large"); h.Close(Tag.H3);
            h.Open(Tag.Div); h.Class("icon-grid"u8);
            foreach (var name in names)
            {
                h.Open(Tag.Div); h.Class("icon-cell"u8);
                if (small) Icon.WriteSmall(ref h, name, "s16"); else Icon.Write(ref h, name, "l");
                h.Open(Tag.Span); h.Text(name); h.Close(Tag.Span);
                h.Close(Tag.Div);
            }
            h.Close(Tag.Div);
        }
    }
}
