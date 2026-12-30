using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of record cards, of reports and of what stands in the cells of a one-line table (decision 1148). Same rules as <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "A record that folds open", "RecordCard: mark, name, tag, one quiet line, numbers and keys in the head; open, up to three columns of CardLines. On a middle width the tag goes under the name, on a phone the numbers stand in a line under it.", typeof(RecordCard), typeof(CardNumber), typeof(RecordColumn), typeof(CardLine), Wide = true)]
    private static IComponent RecordCardExample()
    {
        // show
        return new RecordCard("example.com")
        {
            Lead = new Avatar("Example"), Open = true, Sub = new Text("Single · HTTP"), Tag = new Badge("catalog.nav.open", "ok"),
            Numbers = [new(new Text("3"), "catalog.nav.open", "/base/catalog"), new(new Text("0"), "catalog.nav.open")],
            Columns = [new("catalog.nav.open", new CardLine(new Text("app.example.com"), new Text("192.0.2.10:8080"), new Text("since May")) { Href = "/base/catalog" })],
            Foot = new MoreLink("/base/catalog", "catalog.nav.open"),
        };
        // end
    }

    [Example("Records and totals", "A report: choices, figures and lists", "ReportBar is the one row of choices (on a phone they go behind a key), SwitchGroup with SwitchLinks switches by loading an address, TagRow holds the figures of a card, ReportPanels puts lists side by side, TightNote belongs to what stands above it.", typeof(ReportBar), typeof(SwitchGroup), typeof(SwitchLink), typeof(TagRow), typeof(ReportPanels), typeof(TightNote), Wide = true)]
    private static IComponent ReportExample()
    {
        // show
        var tabs = new Tabs("catalog.nav.open", new NavLink("/base/catalog", "catalog.nav.open", true)) { Fit = true };
        return new El(Tag.Div,
            new ReportBar(tabs, new LinkButton("/base/catalog", "catalog.nav.open", ButtonKind.Tonal) { IconName = Ic.Sliders, IconOnly = true }, [new SwitchGroup(new SwitchLink("/base/catalog", "catalog.nav.open", true))]),
            new TagRow(Badge.OfText("1,200 requests"), TagRow.Extra(Badge.OfText("95 % under 40 ms"))),
            new ReportPanels(
                new TabPanel(new Tabs("catalog.nav.open", new NavLink("/base/catalog", "catalog.nav.open", true)), new CutText(new Text("a name that ends in an ellipsis where the room ends"))) { Tray = false },
                new TabPanel(new Tabs("catalog.nav.open", new NavLink("/base/catalog", "catalog.nav.open", true) { Spare = true }), new Text("x")) { Tray = false }),
            new TightNote(new Text("Kept for 14 days."))).Class("stack");
        // end
    }

    [Example("Records and totals", "What stands in a cell", "CutText, MarkedText with a MarkSlot, TwoLines, ValueNote and InlineBox for a table of one line a row (Table.OneLineRows); TreeName, TagSlot and NumberCurve for a tree of names.", typeof(CutText), typeof(MarkSlot), typeof(MarkedText), typeof(TwoLines), typeof(ValueNote), typeof(InlineBox), typeof(TreeName), typeof(TagSlot), typeof(NumberCurve))]
    private static IComponent CellTextExample()
    {
        // show
        return new El(Tag.Div,
            new MarkedText(new Markup((ref Html h) => { new MarkSlot(new Flag("de") { Width = 20, Label = "DE" }).Write(ref h); new CutText(new Text("192.0.2.10")).Write(ref h); })),
            new TwoLines(new Markup((ref Html h) => { new Text("2 h").Write(ref h); })),
            new ValueNote(new Text("192.0.2.1"), "catalog.nav.open"),
            new InlineBox(new Badge("catalog.nav.open", "ok")) { Href = "/base/catalog" },
            new TreeName(new Text("docs"), new Muted(new Text(".example.com")) { Inline = true }) { Depth = 1, Below = ("/base/catalog", "catalog.nav.open", 2, false) },
            new TagSlot(new Badge("catalog.nav.open", "ok")),
            new NumberCurve("42")).Class("stack");
        // end
    }

    [Example("Records and totals", "Fields that narrow a table, and a card's foot", "NarrowRow is for fields an app's script filters rows with (written hidden); FootFacts puts the facts of a choice beside its button.", typeof(NarrowRow), typeof(FootFacts))]
    private static IComponent NarrowRowExample()
    {
        // show
        return new El(Tag.Div,
            new NarrowRow(new Text("Search, select and switch stand here.")),
            new FootFacts(new Text("3 of 250 chosen"), new Button("catalog.nav.open", ButtonKind.Primary))).Class("stack");
        // end
    }

    [Example("Records and totals", "A log that fills the window, and a floating key", "FillLog is a page's last part: a row of kinds and one LiveLog that reaches down to the window's end. FloatingKey floats a waiting key above a phone's menu. Both change the whole page, so they are not shown here.", typeof(FillLog), typeof(FloatingKey))]
    private static IComponent FillLogExample()
    {
        // show
        return new Muted(new Text("new FillLog(new Capsule(...), new LiveLog(...)) and new FloatingKey(new LinkButton(...))"));
        // end
    }
}
