using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the grouped task list (<c>GroupColumns</c>) and of the optional day and time (<c>WhenPick</c>). Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "Grouped columns of task rows", "GroupColumns: groups of raised rows. From 900 px the groups stand side by side in set-in wells of 270 to 560 px, more than fit scroll sideways; on a phone they stand one under another. A head has a title, quiet words, an avatar, a count, a key to add (which never folds) and a red title for what is late; a group folds and with script stays folded in this browser. The Foot is one quiet full-width well, folded at first. A TaskRow is a TickCell (Calm: one quiet line; Mark: an icon where the ring stands; Dialog: the row opens over the page) with something small at its end. With Fill the page is as high as the window and each group scrolls its own rows (for the one part a page is about, not shown here).", typeof(GroupColumns), typeof(ColumnGroup), typeof(TaskRow), typeof(TickCell))]
    private static IComponent GroupColumnsExample()
    {
        // show
        static TaskRow Task(string title, TickPart[] meta, TickTone tone = TickTone.Plain, bool done = false, string? who = null, string? mark = null) =>
            new(new TickCell(title, "/base/catalog", "/base/catalog", "catalog.p7a.tick.named") { Calm = true, Meta = meta, Tone = tone, Done = done, Mark = mark, DoneAction = "/base/catalog", DoneLabelKey = "catalog.p7a.tick.undo" },
                who is null ? null : new Avatar(who) { Size = AvatarSize.Small, Cat = who == "Mia" ? 6 : 3 });
        static IComponent Add() => new LinkButton("/base/catalog", "catalog.nav.open", ButtonKind.Quiet) { IconName = Ic.Plus, IconOnly = true };
        static TickPart Late(string text) => new(text, null, TickPartKind.Late);
        static TickPart At(string text) => new(text, null, TickPartKind.Accent);
        return new GroupColumns("catalog.nav.open", [
            new ColumnGroup("late", new Text("Overdue"), [
                Task("Check the electricity bill", [Late("Mon, 21 Dec"), new("Money")], TickTone.Danger),
                Task("Return the books", [Late("Yesterday"), new("Family")], who: "Mia"),
            ]) { Count = 2, Danger = true },
            new ColumnGroup("today", new Text("Today"), [
                Task("Write the offer", [At("09:00"), new("Office"), new("1 of 4")], TickTone.Danger),
                Task("Pick up the parcel", [At("12:30"), new("Home"), new("Quick")], who: "Mia"),
                Task("Dentist", [At("16:00"), new("Appointment")], mark: Ic.Calendar),
                Task("Empty the dishwasher", [new("Home"), new("every day"), new("A very long note that does not fit on one line at all")], who: "Ben"),
            ]) { Sub = new Text("Thu, 24 Dec"), Count = 4, Add = Add() },
            new ColumnGroup("tomorrow", new Text("Tomorrow"), []) { Sub = new Text("Fri, 25 Dec"), Count = 0, Add = Add(), EmptyKey = "catalog.empty.title" },
        ]) { Foot = new ColumnGroup("done", new Text("Done"), [Task("Hang up the washing", [new("Home")], done: true, who: "Mia"), Task("Buy breakfast", [new("Home")], done: true)]) { Count = 2 } };
        // end
    }

    [Example("Records and totals", "An opened task", "TaskSheet: the body of an opened task. Its steps are compact lines with a tick and a small x, its facts are keys in a set-in box (icon, name, value at the right; each leads to its change as a dialog). From 640 px of its own width the facts stand beside the steps, below one under the other. With Acts the keys stand in one line above (LastAct alone at the right, on a phone its icon), with Title and Note the words are fields that look like text and save when one leaves them; Heading and NewStep are the small title over the steps and the field for one more. In a DialogCard it stands with AsSheet.", typeof(TaskSheet), typeof(TaskFact), typeof(TaskStep))]
    private static IComponent TaskSheetExample()
    {
        // show
        static TaskStep Step(string title, bool done = false) => new(title, done, "/base/catalog", done ? "catalog.p7a.tick.undo" : "catalog.p7a.tick.named") { Drop = new PostButton("/base/catalog", "common.close") { Kind = ButtonKind.Quiet, IconName = Ic.X, IconOnly = true } };
        return new TaskSheet([TaskSheet.Heading("catalog.task.steps"), TaskSheet.Steps([Step("Collect the numbers", true), Step("Write a draft"), Step("Send it")]), TaskSheet.NewStep("/base/catalog", "step", "catalog.task.new_step", 200)], [
            new TaskFact(Ic.Calendar, "whenpick.day_label", new Text("Today, 24 Dec"), "/base/catalog"),
            new TaskFact(Ic.Clock, "whenpick.time_label", new Text("09:00"), "/base/catalog"),
        ])
        {
            Acts = [Button.Primary("catalog.nav.done", Ic.Check), new Button("catalog.nav.open", ButtonKind.Quiet) { IconName = Ic.Calendar }],
            LastAct = Button.QuietDanger("common.delete", Ic.Trash),     // on a phone its icon alone
            Title = new TaskWords("/base/catalog", "title", "Write the offer", "catalog.task.title", 200),
            TitleEnd = new PostButton("/base/catalog", "catalog.nav.done") { Kind = ButtonKind.Quiet, IconName = "star", IconOnly = true },
            Note = new TaskWords("/base/catalog", "note", "", "catalog.task.note", 2000),
        };
        // end
    }

    [Example("Forms", "One press chooses", "CheckList.AtOnce: rows that post their value with one press, the chosen one has a check at its end; no box and no save key. For a choice in a sheet or a dialog (DialogCard.AsSheet, with CrossGoesBack when it was asked from another card).", typeof(CheckList))]
    private static IComponent ChooseAtOnceExample()
    {
        // show
        return new Form("/base/catalog", new CheckList("day", "whenpick.day_label", FormState.Empty, [new("0", null, true, "Today"), new("1", null, false, "Tomorrow"), new("7", null, false, "In a week")]) { AtOnce = true });
        // end
    }

    [Example("Records and totals", "A choice for all of a card", "FoldCard.Under with a FormSegmented that may be empty (NoneKey): the name and the number of the card, under them one choice for everything it holds, seen folded and open. Nothing is chosen at first and a second press takes the choice back; without script a plain radio button 'none' does. Rows inside (CheckList) leave single ones out.", typeof(FoldCard), typeof(FormSegmented))]
    private static IComponent ChoiceForACardExample()
    {
        // show
        return new Form("/base/catalog", new FoldCard("catalog.nav.open", new CheckList("in", "catalog.nav.open", FormState.Empty, [new("1", null, true, "Return the books"), new("2", null, true, "Wash the car")]))
        {
            TitleText = "Last week", Values = new Text("2"),
            Under = new FormSegmented("what", "catalog.nav.open", FormState.Empty, [new("today", "", Ic.CheckCircle, "Today"), new("none", "", Ic.Clock, "No day"), new("done", "", Ic.Check, "Done")]) { NoneKey = "markchoice.none" },
        });
        // end
    }

    [Example("Records and totals", "One at a time", "OneAtATime: one thing of many, large, with the few things one can do with it. The room of the words has a fixed height, so the next one moves nothing and the keys stay under the finger; an odd last key has the whole line. Put it into the page's own form.", typeof(OneAtATime))]
    private static IComponent OneAtATimeExample()
    {
        // show
        static Button Key(string what, string icon) => new("catalog.nav.open", ButtonKind.Tonal) { Name = "do", Value = what, IconName = icon };
        return new Form("/base/catalog", new OneAtATime("Dry the tent", new Text("for 9 months · Garden"), [Key("today", Ic.CheckCircle), Key("monday", Ic.Calendar), Key("done", Ic.Check)])
        {
            At = new Text("12 of 85"), Meter = new Meter(12, 85) { Bare = true, LabelKey = "catalog.nav.open" },
            Under = [new Button("catalog.nav.open", ButtonKind.Quiet), new Button("common.back", ButtonKind.Quiet)],
        });
        // end
    }

    [Example("Parts with script", "Optional day and time", "WhenPick: the day (the base's calendar) and the time (the base's clock), each with a small x. Both are optional, a time alone means today. Without script the two native fields. For a script of the app: el.suggest({day, time}) shows what was read from a sentence without posting it, a choice by hand posts it and fires the event whenpick, el.reset() goes back.", typeof(WhenPick))]
    private static IComponent WhenPickExample()
    {
        // show
        return new El(Tag.Div,
            new WhenPick { Id = "example-empty" },
            new WhenPick(new DateOnly(2026, 12, 26), new TimeOnly(18, 0)) { Id = "example-set", DayName = "set_day", TimeName = "set_time" }).Class("stack");
        // end
    }

    [Example("Parts with script", "Clock and open calendar", "ClockPick: the time chooser of Android in the family's look (hour and minute as plates, a face with 24 hours in two rings, then every minute; drag, tap, arrow keys, typed digits) over a real input type=time. Open in a card it writes at once; as a field it opens as a sheet. CalendarPick: the base's calendar standing open, one press sends the form.", typeof(ClockPick), typeof(CalendarPick))]
    private static IComponent ClockPickExample()
    {
        // show
        return new El(Tag.Div,
            new ClockPick("at") { Id = "example-clock" },
            new Form("/base/catalog", new ClockPick("open_at", new TimeOnly(14, 30)) { Id = "example-clock-open", Open = true }) { Layout = "stack" },
            new Form("/base/catalog", new CalendarPick("on", new DateOnly(2026, 12, 29), "whenpick.day_label") { Id = "example-calendar" }) { Layout = "stack" }).Class("stack");
        // end
    }
}
