using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the task board (<c>ColumnBoard</c>, <c>TaskDays</c>), of proposed changes (<c>ReviewGroup</c>) and of the small parts beside them. Same rules as <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "A board of task cards", "ColumnBoard: columns of cards in one tray. From 900 px the page is as high as the window and each column scrolls; on a phone they stand under one another and the list opens at the column of now, the past above it. With Groups there is one column per group, five cards each on a phone. TaskRow.Card is the card: ring, title, facts with the label beside its icon, a star at the end. NoteLine says why something is set aside.", typeof(ColumnBoard), typeof(BoardColumn), typeof(TaskRow), typeof(NoteLine), typeof(EndBox), typeof(StarToggle), typeof(CatMark), Wide = true)]
    private static IComponent ColumnBoardExample()
    {
        // show
        static TaskRow Card(string title, TickPart[] meta, bool star = false) =>
            new(new TickCell(title, "/base/catalog", "/base/catalog", "catalog.p7a.tick.named") { Meta = meta }, new StarToggle(star, new Button("catalog.nav.open", ButtonKind.Quiet) { IconName = "star", IconOnly = true })) { Card = true };
        static TickPart Label(string text) => new(text, Ic.Folder, TickPartKind.Label, 3);
        return new ColumnBoard(
            new BoardColumn("older", new Text("Overdue"), [Card("Return the books", [Label("Family"), new("Mon, 21 Dec", Kind: TickPartKind.Late)])]) { Count = 1, Time = BoardTime.Past },
            new BoardColumn("today", new Text("Today"), [Card("Write the offer", [Label("Office"), new("09:00")], true)]) { Sub = new Text("24 Dec"), Lead = new CatMark(Ic.Calendar, 2) { Size = CatMarkSize.Medium }, Time = BoardTime.Now },
            new BoardColumn("later", new Text("Later"), [Card("Book the flights", [new("in January")])]) { End = new EndBox(new Button("catalog.nav.open", ButtonKind.Tonal)), More = (new Text("3 more"), "/base/catalog"), Empty = new NoteLine(new CatMark("moon"), new Text("Resting")) })
            { Above = new El(Tag.Li, new Text("2 tasks tidied")) };
        // end
    }

    [Example("Records and totals", "Task cards by day", "TaskDays: what is done, a group per day in one tray; with 640 px of its own width an entry is one line. TaskCards is a list of cards on its own.", typeof(TaskDays), typeof(TaskDay), typeof(TaskCards), Wide = true)]
    private static IComponent TaskDaysExample()
    {
        // show
        static TaskCards Done(string title) => new(new TaskRow(new TickCell(title, "/base/catalog", "/base/catalog", "catalog.p7a.tick.undo") { Done = true, Meta = [new("Home", Ic.Folder, TickPartKind.Label, 5), new("Mia")] }) { Card = true });
        return new TaskDays("catalog-days", [new TaskDay(new DateOnly(2026, 12, 24), new Text("Today"), [Done("Hang up the washing")]), new TaskDay(new DateOnly(2026, 12, 23), new Text("Yesterday"), [Done("Buy breakfast")])]);
        // end
    }

    [Example("Choose and tidy", "Proposed changes", "ReviewGroup and ReviewCard: what is proposed is confirmed one by one. A group has one choice for all of it, a card its box, its title that unfolds the fields, its own choice, a mark for each changed value with a key that takes it back, and a line of facts.", typeof(ReviewGroup), typeof(ReviewCard), typeof(ReviewMark), typeof(ReviewFact), typeof(ReviewNew), typeof(ReviewMore), typeof(ReviewUndo), Wide = true)]
    private static IComponent ReviewExample()
    {
        // show
        static FormSelect Choose(string name) => new(name, "catalog.nav.label", FormState.Empty, [new("today", "catalog.btn.primary"), new("keep", "catalog.btn.quiet")], "today") { HideLabel = true };
        return new ReviewGroup(new Text("For today"), 1, Choose("group"), [
            new ReviewCard(new CheckList("tick", "catalog.nav.label", FormState.Empty, [new CheckRow("1", null, true, "Clean the gutters")]), "Clean the gutters", Choose("one"))
            {
                Fields = [new FormControl("title", "catalog.nav.label", FormState.Empty, ControlKind.Text, 200, "Clean the gutters"), new ReviewNew(new FormControl("new", "catalog.nav.label", FormState.Empty)), new ReviewMore("catalog.nav.open", "go", "edit")],
                Marks = [new ReviewMark("a", "Garden to Home", new ReviewUndo("reset", "a", "Take it back")) { Spark = true, ByAi = true, Replaces = true }],
                Facts = [new ReviewFact(new Text("Garden"), new CatMark(Ic.Sun, 4) { Size = CatMarkSize.Small }, Replaced: true), new ReviewFact(new Text("Overdue for long"), new Icon(Ic.Spark), Reason: true)],
            },
        ]) { Note = new Text("A guess from the title.") };
        // end
    }

    [Example("Building blocks", "Small layouts for tables and forms", "NameCell: an icon and a name in the room of a tick ring. ShareCell: a short bar and its figure. CheckWrap: ticks side by side under their name. MarkedFields: a mark, a name and under them the fields of one entry. FieldPair with NarrowFirst: a number before its unit.", typeof(NameCell), typeof(ShareCell), typeof(CheckWrap), typeof(MarkedFields), typeof(FieldPair))]
    private static IComponent SmallLayoutsExample()
    {
        // show
        return new El(Tag.Div,
            new NameCell(new CatMark(Ic.Folder, 1), new Text("Kitchen"), "/base/catalog") { Sub = new El(Tag.Small, new Text("3 open")) },
            new ShareCell(new Meter(2, 5) { Bare = true, LabelKey = "catalog.nav.size", Text = "" }, "40 %"),
            new CheckWrap("catalog.nav.label", new FormCheck("mo", "catalog.btn.primary", FormState.Empty, true), new FormCheck("tu", "catalog.btn.quiet", FormState.Empty, false)),
            new MarkedFields(new CatMark(Ic.Sun, 4) { Size = CatMarkSize.Large }, new Text("Garden"), new FormControl("name", "catalog.nav.label", FormState.Empty)),
            new FieldPair(new FormControl("n", "catalog.nav.size", FormState.Empty, ControlKind.Number), new FormControl("unit", "catalog.nav.label", FormState.Empty)) { NarrowFirst = true }).Class("stack");
        // end
    }

    [Example("Media", "Tabs that fill the page", "TabPanel with Fill: from 900 px the panel fills the window and is the tray of the board in it. A tab may carry a mark and a number (NavLink.Mark, NavLink.Count).", typeof(TabPanel), typeof(Tabs))]
    private static IComponent TabPanelFillExample()
    {
        // show
        return new TabPanel(new Tabs("catalog.nav.label",
            new NavLink("/base/catalog", "catalog.btn.primary", true) { Mark = new CatMark(Ic.List, 2), Count = 12 },
            new NavLink("/base/catalog", "catalog.btn.quiet") { Mark = new CatMark(Ic.Sun, 4), Count = 3 }),
            new El(Tag.P, new Text("The board stands here."))) { Fill = true };
        // end
    }
}
