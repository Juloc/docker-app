using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the small parts that need no script (1.0 step 7a). The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c> of the method.</summary>
internal static partial class CatalogueExamples
{
    // ---- Lists ----

    [Example("Building blocks", "Row ends", "The two round keys of a row that is wider than its place (decision 1087): one at each end, only while more follows there. They stand right after the row (.swipe with its b-swipe) in a box .swipe-box; Swipe.js moves the row, the wheel of the mouse too. TabPanel and SeasonTabs have them by themselves; for columns side by side the row is .swipe.cols and --swipe-end-at says how high the keys stand. A phone has them too, smaller: a finger moves the row, and the keys show that there is more.", typeof(RowEnds))]
    private static IComponent RowEndsExample()
    {
        // show
        var areas = Enumerable.Range(1, 18).Select(n => new NavLink("/base/catalog", "", n == 1) { Text = "Area number " + n }).ToArray();
        return new El(Tag.Div, new Tabs("catalog.title", areas), new RowEnds()).Class("swipe-box");
        // end
    }

    [Example("Lists", "Chips", "A row of filter chips (a chip may carry a tone: ok, warn or danger; a row may wrap on a phone with Wrap instead of swiping). Each chip is a link, so the choice lives in the address and works without script. One choice links each chip to its own value; several choices link each chip to the state with itself switched.", typeof(Chips), typeof(Chip))]
    private static IComponent ChipsExample()
    {
        // show
        string[] chosen = ["pdf", "csv"];
        return new El(Tag.Div,
            new Chips("catalog.p7a.chips.label",
                new Chip(Chips.Pick("/base/catalog", "kind", null), null, On: false, Text: "All"),
                new Chip(Chips.Pick("/base/catalog", "kind", "invoice"), null, On: true, Text: "Invoices"),
                new Chip(Chips.Pick("/base/catalog", "kind", "receipt"), null, Text: "Receipts", IconName: Ic.Bookmark),
                new Chip(Chips.Pick("/base/catalog", "kind", "open"), null, Text: "Receipts of the last financial year that still wait for a booking by the office")),
            new Chips("catalog.p7a.chips.label",
                new Chip(Chips.Toggle("/base/catalog", "type", chosen, "pdf"), null, On: true, Text: "PDF"),
                new Chip(Chips.Toggle("/base/catalog", "type", chosen, "csv"), null, On: true, Text: "CSV"),
                new Chip(Chips.Toggle("/base/catalog", "type", chosen, "xml"), null, Text: "XML"),
                new Chip("/base/catalog", null, Text: "+ Model", Add: true)),
            new Chips("catalog.p7a.chips.label",
                new Chip("/base/catalog", null, Text: "Torrent · no VPN tunnel", IconName: Ic.Alert, Tone: "warn"),
                new Chip("/base/catalog", null, Text: "Usenet · connected", IconName: Ic.Check, Tone: "ok"),
                new Chip("/base/catalog", null, Text: "Download client unreachable", IconName: Ic.XCircle, Tone: "danger")) { Wrap = true }).Class("stack");
        // end
    }

    [Example("Lists", "Toggle chip", "One chip that is a choice on or off (\"show the family\"): a link to the page's own address with this one choice switched and every other value kept (a search, another chip), so each press flips only its own name. Make it with ToggleChip.For(page, name, labelKey) from the request; it needs no form and works without script. On is drawn with the class on and said to a screen reader in words, not with aria-pressed.", typeof(ToggleChip))]
    private static IComponent ToggleChipExample()
    {
        // show
        return new El(Tag.Div,
            new ToggleChip("/base/catalog?q=tea&family=1", "catalog.toggle_chip.family", on: false) { IconName = Ic.User },
            new ToggleChip("/base/catalog?q=tea", "catalog.toggle_chip.family", on: true) { IconName = Ic.User }).Class("cluster");
        // end
    }

    [Example("Lists", "Timeline", "Day headings and cards on a line, each with a round node that tells the state. An entry may have a title or a line of several texts, a title that is a link, link buttons and a part that folds open (details, no script).", typeof(Timeline), typeof(TimelineEntry), typeof(TimelineAction))]
    private static IComponent TimelineExample()
    {
        // show
        TimelineEntry[] entries =
        [
            new("Today", "ok", "Backup finished", Time: "02:10", Meta: "3 files, 48 MB"),
            new("Today", "warn", "Certificate runs out soon", Time: "01:00", Meta: "14 days left", Body: "It renews by itself a week before."),
            new(null, "ok", null) { At = new DateTimeOffset(2026, 11, 29, 8, 15, 0, TimeSpan.Zero), TitleKey = "catalog.p7a.timeline.at", TitleValues = [("host", "a.example.com")], Meta = "Its own moment, in your zone" },
            new(null, "ok", null)
            {
                At = new DateTimeOffset(2026, 11, 28, 9, 30, 0, TimeSpan.Zero),
                TitleParts = [Words.Key("catalog.p7a.timeline.dns.a", ("name", "www")), Words.Key("catalog.p7a.timeline.dns.b", ("name", "old")), Words.Count("catalog.p7a.timeline.changes", 3)],
                MetaParts = [Words.Data("maria@example.com"), Words.Key("catalog.p7a.timeline.kind.dns"), Words.Key("catalog.p7a.timeline.result.ok")],
            },
            new("Yesterday", "danger", "Sync failed", Time: "23:40", Meta: "The server did not answer")
            {
                Href = "/base/catalog",
                Actions = [new TimelineAction("/base/catalog", "catalog.p7a.timeline.open"), new TimelineAction("/base/catalog", "catalog.p7a.timeline.retry", Ic.Refresh)],
                Detail = new Text("Tried 3 times; the last answer was a timeout after 30 seconds."),
            },
        ];
        return new Timeline("catalog.p7a.timeline.label", entries);
        // end
    }

    [Example("Lists", "Toolbar", "The bar above a list: a search field, filter buttons, a menu and the active filters as chips that can be taken off (a chip says plain data, or a text of the page with values: TextKey and Values). It is a form that only asks (method get), so what is typed lands in the address; the buttons and chips are links.", typeof(Toolbar), typeof(ToolbarFilter), typeof(ToolbarChip))]
    private static IComponent ToolbarExample()
    {
        // show
        return new Toolbar("catalog.p7a.toolbar.label", "/base/catalog")
        {
            SearchPlaceholderKey = "catalog.p7a.toolbar.search",
            SearchValue = "invoice",
            Keep = [("sort", "new")],
            Filters = [new ToolbarFilter("/base/catalog", "catalog.p7a.toolbar.status", Ic.Sliders, Count: 2)],
            Chips = [new ToolbarChip("Paid", "/base/catalog"), new ToolbarChip("", "/base/catalog", "catalog.p7a.toolbar.from", [("date", "1 Nov 2026")])],
            Menu = new Menu("catalog.p7a.toolbar.more", MenuItem.Link("catalog.p7a.menu.sort_new", Here, current: true), MenuItem.Link("catalog.p7a.menu.sort_old", Here)),
        };
        // end
    }

    [Example("Lists", "Filter bar", "The bar above a list with real filters beside the search: a choice, a range of two dates, a yes or no, several choices. A GET form, so every filter lives in the address and works without script (only then is there an Apply button); the x of an active filter is a link without it. A field says its symbol and the chosen names, or its own name. The row is one line: the filters that do not fit the bar's width stand behind Filter in a sheet, and under 640 px all of them do, with round keys.", typeof(FilterBar), typeof(FilterItem), typeof(FilterKind), typeof(DateRange))]
    private static IComponent FilterBarExample()
    {
        // show
        return new FilterBar("catalog.p7a.toolbar.label", "/base/catalog", [
            FilterItem.Select("state", "catalog.filterbar.state", [new("all", "catalog.filterbar.all"), new("open", "catalog.filterbar.open")], "open", "all"),
            FilterItem.Range("from", "to", "catalog.filterbar.due", "2026-12-01", "2027-01-15"),
            FilterItem.Multi("person", "catalog.filterbar.person", [new("mia", "", Text: "Mia"), new("ben", "", Text: "Ben"), new("lea", "", Text: "Lea"), new("tom", "", Text: "Tom"), new("ida", "", Text: "Ida")], ["mia", "ben", "lea", "tom", "ida"]),
            FilterItem.Toggle("due", "catalog.filterbar.only_due", false),
        ])
        {
            SearchPlaceholderKey = "catalog.p7a.toolbar.search",
            Keep = [("sort", "new")],
        };
        // end
    }

    [Example("Lists", "Folding card", "A card whose head opens its body. It is the browser's own details element: it opens by mouse, touch and keyboard with no script, and a screen reader hears it as expanded or collapsed. Actions in the head work without opening it, and Values (figures of the whole card, such as a sum per currency) stay in the head when it is folded. Later = a part's address brings the body when the card is opened; Flush lets a table lie on the card. Quiet = true is no card: a few fields folded away behind one small accent line.", typeof(FoldCard))]
    private static IComponent FoldCardExample()
    {
        // show
        return new El(Tag.Div,
            new FoldCard("catalog.p7a.fold.title", new El(Tag.P, new T("catalog.p7a.fold.text")).Class("muted"))
            {
                SubKey = "catalog.p7a.fold.sub",
                Lead = new Ring(3, 4),
                Values = new Text("1,240.50 EUR · 80.00 USD"),
                Actions = [new LinkButton("/base/catalog", "catalog.p7a.fold.action", ButtonKind.Quiet) { IconName = Ic.Right }],
            },
            new FoldCard("catalog.p7a.fold.title", new El(Tag.P, new T("catalog.p7a.fold.text")).Class("muted")) { Open = true },
            new FoldCard("catalog.p7a.fold.later") { Later = (CatalogueFoldPart.Path, "/base/catalog", "catalog.p7a.fold.action") },
            new FoldCard("catalog.window.to", new FormControl("catalog-fold-to", "catalog.window.to", FormState.Empty)) { Quiet = true }).Class("stack");
        // end
    }

    [Example("Lists", "Text steps and flow steps", "Text steps number the sentences of an instruction. Flow steps say where a flow stands: done steps carry a check (and link back), the current one is marked, the rest wait.", typeof(TextSteps), typeof(FlowSteps), typeof(FlowStep))]
    private static IComponent StepsExample()
    {
        // show
        return new El(Tag.Div,
            new FlowSteps("catalog.p7a.flow.label", "check",
                new FlowStep("upload", "catalog.p7a.flow.upload", "/base/catalog"),
                new FlowStep("check", "catalog.p7a.flow.check"),
                new FlowStep("import", "catalog.p7a.flow.import"),
                new FlowStep("done", "catalog.p7a.flow.done")),
            new TextSteps(new T("catalog.p7a.step.one"), new T("catalog.p7a.step.two"), new T("catalog.p7a.step.three"))).Class("stack");
        // end
    }

    // ---- Actions ----

    [Example("Actions", "Period stepper", "A period you step through, with the kind (month, quarter, year) chosen in a small menu on its name. The state is the address: every arrow and kind is a link, and the page reads it back with Period.FromQuery. A period after Max is not offered.", typeof(PeriodStepper), typeof(Period), typeof(PeriodKind))]
    private static IComponent PeriodStepperExample()
    {
        // show
        var period = Period.FromQuery("month", "2026-11-15", today: new DateOnly(2026, 11, 30));
        return new PeriodStepper("/base/catalog", period) { Max = new DateOnly(2026, 11, 30), Keep = [("q", "invoice")] };
        // end
    }

    [Example("Calendar", "Month grid", "The month as a table: weeks in rows, seven days across, today marked, the days of the neighbouring months quiet. A day with entries shows a few chips (in a category colour when the chip has one) and \"+n\" and leads to its place in a list; an empty day leads to \"new entry\" when the page gives one. The month is chosen with the period stepper above it. On a phone the chips stay, tiny. No script.", typeof(MonthGrid), typeof(MonthDay), typeof(MonthChip))]
    private static IComponent MonthGridExample()
    {
        // show
        var month = Period.Of(PeriodKind.Month, new DateOnly(2026, 11, 1));
        var days = new Dictionary<DateOnly, MonthDay>
        {
            [new(2026, 11, 4)] = new(1, [new("Dentist", Cat: 0)], "/base/catalog"),
            [new(2026, 11, 12)] = new(3, [new("Team lunch", Cat: 3), new("Pick up the parcel", Muted: true, Cat: 7), new("Call back", Cat: 5)], "/base/catalog"),
            [new(2026, 11, 26)] = new(2, [new("Training", Cat: 2), new("Birthday")], "/base/catalog"),
        };
        return new El(Tag.Div,
            new PeriodStepper("/base/catalog", month) { Kinds = [PeriodKind.Month] },
            new Card(null, new MonthGrid("catalog.month.label", month, new DateOnly(2026, 11, 18), days) { Add = static day => "/base/catalog?add=" + day.ToString("yyyy-MM-dd") })).Class("stack");
        // end
    }

    [Example("Actions", "Menu", "A small menu at a button. It is the browser's own details element, so the button opens and closes it with no script; entries are links, buttons that post, lines and headings. Script only closes it on a press outside.", typeof(Menu), typeof(MenuItem), typeof(MenuKind))]
    private static IComponent MenuExample()
    {
        // show
        return new Menu("catalog.p7a.menu.label",
            MenuItem.Heading("catalog.p7a.menu.actions"),
            MenuItem.Link("catalog.p7a.menu.rename", "/base/catalog", Ic.Edit),
            MenuItem.Link("catalog.p7a.menu.share", "/base/catalog", Ic.Copy),
            MenuItem.Separator(),
            MenuItem.Post("catalog.p7a.menu.delete", Here, Ic.Trash, danger: true)) { AlignStart = true };
        // end
    }

    [Example("Actions", "Split button", "The main action and a small arrow with the alternatives, which stand above it in the shape of the whole button. An alternative is a link or a submit button that says which one was pressed.", typeof(SplitButton), typeof(SplitChoice))]
    private static IComponent SplitButtonExample()
    {
        // show
        return new Form(Here, new SplitButton(
            new SplitChoice("catalog.p7a.split.save_apply", Name: "do", Value: "apply", IconName: Ic.Check),
            new SplitChoice("catalog.p7a.split.save", Name: "do", Value: "save", IconName: Ic.Check),
            new SplitChoice("catalog.p7a.split.discard", Href: "/base/catalog", IconName: Ic.Trash, Danger: true))) { Layout = "" };
        // end
    }

    [Example("Actions", "Post button", "A form of one button for one item of a list (take back, resume, forget): the session's token, optional hidden values, and for a step that cannot be undone the address of the page that asks first (the button is then a link to it). In a list or a table call the static Write: it makes no object and no string per item. A table's row cell uses RowAction.Post, the same form in the look of the row.", typeof(PostButton))]
    private static IComponent PostButtonExample()
    {
        // show
        return new El(Tag.Div,
            new PostButton(Here, "catalog.postbutton.resume") { IconName = Ic.Refresh, Fields = [("id", "42"), ("next", "/base/catalog")] },
            new PostButton(Here, "catalog.postbutton.take_back") { Name = "do", Value = "take-back" },
            new PostButton(Here, "catalog.postbutton.forget") { Kind = ButtonKind.QuietDanger, IconName = Ic.Trash, ConfirmHref = "/base/catalog" }).Class("cluster");
        // end
    }

    [Example("Actions", "Tick button", "A round button that ticks a row off in one tap. It is a small post form: it posts the state it asks for (done true or false), and the page that answers changes the row and goes back. LabelValues put the row's title into the label (\"Tick off Clean the bathroom\"), DoneAction gives a done row an address of its own (a remove), and the static Write puts it into a list without an object per row.", typeof(TickButton))]
    private static IComponent TickButtonExample()
    {
        // show
        return new El(Tag.Div,
            new TickButton(Here, done: false, "catalog.p7a.tick.label"),
            new TickButton(Here, done: false, "catalog.p7a.tick.named") { LabelValues = [("title", "Clean the bathroom")] },
            new TickButton(Here, done: true, "catalog.p7a.tick.undo") { DoneAction = Here, LabelValues = [("title", "Clean the bathroom")] },
            new TickRowsDemo()).Class("cluster");
        // end
    }

    [Example("Parts with script", "Post and swap", "A form that posts in the background and swaps named parts of the page in place (decision 731). Name the parts with SwapParts on a Form or a TickButton and mark them with SwapPart (a name in data-swap that the server writes, the same on every load). With script a submit posts the same body (the form token stays in it), follows the redirect, replaces each part the answer and the page both carry, keeps the scroll place and the focus, shows the toast the answer carries (its Undo swaps too), takes over the menu's counts and says the toast in a polite live region. On a fault it sends the form the plain way, or opens the page the post led to; it never posts twice. Without script it is a plain form that posts and leads back (PAGE-01). Press the button: the count changes, the page does not reload.", typeof(Swap), typeof(SwapPart))]
    private static IComponent SwapExample()
    {
        // show
        string[] parts = ["catalog-clock"];
        return new El(Tag.Div,
            new SwapPart("catalog-clock", new ClockDemo()),
            new Form(Catalogue.Here("hint=counts"), new Button("catalog.swap.refresh", ButtonKind.Tonal)) { SwapParts = parts, Layout = "" },
            new TickButton(Here, done: false, "catalog.swap.tick") { SwapParts = parts }).Class("stack");
        // end
    }

    [Example("Dialogs", "Bottom sheet", "A sheet over its page that a link opens by the address (decision 732). The link is a plain a href=\"#id\" (BottomSheet.Opener(id), or an AddBar): the sheet shows by :target, the scrim is a link back to #, the page behind is locked. On a phone the card rises from the bottom edge over the pill, with room for the safe area; from 600 px it is a centred card like a dialog. Works without script; with script Escape closes it, the focus goes into it and back to the link, the scroll place stays, and a Swap form inside it closes it after a good post. Put the sheet outside the parts a form swaps.", typeof(BottomSheet))]
    private static IComponent BottomSheetExample()
    {
        // show
        return new El(Tag.Div,
            new LinkButton(BottomSheet.Opener("catalog-sheet"), "catalog.sheet.open", ButtonKind.Tonal),
            new BottomSheet("catalog-sheet", "catalog.sheet.title",
                new Form(Here, new Button("catalog.sheet.send", ButtonKind.Primary)) { Layout = "" })).Class("stack");
        // end
    }

    [Example("Dialogs", "Floating window", "A window that floats over the pages of an app without blocking them (decision 930): not modal, no scrim. The app registers one IFloatWindow; while it answers a window, the server writes it on every page: a plate at the bottom right, the whole content area, or a bar above the action pill; a phone shows it as the whole screen. The state is a plain post to /window, so it works without script; with script it changes in place, Escape shrinks it, and the named form is saved a few seconds after typing stops and when the page is left. Here the three states stand in the flow.", typeof(FloatWindowView), typeof(FloatWindow), typeof(WindowAction), Wide = true)]
    private static IComponent FloatingWindowExample()
    {
        // show
        FloatWindow Reply(string key) => new()
        {
            Key = key, TitleKey = "catalog.window.title", BarTitle = "Lena Muster", Subtitle = "Re: Lunch on Thursday", FormId = "catalog-compose",
            Body = new El(Tag.Div,
                new FormControl(key + "_to", "catalog.window.to", FormState.Empty, start: "lena@example.com"),
                new FormControl(key + "_subject", "catalog.window.subject", FormState.Empty, start: "Re: Lunch on Thursday"),
                new FormControl(key + "_text", "catalog.window.text", FormState.Empty, ControlKind.Multiline, start: "Thursday at noon suits me. See you there.").First(),
                FilePick.Field(key + "_files", "catalog.window.file", [new HeldFile("1", "Agenda.pdf", 86_016)], bare: true)).Class("stack"),
            CloseHref = "/base/catalog",
            Actions = [new("catalog.sheet.send", Ic.Send, WindowActionKind.Main) { Href = "#" }, new("catalog.window.file", Ic.Paperclip) { PickField = key + "_files" }, new("catalog.window.discard", Ic.Trash, WindowActionKind.Quiet) { Href = "#" }],
        };
        return new El(Tag.Div,
            new FloatWindowView(Reply("catalog-open"), FloatState.Open) { Inline = true, Next = "/base/catalog" },
            new FloatWindowView(Reply("catalog-full"), FloatState.Full) { Inline = true, Next = "/base/catalog" },
            new FloatWindowView(Reply("catalog-small"), FloatState.Small) { Inline = true, Next = "/base/catalog" }).Class("stack");
        // end
    }

    [Example("Actions", "Add bar", "One wide link with a round plus and a label that opens a BottomSheet (Todo's add bar): fixed above the floating pill on a phone with room kept under the page for it, a plain bar in the page on a wide window. It writes only the link, so write the BottomSheet of the same id beside it. Here it stands in the flow so the catalogue stays readable.", typeof(AddBar))]
    private static IComponent AddBarExample()
    {
        // show
        return new El(Tag.Div,
            new AddBar("catalog-add", "catalog.addbar.label"),
            new BottomSheet("catalog-add", "catalog.addbar.label",
                new Form(Here, new Button("catalog.sheet.send", ButtonKind.Primary)) { Layout = "" })).Class("stack");
        // end
    }

    // ---- Forms ----

    [Example("Lists", "Span chooser", "A span counted back from now (24 h, 7 d, 30 d, 90 d, 1 y, all) as links in the address, beside the period stepper which steps through calendar periods. A page may offer a subset (Spans) and the calendar day of the person's zone (Today). BackSpans reads the address back, also against the subset, and says where the span starts.", typeof(SpanChooser), typeof(BackSpans))]
    private static IComponent SpanChooserExample()
    {
        // show
        BackSpan[] offered = [BackSpan.Today, BackSpan.Week, BackSpan.Month, BackSpan.Quarter];
        return new El(Tag.Div,
            new SpanChooser("/base/catalog", BackSpans.FromQuery(null, BackSpan.Month)),
            new SpanChooser("/base/catalog", BackSpans.FromQuery("today", BackSpan.Week, offered)) { Spans = offered }).Class("stack");
        // end
    }

    [Example("Forms", "Check list", "Several rows with a check box each, by one name, inside a form with other fields (the table's selection is for a table; chips are links in the address, not form fields). The post carries every ticked value (FormData.GetAll); after a failed post the boxes show what was ticked and the error stands under the list.", typeof(CheckList), typeof(CheckRow))]
    private static IComponent CheckListExample()
    {
        // show
        var failed = FormState.Failed(new Dictionary<string, string> { ["_form"] = "days", ["days"] = "" }, new Dictionary<string, string> { ["days"] = "required" }, focus: false);
        return new Form(Here, new CheckList("days", "catalog.p7a.checks.label", failed, [new("mon", "catalog.p7a.checks.mon", true), new("tue", "catalog.p7a.checks.tue"), new("wed", "catalog.p7a.checks.wed")]),
            new Button("catalog.hint.try", ButtonKind.Tonal)) { Id = "days" };
        // end
    }

    [Example("Forms", "Range with two ends", "A range from and to: a set-in track with the chosen span in the accent colour and two knobs, and under it two number fields (From, To) that post under their own names. Without script the two fields work alone; with script the knobs and the fields follow each other (arrow keys on a knob), from never goes above to. FormRange.Read gives the posted ends kept inside the range and swapped when crossed.", typeof(FormRange))]
    private static IComponent FormRangeExample()
    {
        // show
        var state = FormState.Empty;
        return new Form(Here,
            new FormRange("year_from", "year_to", "catalog.range.year", state, 1950, 2026, 1990, 2010),
            new FormRange("rating_from", "rating_to", "catalog.range.rating", state, 0, 10, 0, 10) { HintKey = "catalog.range.hint" },
            Button.Primary("common.save"));
        // end
    }

    [Example("Forms", "Choice tiles in error", "The same tiles after a failed post: the error stands under them in words with a mark, like every other control's (FORM-02).", typeof(ChoiceTiles))]
    private static IComponent ChoiceTilesErrorExample()
    {
        // show
        var failed = FormState.Failed(new Dictionary<string, string> { ["backup"] = "" }, new Dictionary<string, string> { ["backup"] = "required" }, focus: false);
        return new ChoiceTiles("backup", "catalog.p7a.tiles.label", failed,
            [
                new Tile("daily", "catalog.p7a.tiles.daily", "catalog.p7a.tiles.daily_line"),
                new Tile("weekly", "catalog.p7a.tiles.weekly", "catalog.p7a.tiles.weekly_line"),
            ]);
        // end
    }

    [Example("Forms", "Check list with colours and sparks", "Rich rows with an icon in a category colour and a small line at the end, to choose what an import brings; the second line says in words what the line shows.", typeof(CheckList), typeof(CheckRow))]
    private static IComponent CheckListSparkExample()
    {
        // show
        return new Form(Here, new CheckList("kinds", "catalog.kinds.label", FormState.Empty,
            [
                new("weight", "catalog.kinds.weight", true, Sub: "212", Icon: Ic.Activity) { Cat = 1, Spark = [84, 83.5, 83, 83.4, 82.4] },
                new("sleep", "catalog.kinds.sleep", true, Sub: "640", Icon: Ic.Moon) { Cat = 6, Spark = [6.5, 7.2, 6.1, 7.8, 7.0] },
                new("water", "catalog.kinds.water", false, Sub: "3", Icon: Ic.Refresh) { Cat = 0, Spark = [1, 1.2, 0.8, 1.5] },
            ]), Button.Primary("common.save"));
        // end
    }

    [Example("Forms", "Two forms on a page", "A page of several forms: each Form has an Id and posts it (hidden _form). After a failed post of the second form the first keeps its own values, and the error stands in the form that was sent.", typeof(Form))]
    private static IComponent TwoFormsExample()
    {
        // show
        var failed = FormState.Failed(new Dictionary<string, string> { ["_form"] = "second", ["amount"] = "500" }, new Dictionary<string, string> { ["amount"] = "out_of_range" }, focus: false);
        return new El(Tag.Div,
            new Form(Here, new FormControl("title", "catalog.field.title", failed, start: "Kept as it was"), Button.Primary("common.save")) { Id = "first" },
            new Form(Here, new FormControl("amount", "catalog.field.amount", failed, ControlKind.Number).Range("0", "100"), Button.Primary("common.save")) { Id = "second" }).Class("stack");
        // end
    }

    [Example("Forms", "Head field", "A value in the head that is its own field, at rest and with a wrong entry; Note holds its hint and error.", typeof(HeadField))]
    private static IComponent HeadFieldExample()
    {
        // show
        var failed = FormState.Failed(new Dictionary<string, string> { ["_form"] = "head", ["total"] = "12,5x" }, new Dictionary<string, string> { ["total"] = "invalid" }, focus: false);
        var f = new HeadField("total", "catalog.field.amount", failed) { FormId = "head", Suffix = "€" };
        var rest = new HeadField("sum", "catalog.field.amount", FormState.Empty, "12,50") { FormId = "head", Suffix = "€" };
        return new El(Tag.Div, new Form(Here) { Id = "head" }, new RowList(new ListRow(null, new T("catalog.hf.title"), null, rest.Input)), new RowList(new ListRow(null, new T("catalog.hf.title"), null, f.Input)), f.Note).Class("stack");
        // end
    }

    [Example("Building blocks", "Money", "An amount the app has formatted: tabular figures, never wrapped; In is the income colour, Zero is quiet. Sub is a line under it, at its end.", typeof(Money), typeof(MoneyTone))]
    private static IComponent MoneyExample()
    {
        // show
        return new El(Tag.Div, new Money("+2.410,00 €", MoneyTone.In), new Money("-9,99 €", MoneyTone.Out), new Money("0,00 €", MoneyTone.Zero),
            new Money("-640,00 €") { Sub = new T("catalog.money.sub") }).Class("stack");
        // end
    }

    [Example("Building blocks", "Badge with a text", "A badge or a category badge with a ready text of the page (a guessed category is italic), and a quiet mark for a side column.", typeof(Badge), typeof(QuietMark))]
    private static IComponent BadgeTextExample()
    {
        // show
        string[] items = ["Groceries", "Fuel"];
        Column<string>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, string s) => Badge.CategoryText(ref h, s, 3, guess: s == "Fuel")),
            new("catalog.p7d.table.target", static (ref Html h, string s) => new QuietMark("Contract 4711 of the energy supplier " + s).Write(ref h)),
        ];
        return new Table<string>(items, columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label" };
        // end
    }

    [Example("Building blocks", "Language flags", "The languages of something as small flags in a row (16 px): a flag alone says the sound is in that language, a flag with a small CC mark says there are subtitles only (LanguageFlag(language, Audio)). The app passes the language (ISO 639-1: de, en, ja ...); the country is chosen by the part: en is the United Kingdom, or the United States, Canada, Australia, New Zealand, Ireland and India when Region says so; pt is Portugal or Brazil, es Spain or Mexico, zh China, Taiwan or Hong Kong by region. A language without a country in the part stands as its quiet upper-case code. A screen reader hears \"German (audio)\" or \"English (subtitles)\" (texts langname.xx, langflags.audio, langflags.subtitles); the flags are decoration. Here: German sound with English subtitles, Japanese sound, American English and an unknown code.", typeof(LanguageFlags), typeof(LanguageFlag))]
    private static IComponent LanguageFlagsExample()
    {
        // show
        return new El(Tag.Div,
            new LanguageFlags(new LanguageFlag("de"), new LanguageFlag("en", Audio: false)),
            new LanguageFlags(new LanguageFlag("ja")),
            new LanguageFlags(new LanguageFlag("en")) { Region = "us" },
            new LanguageFlags(new LanguageFlag("xx"), new LanguageFlag("pt", Audio: false)) { Region = "br", Width = 24 },
            new LanguageFlags(new LanguageFlag("de"), new LanguageFlag("ta"), new LanguageFlag("en", Audio: false)) { Names = true }).Class("cluster");
        // end
    }

    [Example("Building blocks", "Flag", "The flag of a country from an ISO 3166-1 alpha-2 code in any case: a small image of the base's own SVG files (no flag emoji, so it also shows on Windows) with width and height set, lazy loading, a rounded corner and a hairline edge so a white flag shows on white. The alt is the name of the country in the page language when the system has names, else the code (Label gives the app's own name). An unknown code stands as quiet text, an empty one writes nothing.", typeof(Flag))]
    private static IComponent FlagExample()
    {
        // show
        return new El(Tag.Div, new Flag("de"), new Flag("FR"), new Flag("jp"), new Flag("us") { Width = 32 }, new Flag("BR") { Label = "Brazil" }, new Flag("gb"), new Flag("zz")).Class("cluster");
        // end
    }

    [Example("Building blocks", "Day balance", "The balance at the end of a day: quiet when it is only expected (the app puts the word in the text), with a warning icon and its words when something is wrong.", typeof(DayEndAmount))]
    private static IComponent DayEndAmountExample()
    {
        // show
        return new El(Tag.Div, new DayEndAmount("1.204,50 €", MoneyTone.Plain), new DayEndAmount("expected 310,00 €", MoneyTone.Plain, expected: true),
            new DayEndAmount("-85,20 €", MoneyTone.Out, alertText: "The account is overdrawn")).Class("stack");
        // end
    }

    [Example("Building blocks", "Widget grid", "The widgets of a start page: one column on a phone, two from 900 px; Span 2 spans both; a widget that writes nothing takes no room.", typeof(WidgetGrid))]
    private static IComponent WidgetGridExample()
    {
        // show
        return new WidgetGrid(
            (1, new Card("catalog.nav.open", new El(Tag.P, new Text("One column.")))),
            (1, new Card("catalog.nav.done", new El(Tag.P, new Text("The other.")))),
            (1, new El(Tag.Span)),
            (2, new Card("catalog.nav.all", new El(Tag.P, new Text("Both columns.")))));
        // end
    }

    [Example("Building blocks", "More link", "A quiet small link with a trailing icon under a widget: the way on to the whole list.", typeof(MoreLink))]
    private static IComponent MoreLinkExample()
    {
        // show
        return new MoreLink("/base/catalog", "catalog.nav.all");
        // end
    }

    [Example("Building blocks", "Arrow link", "An inline underlined link with an arrow inside a sentence.", typeof(ArrowLink))]
    private static IComponent ArrowLinkExample()
    {
        // show
        return new El(Tag.P, new Text("Spent less than planned, "), new ArrowLink("/base/catalog", new T("catalog.nav.all")));
        // end
    }

    [Example("Building blocks", "Day lead", "A short day label at the start of a row with a fixed least width, so the texts after it line up.", typeof(DayLead))]
    private static IComponent DayLeadExample()
    {
        // show
        var today = new DateOnly(2026, 1, 5);
        return new RowList(
            new ListRow(new DayLead(today, today), new T("catalog.nav.open"), null),
            new ListRow(new DayLead(today.AddDays(-9), today), new T("catalog.nav.done"), null));
        // end
    }

    [Example("Building blocks", "Lessons of a day", "A day of lessons: the time as the lead, ListRow.State for the running lesson (Now, soft accent ground), a finished one (Past) and a cancelled one (Off, title struck through), always with a tag as well, and a CoverThumb at the end; under it the next test with a CountTile as the lead and the things to learn from, a CoverThumb stack as a lead.", typeof(CoverThumb), typeof(CountTile), typeof(RowState))]
    private static IComponent LessonsExample()
    {
        // show
        const string one = "/base/catalog/sample/doc-1.svg", two = "/base/catalog/sample/doc-2.svg", three = "/base/catalog/sample/doc-3.svg";
        IComponent Time(string at) => new El(Tag.B, new Text(at));
        return new El(Tag.Div,
            new RowList(
                new ListRow(Time("08:00"), new T("catalog.lessons.german"), new T("catalog.lessons.room"), new CoverThumb(one)) { Href = Here, State = RowState.Past },
                new ListRow(Time("09:45"), new T("catalog.lessons.math"), new T("catalog.lessons.room"), Badge.Info("catalog.lessons.now"), new CoverThumb(two)) { Href = Here, State = RowState.Now },
                new ListRow(Time("11:30"), new T("catalog.lessons.music"), new T("catalog.lessons.cancelled"), Badge.Gone("catalog.lessons.cancelled"), new CoverThumb(three)) { Href = Here, State = RowState.Off },
                new ListRow(Time("12:15"), new T("catalog.lessons.art"), new T("catalog.lessons.room"), new CoverThumb(one)) { Href = Here }),
            new RowList(
                new ListRow(new CountTile(17, "catalog.lessons.days"), new T("catalog.lessons.test"), new T("catalog.lessons.when")),
                new ListRow(new CoverThumb(one, two, three) { Large = true }, new T("catalog.lessons.books"), new T("catalog.lessons.pages")) { Href = Here },
                new ListRow(new CoverThumb(two) { Square = true, Sign = Ic.Music }, new T("catalog.lessons.music"), new T("catalog.lessons.room")) { Href = Here },
                new ListRow(CoverThumb.Without(Ic.Music, square: true), new T("catalog.lessons.music"), new T("catalog.lessons.room")) { Href = Here })).Class("stack");
        // end
    }

    [Example("Forms", "Marked field", "A text field whose recognised words an app's script can mark (a quiet highlight under the typed text), with an empty chip row under it for the same script (Chips). The script answers the event \"marks\" on the field: detail = { text, marks: [] }, a listener pushes { from, length }; the base paints the ranges, and the app fills the row with button.chip. Without a listener, as here (the catalogue has no place for an example's own script), it is a plain field; Rows above 1 makes a textarea.", typeof(MarkedField))]
    private static IComponent MarkedFieldExample()
    {
        // show
        var failed = FormState.Failed(new Dictionary<string, string> { ["_form"] = "mf-one", ["task"] = "Pay the rent #home" }, new Dictionary<string, string> { ["task"] = "invalid" }, focus: false);
        return new El(Tag.Div,
            new Form(Here, new MarkedField("task", "catalog.mf.label", failed) { Id = "mf-task", PlaceholderKey = "catalog.mf.placeholder", MaxLength = 400, Required = true, Chips = true }, Button.Primary("common.save")) { Id = "mf-one" },
            new Form(Here, new MarkedField("notes", "catalog.mf.label") { Id = "mf-notes", Rows = 2, PlaceholderKey = "catalog.mf.placeholder" }, Button.Primary("common.save")) { Id = "mf-two" }).Class("stack");
        // end
    }

    [Example("Forms", "Choice tiles", "Two to four tiles with a title and a line, one chosen: a bigger choice than the segmented one, for options that each need a sentence. Real radio buttons, so the form posts the value with no script.", typeof(ChoiceTiles), typeof(Tile))]
    private static IComponent ChoiceTilesExample()
    {
        // show
        return new ChoiceTiles("backup", "catalog.p7a.tiles.label", FormState.Empty,
            [
                new Tile("daily", "catalog.p7a.tiles.daily", "catalog.p7a.tiles.daily_line"),
                new Tile("weekly", "catalog.p7a.tiles.weekly", "catalog.p7a.tiles.weekly_line"),
                new Tile("never", "catalog.p7a.tiles.never", "catalog.p7a.tiles.never_line"),
            ], start: "weekly");
        // end
    }

    [Example("Forms", "Choice tiles of kinds", "Up to twelve small tiles with an icon in its category colour over the name, the chosen one raised: what kind of thing is being added. As many in a row as have room, four on a phone; a long name breaks. Real radio buttons.", typeof(ChoiceTiles), typeof(Tile))]
    private static IComponent ChoiceKindsExample()
    {
        // show
        (string Value, string Icon, int Cat)[] kinds =
        [
            ("weight", Ic.Activity, 1), ("sleep", Ic.Moon, 6), ("pulse", Ic.Bolt, 3), ("steps", Ic.TrendUp, 2), ("water", Ic.Refresh, 0), ("food", Ic.Coin, 5),
            ("sport", Ic.Clock, 4), ("mood", Ic.Sun, 7), ("medicine", Ic.Shield, 8), ("note", Ic.Edit, 9), ("photo", Ic.Image, 0), ("other", Ic.More, 6),
        ];
        return new ChoiceTiles("kind", "catalog.kinds.label", FormState.Empty,
            [.. kinds.Select(k => new Tile(k.Value, "catalog.kinds." + k.Value) { Icon = k.Icon, Cat = k.Cat })], start: "weight");
        // end
    }

    [Example("Forms", "Shown when", "A block of fields that shows only while a chosen radio, segmented, tile or select option (or a ticked box) is picked, with no script: the controls mark their options, static CSS hides the block. Nest two for AND, give several values for OR, `Not` for the other way. No required fields inside; a browser without :has shows every block, so the server ignores what does not apply.", typeof(ShownWhen))]
    private static IComponent ShownWhenExample()
    {
        // show
        var state = FormState.New();
        var how = new[] { new Choice("home", "catalog.shown.home"), new Choice("domain", "catalog.shown.domain") };
        return new Form(Here,
            new FormSegmented("how", "catalog.shown.label", state, how, start: "home"),
            new ShownWhen(state, "how", ["home"], new FormControl("folder", "catalog.shown.home_field", state)),
            new ShownWhen(state, "how", ["domain"], new FormControl("domain", "catalog.shown.domain_field", state)),
            new Button("catalog.sheet.send", ButtonKind.Primary));
        // end
    }

    // ---- Messages ----

    [Example("Messages", "Flash", "An event in place: the content lights up briefly when the page is shown, then fades. Use it instead of a toast for what just happened on the page, such as the row a person added.", typeof(Flash))]
    private static IComponent FlashExample()
    {
        // show
        return new Flash(Notice.Ok("catalog.p7a.flash.text"));
        // end
    }

    // ---- Icons and marks ----

    [Example("Icons and marks", "Gallery", "Pictures of THIS server in fixed-size thumbnails (KIT-04, decision 824): each with its caption as plain text under it, cropped to cover, lazy; with a full-size address a thumbnail and its caption are one link you can reach by keyboard. A path that is not of this server (a URL, \"//host\", a backslash, \"..\") is refused with an exception; at most 24 pictures. The host stores a picture re-encoded (IconImage) and serves it from its own origin. The same rule holds for AppEntry.ImageHref and AppLead.Image.", typeof(Gallery), typeof(GalleryItem))]
    private static IComponent GalleryExample()
    {
        // show
        return new Gallery(
            new GalleryItem("/icon-192.png", "Start page", "/icon-512.png"),
            new GalleryItem("/icon-192.png", "Settings", "/icon-512.png"),
            new GalleryItem("/icon-192.png", "A picture without a link"));
        // end
    }

    [Example("Icons and marks", "Document view inline", "A document of pages as a card: a bar (zoom out, the zoom in %, zoom in; \"Page n of m\" with up and down; a link to full screen) over the pages stacked in a scroll box. Here a made-up long receipt of two pages. Every page is a path of THIS server (the check of Gallery); a URL, \"//host\" or \"..\" is an exception. The part draws nothing: the app gives page pictures (a PDF becomes pictures with Base.Ocr's PdfRender.RenderPageAsync). Without script the pages are stacked pictures with ids and the zoom and page keys are not shown; with script the zoom (fit width, 50 to 400 %, ctrl+wheel, pinch, the keys + - 0) and the current page that follows the scroll work.", typeof(DocView), typeof(DocPage), typeof(DocOutline))]
    private static IComponent DocViewInlineExample()
    {
        // show
        return new DocView("doc-inline", "Market receipt (made up)",
            [new DocPage("/base/catalog/sample/receipt-1.svg", 360, 900), new DocPage("/base/catalog/sample/receipt-2.svg", 360, 700)])
        { FullHref = "/base/catalog?only=document-view-full" };
        // end
    }

    [Example("Icons and marks", "Document view full", "The same document over the whole window (here held in a box): a head with a close link, the title, the zoom (\"Fit width\" is 100 %) and the download link; wide, a side column with the outline (level 2 indented, the current line a raised key) and the page thumbnails (the current one ringed in the accent); on a phone no column, a foot bar with an \"Outline\" button that opens the outline as a sheet by its address, \"Page n of m\", previous and next. Here three made-up pages with an outline.", typeof(DocView), typeof(DocPage), typeof(DocOutline), Wide = true)]
    private static IComponent DocViewFullExample()
    {
        // show
        return new DocView("doc-full", "Invoice, furniture shop (made up)",
            [new DocPage("/base/catalog/sample/doc-1.svg", 600, 849), new DocPage("/base/catalog/sample/doc-2.svg", 600, 849), new DocPage("/base/catalog/sample/doc-3.svg", 600, 849)],
            new DocOutline("1 Invoice", 1), new DocOutline("Items", 1, 2), new DocOutline("Total and payment", 1, 2), new DocOutline("2 Delivery note", 2), new DocOutline("3 Terms", 3))
        { Full = true, Held = true, CloseHref = "/base/catalog", DownloadHref = "/base/catalog/sample/doc-1.svg" };
        // end
    }

    [Example("Icons and marks", "Video", "A video of THIS server in the browser's own player (decision 884): <video controls preload=\"metadata\" playsinline>, at most as wide as its box, as high as its picture, on a dark stage in both themes, with a Download link inside for a browser that cannot play it. The controls are the browser's; the address is checked like every address and the page's CSP lets it load from its own origin only. The example's file does not exist, so the player stays empty.", typeof(MediaPlayer))]
    private static IComponent VideoExample()
    {
        // show
        return MediaPlayer.Video("/media/example.mp4", "Example video");
        // end
    }

    [Example("Icons and marks", "Sound", "A sound of THIS server in the browser's own player (decision 884): <audio controls preload=\"metadata\"> at the width of its box, with a Download link inside. The example's file does not exist, so the player stays empty.", typeof(MediaPlayer))]
    private static IComponent SoundExample()
    {
        // show
        return MediaPlayer.Audio("/media/example.mp3", "Example sound");
        // end
    }

    [Example("Icons and marks", "Avatar", "A round mark for who or what a row is about: a symbol on the soft colour of a category, or the first letter of a name. A picture is shown as it is; the shape is round or square (one list never mixes them), the size small, row or head, the sign of a row in a tray or of the head of a page, or as high as the text it stands in, with one to three letters and its name beside it.", typeof(Avatar), typeof(AvatarSize), typeof(SignName))]
    private static IComponent AvatarExample()
    {
        // show
        return new El(Tag.Div,
            new Avatar("Maria Example"),
            new Avatar("Corner Bakery") { Cat = 3 },
            new Avatar { IconName = Ic.Bookmark, Cat = 6 },
            new Avatar("Ö Test") { Size = AvatarSize.Small },
            new Avatar("Head") { Size = AvatarSize.Head, Cat = 1 },
            new Avatar("Square") { Square = true, Label = "Square mark" },
            new Avatar { IconName = Ic.Bookmark, Cat = 2, Square = true, Size = AvatarSize.Tray },
            new Avatar { IconName = Ic.Bookmark, Cat = 4, Square = true, Size = AvatarSize.PageHead },
            new SignName(new Avatar { Size = AvatarSize.Inline, Square = true, Letters = "EXB", Cat = 1 }, "Savings") { Title = "Example Bank …1234" }).Class("cluster");
        // end
    }

    [Example("Icons and marks", "Ring, meter and spark", "A ring with a number inside (days left, a share; its words may be a text key of the person's language with {value} and {max} in it, as a label or a spark may be a key too), a bar that shows a share of a total, and a small line of values. Sizes are classes, because a page may not write a style; every one has its numbers in words for a screen reader.", typeof(Ring), typeof(Meter), typeof(Spark))]
    private static IComponent RingMeterSparkExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div, new Ring(21, 30), new Ring(7, 30) { State = "warn", LabelKey = "catalog.p7a.ring.left", TextKey = "catalog.p7a.ring.short" }, new Ring(1, 30) { State = "danger", Text = "1d" }, new Ring(30, 30) { State = "ok" }).Class("cluster"),
            new Meter(3200, 10000) { LabelKey = "catalog.p7a.meter.storage", Text = "3.2 of 10 GB" },
            new Meter(92, 100) { LabelKey = "catalog.p7a.meter.storage", Tone = "danger" },
            new Meter(3.2, 10) { LabelKey = "catalog.p7a.meter.storage", Text = "3.2 of 10 GB" },
            new Meter(1, 1000) { LabelKey = "catalog.p7a.meter.storage", Cat = 4 },
            new Spark([12, 40, 33, 90, 120, 80, 340, 210]) { Label = "Requests of the last 24 hours: 12 to 340" },
            new Spark([5, 4, 6, 2, 1]) { Tone = "danger", Min = null }).Class("stack");
        // end
    }

    [Example("Building blocks", "Learning card", "A card to learn from (lifted from Kata): the front, a dashed cut and the back once the page says it is revealed (without script a link to the same page with a flag, RevealHref), then the rating form: a button per rating with the time until the card comes back, Good as the main button with the focus, posting rating=again|hard|good|easy and the page's hidden fields. A page chooses its ratings (Hard, Good and Easy, or all four); four stand in a row, two by two on a phone. The scheduler is Fsrs and the words of a span are IntervalText.", typeof(LearnCard), typeof(RateButtons), typeof(RateChoice), typeof(IntervalText))]
    private static IComponent LearnCardExample()
    {
        // show
        return new LearnCard(new T("catalog.learn.front"))
        {
            Back = new T("catalog.learn.back"),
            Revealed = true,
            RevealHref = "/learn?show=1",
            Rate = new RateButtons("/learn",
                new RateChoice(Base.Core.Rating.Again, TimeSpan.FromMinutes(1)),
                new RateChoice(Base.Core.Rating.Hard, TimeSpan.FromDays(2)),
                new RateChoice(Base.Core.Rating.Good, TimeSpan.FromDays(5)),
                new RateChoice(Base.Core.Rating.Easy, TimeSpan.FromDays(12))) { Fields = [("card", "42")] },
        };
        // end
    }
}

/// <summary>What a page does for each row of a list: the static <c>TickButton.Write</c> straight into the writer, no object per row.</summary>
internal sealed class TickRowsDemo : IComponent
{
    public void Write(ref Html h)
    {
        foreach (var title in (string[])["Write the report", "Call back"])
            TickButton.Write(ref h, Catalogue.Here(), done: false, "catalog.p7a.tick.named", labelValues: [("title", title)]);
    }
}

/// <summary>The part of the swap demo: how many times the server has written it, so a swap can be seen without a reload.</summary>
internal sealed class ClockDemo : IComponent
{
    private static int _writes;

    public void Write(ref Html h)
    {
        h.Open(Tag.P); h.Class("muted"u8); h.T("catalog.swap.written", ("count", Interlocked.Increment(ref _writes))); h.Close(Tag.P);
    }
}
