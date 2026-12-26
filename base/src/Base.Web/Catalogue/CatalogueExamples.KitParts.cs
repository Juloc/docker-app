using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The parts of kit slice 1 (1.4): what apps wrote themselves as stopgaps (CODE-07) and the base now has. Markup and style only, every one works without script. The moments are fixed, so the demo page stays the same from day to day.
/// The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.
/// </summary>
internal static partial class CatalogueExamples
{
    [Example("Lists", "Rows with meters, links and tags", "A row is a round tile (Lead), a name, a second line, what stands under them (Extra: a meter) and the tags at the right (a tag and a button go under the text on a phone). Href makes the whole row one link, Danger tints it. ListRow.Of takes the parts a stopgap had: icon, tone, name, second line, address, tint, extra, tags.", typeof(ListRow), typeof(Lead), typeof(RowList), typeof(StartedText), typeof(Counted))]
    private static IComponent KitRowsExample()
    {
        // show
        var now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        return new Card("catalog.kp.rows",
            new RowList(
                ListRow.Of(Ic.Cpu, "", new Text("web-server"), new StartedText(true, now.AddDays(-3)) { Now = now }, "/base/catalog", false,
                    extra: [new Meter(62, 100) { LabelText = "CPU", Mark = 80 }], tags: [Badge.Ok("catalog.kp.state.running")]),
                ListRow.Of(Ic.Disk, "d", new Text("backups"), new LateText("catalog.kp.late"), "/base/catalog", true,
                    tags: [new StateChip("catalog.kp.state.pending")]),
                ListRow.Of(Ic.Memory, "f", new Text("cache"), new Counted("catalog.kp.items", 3), null, false,
                    tags: [new CountdownTag(now.AddMinutes(12)) { Now = now }]),
                new ListRow(new Lead(Ic.Check, "c"), new Text("report"), new StartedText(false, null), Badge.Ok("catalog.badge.done")),
                new ListRow(new Lead(Ic.Lock, ""), new Text("files.example.com"), new T("catalog.kp.cert.left"), Badge.Wait("catalog.kp.state.soon"),
                    new PostButton("/base/catalog", "catalog.kp.cert.renew") { IconName = Ic.Refresh, Mini = true }),
                new AddRow("/base/catalog", "catalog.list.add")));
        // end
    }

    [Example("Lists", "Values box and quiet line", "The box of values to check (a small title, a name at the left and the value at the right), the quiet line under it with a small icon, and the small title of a block (ct) for a block outside a card.", typeof(ValuesBox), typeof(ValueLine), typeof(BlockTitle), typeof(QuietLine))]
    private static IComponent KitValuesExample()
    {
        // show
        return new El(Tag.Div,
            new BlockTitle(new T("catalog.kp.values")),
            new ValuesBox(
                new ValueLine(new Text("Name"), new Text("files.example.com")),
                new ValueLine(new Text("Size"), new Text("12 MB"))) { Title = new T("catalog.vals.title") },
            new QuietLine(Ic.Globe, new T("catalog.vals.note")));
        // end
    }

    [Example("Lists", "Facts", "A list of facts: the name at the left and the value at the right, as the page of a person shows them. The names are text keys; a value is any part, so it may be a badge.", typeof(Facts))]
    private static IComponent FactsExample()
    {
        // show
        return new Card(null, new Facts(
            ("people.col.role", new Text("Member")),
            ("people.col.state", Badge.Ok("catalog.badge.done")),
            ("people.col.last", new Text("Today, 09:12"))));
        // end
    }

    [Example("Lists", "Result box", "The result box: a round mark that is done (green) or neutral, a heading and a line.", typeof(ResultBox))]
    private static IComponent KitResultExample()
    {
        // show
        return new El(Tag.Div,
            new ResultBox(Ic.Check, true, new T("catalog.res.title"), new T("catalog.res.text")),
            new ResultBox(Ic.X, false, new T("catalog.kp.res.no"), new T("catalog.kp.res.no_text")));
        // end
    }

    [Example("Lists", "Hero card with a number trio", "The big card of the numbers: a tag and a line over the strip of numbers (one to four, a number may be a link) and a meter under it with a threshold mark. The strip alone is NumberTrio.", typeof(HeroCard), typeof(NumberTrio), typeof(TrioItem))]
    private static IComponent KitHeroExample()
    {
        // show
        return new HeroCard(new T("catalog.hero.sub"),
            new NumberTrio(
                new TrioItem(new Text("18,420"), new Text("Tokens today")),
                new TrioItem(new Text("212"), new Text("Calls")),
                new TrioItem(new Text("31 %"), new Text("Quota"), "/base/catalog")))
        {
            Mark = Badge.Ok("catalog.hero.badge"),
            Foot = new Meter(31, 100) { Bare = true, LabelText = "Quota", Mark = 70 },
        };
        // end
    }

    [Example("Lists", "Number trio with a tone", "A number may carry a tone (ok, warn or danger) on the number itself; the app gives the words a screen reader hears with it, so the colour is never the only signal.", typeof(NumberTrio), typeof(TrioItem))]
    private static IComponent KitTrioToneExample()
    {
        // show
        return new Card("catalog.tone.title",
            new NumberTrio(
                new TrioItem(new Text("82,4 kg"), new T("catalog.tone.now")),
                new TrioItem(new Text("−1,7 kg"), new T("catalog.tone.month")) { Tone = "ok", ToneWords = new T("catalog.tone.better") },
                new TrioItem(new Text("82,8 kg"), new T("catalog.tone.average"))));
        // end
    }

    [Example("Lists", "Rows with a small middle", "A row with something small between the text and the number at the end (a spark). It shows where the row is at least 420 px wide and is left out below that, so say the same in words in the second line.", typeof(RowList), typeof(ListRow), typeof(Spark))]
    private static IComponent KitRowMidExample()
    {
        // show
        return new Card("catalog.mid.title",
            new RowList(
                new ListRow(new Lead(Ic.Activity), new T("catalog.mid.weight"), new T("catalog.mid.weight_sub"), new Text("82,4 kg")) { Mid = new Spark([84.1, 83.7, 83.9, 83.1, 82.8, 82.4]) { Cat = 1, Min = null } },
                new ListRow(new Lead(Ic.Moon), new T("catalog.mid.sleep"), new T("catalog.mid.sleep_sub"), new Text("7:10 h")) { Mid = new Spark([6.5, 7.2, 6.1, 7.8, 7.0, 7.2]) { Cat = 6 } }));
        // end
    }

    [Example("Building blocks", "Only wide and only phone", "Content that shows on a wide screen only, and content that shows on a phone only (the shell's own breakpoint, 900 px), with no script; what is not shown is not read either. Both are in the page, so for small things.", typeof(OnlyWide), typeof(OnlyPhone))]
    private static IComponent KitOnlyAtExample()
    {
        // show
        return new El(Tag.Div,
            new OnlyWide(new Card("catalog.only.wide", new Text("3 389"))),
            new OnlyPhone(new Card("catalog.only.phone", new Text("3 389")))).Class("stack");
        // end
    }

    [Example("Lists", "Number boxes in a category colour", "A number box with its icon tile and its spark in a category colour (Cat 0 to 9).", typeof(NumberStrip), typeof(NumberBox))]
    private static IComponent KitNumberCatExample()
    {
        // show
        return new NumberStrip("catalog.tone.title",
            new NumberBox(Ic.Activity, "82,4 kg", "catalog.mid.weight") { ShowIcon = true, Cat = 1, Spark = [84, 83.5, 83, 82.4] },
            new NumberBox(Ic.Moon, "7:10 h", "catalog.mid.sleep") { ShowIcon = true, Cat = 6, Spark = [6.5, 7.2, 6.8, 7.2] });
        // end
    }

    [Example("Lists", "Filter chips with counts", "Chips that say how many each one holds (All · 14). Links, so the choice lives in the address and works without script.", typeof(FilterChips), typeof(CountChip))]
    private static IComponent KitCountChipsExample()
    {
        // show
        return new FilterChips("catalog.kp.filter",
            new CountChip("/base/catalog", "catalog.kp.chip.all", 14, true),
            new CountChip("/base/catalog?open=1", "catalog.kp.chip.open", 11, false),
            new CountChip("/base/catalog?late=1", "catalog.kp.chip.late", 2, false));
        // end
    }

    [Example("Lists", "Chips with a label and numbers", "Chips with ShowLabel write their group's label in front (for a bar with several groups), and a chip's Count stands small after its words, also for words from data (decision 439).", typeof(Chips), typeof(Chip))]
    private static IComponent KitLabelChipsExample()
    {
        // show
        return new Chips("catalog.kp.filter",
            new Chip("/base/catalog", "catalog.kp.chip.all", true, Count: 14),
            new Chip("/base/catalog?area=home", null, Text: "Home", Count: 9),
            new Chip("/base/catalog?area=work", null, Text: "Work", Count: 5)) { ShowLabel = true };
        // end
    }

    [Example("Lists", "Twelve months", "One square per month, the oldest first: a month that was done is filled and holds the first letter of who did it most. No colour for a person; a screen reader hears one sentence (decision 439).", typeof(MonthSquares), typeof(MonthSquare))]
    private static IComponent KitMonthSquaresExample()
    {
        // show
        var first = new DateOnly(2026, 1, 1);
        return new MonthSquares([.. Enumerable.Range(0, 12).Select(i => new MonthSquare(first.AddMonths(i), i % 3 == 1 ? 0 : 1, i % 2 == 0 ? "Alex" : "Sam"))]);
        // end
    }

    [Example("Lists", "Words of time", "A time of day, a date with its time, and a count with its noun (one or other, from the texts). The time is written in the person's language and zone.", typeof(ClockText), typeof(Moment))]
    private static IComponent KitTimesExample()
    {
        // show
        var at = new DateTimeOffset(2026, 12, 1, 14, 5, 0, TimeSpan.Zero);
        return new El(Tag.Div,
            new El(Tag.P, new Text("Clock: "), new ClockText(at)),
            new El(Tag.P, new Text("Moment: "), new Moment(at)),
            new El(Tag.P, new Counted("catalog.kp.items", 1), new Text(", "), new Counted("catalog.kp.items", 3))).Class("stack");
        // end
    }

    [Example("Lists", "Small bars", "The bars of the last minutes: one per value, the oldest first, the running one marked and named. The height is a class in steps of ten, so a page writes no style; the scale is the highest value, or 10 when all are small.", typeof(Bars))]
    private static IComponent KitBarsExample()
    {
        // show
        return new Card(null, new Bars([4, 9, 22, 35, 18, 40, 61, 48, 30, 52], "catalog.kp.bars"));
        // end
    }

    [Example("Frame", "Title, back link and big head", "The parts of a page's head: the title alone, a title row with a round picture, the way back, a big head with a large tile and tags, and the breadcrumb for a tree of places.", typeof(PageTitle), typeof(TitleRow), typeof(BackLink), typeof(BigHeader), typeof(Breadcrumb), typeof(Crumb))]
    private static IComponent KitHeadsExample()
    {
        // show
        return new El(Tag.Div,
            new BackLink("/base/catalog"),
            new Breadcrumb("catalog.kp.crumbs", new Crumb("/base/catalog", "catalog.kp.crumb.home"), new Crumb("/base/catalog", "catalog.kp.crumb.lists"), new Crumb(null, "catalog.kp.crumb.entry")),
            new PageTitle("catalog.page.title", null, "catalog.page.sub"),
            new TitleRow(new Avatar("Mia") { Size = AvatarSize.Head, Cat = 3 }, null, "Mia Example", new Text("Owner"), Badge.Wait("catalog.badge.new")),
            new BigHeader(Ic.Bot, "", new Text("Assistant"), new Text("Runs in the background"), Badge.Ok("catalog.hero.badge"))).Class("stack");
        // end
    }

    [Example("Forms", "Two fields, password eye and a wide button", "Two fields side by side, also on a phone. A password field may have an eye (a plain button; the script of the kit turns the field to text, without script the field is a plain password field). The button takes the full width with Wide.", typeof(FieldPair), typeof(FormControl))]
    private static IComponent KitFieldsExample()
    {
        // show
        var state = FormState.Empty;
        return new El(Tag.Div,
            new FieldPair(new FormControl("day", "catalog.kp.date", state, ControlKind.Date), new FormControl("time", "catalog.kp.time", state)),
            new FormControl("secret", "catalog.kp.password", state, ControlKind.Password).Reveal().NoEcho(),
            new Button("catalog.kp.wide", ButtonKind.Primary) { Wide = true }).Class("stack");
        // end
    }

    [Example("Records and totals", "Large amount", "The amount a form is about: a large field with its figures at the end and the currency beside it, and a phone shows the keys for figures.", typeof(FormControl))]
    private static IComponent LargeAmountExample()
    {
        // show
        return new FormControl("amount", "catalog.kp.amount", FormState.Empty, start: "24.90").Amount("€");
        // end
    }

    [Example("Lists", "Meter with a threshold mark", "A meter with a thin mark at a value (a limit, where the colour turns). The mark is a class of whole percent from 0 to 100, so no style; a value outside the bar sits at its end.", typeof(Meter))]
    private static IComponent KitMeterMarkExample()
    {
        // show
        return new El(Tag.Div,
            new Meter(62, 100) { LabelText = "Processor", Mark = 80 },
            new Meter(91, 100) { LabelText = "Memory", Tone = "danger", Mark = 80 },
            new Meter(3.2, 10) { LabelText = "Disk", Text = "3.2 of 10 GB", Mark = 9 }).Class("stack");
        // end
    }

    private sealed record MeterMachine(string Name, double Used, int All, int? Cpu);

    [Example("Charts", "Meter in one line", "Words and bar in one line (Meter with Inline): WarnAt and DangerAt pick the tone, null is a dash, InlineSize the narrow or upright form. A script writes data-value (percent) and data-text on the element.", typeof(Meter), typeof(MeterSize), Wide = true, Files = ["c/Meter.css", "c/Meter.js"])]
    private static IComponent KitMeterInlineExample()
    {
        // show
        static Meter Line(string label, double? used, int all, string? text) => new(used, all) { Inline = true, LabelText = label, Text = text, WarnAt = 75, DangerAt = 90 };
        MeterMachine[] machines = [new("atlas", 21.4, 32, 23), new("boreas", 14.9, 16, 81), new("cirrus", 0, 64, null)];
        Column<MeterMachine>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, MeterMachine m) => h.Text(m.Name)),
            new("catalog.meter.memory", (ref Html h, MeterMachine m) => Line("Memory", m.Cpu is null ? null : m.Used, m.All, FormattableString.Invariant($"{m.Used} / {m.All} GB")).Write(ref h)) { Width = ColumnWidth.Medium },
            new("catalog.meter.processor", (ref Html h, MeterMachine m) => Line("Processor", m.Cpu, 100, null).Write(ref h)) { Width = ColumnWidth.Medium },
        ];
        return new El(Tag.Div,
            new Table<MeterMachine>(machines, columns, "catalog.empty.title") { LabelKey = "catalog.meter.label" },
            new El(Tag.Div, new Meter(62, 100) { Inline = true, InlineSize = MeterSize.Narrow, LabelText = "Memory", WarnAt = 75 }).Class("card"),
            new El(Tag.Div,
                new Meter(23, 100) { Inline = true, InlineSize = MeterSize.Bar, LabelText = "Processor" },
                new Meter(81, 100) { Inline = true, InlineSize = MeterSize.Bar, LabelText = "Memory", WarnAt = 75 }).Class("cluster")).Class("stack");
        // end
    }

    [Example("Messages", "State chip, countdown, late text and tint dot", "Small marks of a state: the chip of a step that is not final (a ring that turns, a check, a cross, a quiet pause mark), the tag that counts down to a moment (calm, amber within the hour, red when passed), the red words of something late (no tag) and the dot in the colour of a calendar.", typeof(StateChip), typeof(CountdownTag), typeof(LateText), typeof(TintDot))]
    private static IComponent KitMarksExample()
    {
        // show
        var now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        return new El(Tag.Div,
            new El(Tag.Div, new StateChip("catalog.kp.state.asked"), new StateChip("catalog.kp.state.pending"), new StateChip("catalog.kp.state.done", "ok"), new StateChip("catalog.kp.state.failed", "fail"), StateChip.OfText("Paused", "paused")).Class("elrow"),
            new El(Tag.Div, new CountdownTag(now.AddHours(5)) { Now = now }, new CountdownTag(now.AddMinutes(12)) { Now = now }, new CountdownTag(now.AddMinutes(-20)) { Now = now }).Class("elrow"),
            new El(Tag.P, new LateText("catalog.kp.late")),
            new El(Tag.P, new TintDot(0), new Text(" "), new TintDot(3), new Text(" "), new TintDot(6), new Text(" "), new TintDot(8)),
            new El(Tag.P, Badge.OfCategory("Home", 3), new Text(" "), Badge.OfCategory("Work", 6), new Text(" "), Badge.OfCategory("Errands", 1))).Class("stack");
        // end
    }

    [Example("Forms", "Weekday chips", "The days of the week as chips you tick: a checkbox each, posted as a repeated field with 1 (Monday) to 7 (Sunday). Works without script; the names are the short weekdays of the person's language.", typeof(WeekdayChips))]
    private static IComponent KitWeekdaysExample()
    {
        // show
        return new WeekdayChips("days", "catalog.kp.days", [1, 3, 5]);
        // end
    }

    [Example("Forms", "Check chips", "Choices from data as chips you tick, for example a person's own labels: a checkbox each under one name, posted as a repeated field with each item's value. A colour 0 to 9 puts a dot before the words. Works without script; the chips wrap, and a finger has 44 px.", typeof(CheckChips), typeof(CheckChip))]
    private static IComponent KitCheckChipsExample()
    {
        // show
        return new CheckChips("labels", "catalog.kp.labels",
            [new("home", "Home", 3), new("work", "Work", 6), new("errands", "Errands", 1), new("someday", "Someday")], ["work"]);
        // end
    }

    [Example("Icons and marks", "Icons of the machine and the day", "The icons the apps asked for: bot, coin, calendar, book, cpu, memory, disk and trash, drawn on the 24 grid in both packs.", typeof(Icon))]
    private static IComponent KitIconsExample()
    {
        // show
        return new El(Tag.Div,
            new Lead(Ic.Bot), new Lead(Ic.Coin), new Lead(Ic.Calendar), new Lead(Ic.Book), new Lead(Ic.Cpu), new Lead(Ic.Memory), new Lead(Ic.Disk), new Lead(Ic.Trash, "d"), new Lead(Ic.Bookmark, "cat-3 cat-soft")).Class("elrow");
        // end
    }
}
