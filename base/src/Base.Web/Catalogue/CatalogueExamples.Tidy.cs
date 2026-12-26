using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The parts of a page that sorts many things at once (decision 990): tiles to choose from, a floating sum, three areas, rows to tick off, cards of rules.</summary>
internal static partial class CatalogueExamples
{
    [Example("Choose and tidy", "Tiles to choose from", "PickBoard: tiles with a symbol, a figure, where it goes, examples and a switch. On a wide screen all tiles stand on one screen; on a narrow one every tile is a low row. SumBar floats at the bottom and PickBoard.js adds the counts of the tiles that are on into it.", typeof(PickBoard), typeof(PickTile), typeof(PickExample), typeof(SumBar), typeof(SumFigure), typeof(SumTrack), typeof(SumKey), typeof(SumLink), typeof(WorkRow), Wide = true)]
    private static IComponent PickBoardExample() =>
        // show
        new El(Tag.Div,
            new WorkRow("Tidy up", new SumKey("common.save", Ic.Check)) { Back = "/base/catalog", Key = ("/base/catalog", "catalog.title", Ic.Spark) },
            new PickBoard("catalog.title",
            [
                new("Newsletters", Ic.MailOpen, 0) { Figure = "3,214", Count = 3214, Target = "Archive", TargetIcon = Ic.Archive, SwitchName = "g", SwitchValue = "news", SwitchLabel = "Tidy newsletters",
                    Examples = [new("Mode Example", 3, "20 % off everything", "6 Dec"), new("Travel Example", 4, "Destinations for 2027", "2 Dec")] },
                new("Old codes", Ic.Key, 6) { Figure = "418", Count = 418, Target = "Trash", TargetIcon = Ic.Trash, SwitchName = "g", SwitchValue = "codes", SwitchLabel = "Tidy old codes", On = false },
                new("Parcels", Ic.Package, 9) { Empty = "The AI has to look", EmptyIcon = Ic.Spark },
            ]),
            new SumBar("catalog.title", new SumFigure("3,214", "mails", live: true), new SumTrack(40, 100, "catalog.title"), new SumLink("/base/catalog", Ic.Trash, "418", "to the trash, look"), new SumKey("common.save", Ic.Check) { Primary = true, ShortOnPhone = true })).Class("sum-demo");
        // end

    [Example("Choose and tidy", "Three areas and rows to tick", "TriPane: who | what of them | the one that is open, each scrolling by itself; below 900 px one area at a time. TickRows: rows with their own box, a button of a form, so it works without script.", typeof(TriPane), typeof(TriArea), typeof(TickRows), typeof(TickRow), Wide = true)]
    private static IComponent TriPaneExample() =>
        // show
        new TriPane(
            new TriArea("catalog.title", new TickRows("rows-who", "catalog.title",
            [
                new("a", "Mode Example") { Name = "do", Value = "a", CheckLabel = "Mode Example", Line = "never read", End = "962", Lead = new Avatar("Mode") { Cat = 3 } },
                new("b", "Travel Example") { Name = "do", Value = "b", State = TickState.Off, CheckLabel = "Travel Example", Line = "read 8 months ago", End = "811", Lead = new Avatar("Travel") { Cat = 4 } },
            ])),
            new TriArea("catalog.title", new TickRows("rows-what", "catalog.title",
            [
                new("1", "20 % off everything") { Name = "do", Value = "1", CheckLabel = "20 % off", Line = "Almost everything is reduced this week.", End = "6 Dec", Unread = true, Current = true },
            ])) { Head = new Text("All senders") },
            new TriArea("catalog.title", new Text("The open mail")) { Plate = true });
        // end

    [Example("Choose and tidy", "Cards of rules", "RuleCards: symbol, name and line, the week's small chart (Spark), a segmented choice whose parts post (SegmentPost), and a note of new names.", typeof(RuleCards), typeof(RuleCard), typeof(SegmentPost), typeof(SegmentKey), Wide = true)]
    private static IComponent RuleCardsExample() =>
        // show
        new RuleCards(
        [
            new(new Avatar("Parcel") { Cat = 9 }, "Parcel service", "Yesterday 4 mails to the archive")
            {
                Chart = new Spark([2, 0, 5, 1, 0, 3, 4]) { Form = PartForm.B, Label = "The last 7 days" },
                Controls = [new SegmentPost("to", "catalog.title", null, [new("archive", "Archive", Ic.Archive, true), new("trash", "Trash", Ic.Trash)]), new Button("common.delete", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }],
            },
        ]);
        // end
}
