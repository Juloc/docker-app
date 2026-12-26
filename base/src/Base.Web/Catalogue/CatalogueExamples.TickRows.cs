using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the task row (<c>TickCell</c>) and the page of a main and a side column (<c>MainSide</c>). Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    private sealed record TickedRow(string Id, string Title, bool Done, TickTone Tone, TickPart[] Meta);

    [Example("Building blocks", "Task row with a tick ring", "The cell of a task row: the round tick button (a 26 px ring in a 44 px hit area; a tone for the priority: red, plain or accent; filled and struck through when done), the title as a link and a line of small parts under it (icon and words, late text in red, label badges). A row's id is its anchor, so the post leads back to the row and :target marks it. Compact is the dense one-line row of a mouse on a wide table. No script.", typeof(TickCell), typeof(TickPart), typeof(TickTone), typeof(Table<>), typeof(Column<>))]
    private static IComponent TickCellExample()
    {
        // show
        TickedRow[] rows =
        [
            new("task-1", "Pay the electricity bill", false, TickTone.Danger, [new("3 days late", null, TickPartKind.Late), new("Home", Ic.Folder), new("for sam", Ic.User)]),
            new("task-2", "Water the plants", true, TickTone.Plain, [new("Home", Ic.Folder)]),
            new("task-3", "Plan the summer trip", false, TickTone.Accent, [new("18:30", Ic.Clock, TickPartKind.Accent), new("Travel", null, TickPartKind.Label, 2), new("Family", null, TickPartKind.Label, 5)]),
            new("task-4", "Call the dentist", false, TickTone.Plain, []),
        ];
        Column<TickedRow>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, TickedRow r) => new TickCell(r.Title, "/base/catalog", "/base/catalog", "catalog.p7a.tick.named")
            {
                Tone = r.Tone, Done = r.Done, DoneAction = "/base/catalog", DoneLabelKey = "catalog.p7a.tick.undo", Meta = r.Meta, AnchorId = r.Id,
            }.Write(ref h)),
        ];
        return new Table<TickedRow>(rows, columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label" };
        // end
    }

    [Example("Frame", "Main and side column", "A page of a main column with a side column (a list with its numbers): the side column is 320 px beside the main one when the content itself is 1000 px wide or more (a container query, so a narrow window or a pane counts, not only the screen), and under it otherwise. No script.", typeof(MainSide))]
    private static IComponent MainSideExample()
    {
        // show
        return new MainSide(
            [new Card("catalog.nav.open", new El(Tag.P, new Text("The main column takes the room that is left."))), new Card("catalog.nav.all", new El(Tag.P, new Text("A second block of it.")))],
            [new Card("catalog.nav.done", new El(Tag.P, new Text("The side column is 320 px wide.")))]);
        // end
    }

    [Example("Frame", "Side column of a very wide window", "The same page with an extra for a window of 2000 px and more: what a row opens in a dialog stands beside the list there. Below 2000 px the side column is not displayed, so the dialog must hold everything.", typeof(MainSide))]
    private static IComponent MainSideWideExample()
    {
        // show
        return new MainSide(
            [new Card("catalog.nav.open", new El(Tag.P, new Text("The list, up to 1460 px wide.")))],
            [new Card("catalog.nav.done", new El(Tag.P, new Text("The chosen row, 380 to 640 px wide.")))]) { WideOnly = true };
        // end
    }
}
