using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the grouped task list (<c>GroupColumns</c>) and of the optional day and time (<c>WhenPick</c>). Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "Grouped columns of task rows", "GroupColumns: groups of raised rows. From 900 px the groups stand side by side in set-in wells of 270 to 560 px, more than fit scroll sideways; on a phone they stand one under another. A head has a title, quiet words, an avatar, a count, a key to add (which never folds) and a red title for what is late; a group folds and with script stays folded in this browser. The Foot is one quiet full-width well, folded at first. A TaskRow is a TickCell (Calm: one quiet line; Mark: an icon where the ring stands; Dialog: the row opens over the page) with something small at its end.", typeof(GroupColumns), typeof(ColumnGroup), typeof(TaskRow), typeof(TickCell))]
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

    [Example("Records and totals", "An opened task", "TaskSheet: the body of an opened task. Its steps are compact lines with a tick and a small x, its facts are keys in a set-in box (icon, name, value at the right; each leads to its change as a dialog). From 640 px of its own width the facts stand beside the steps, below one under the other.", typeof(TaskSheet), typeof(TaskFact), typeof(TaskStep))]
    private static IComponent TaskSheetExample()
    {
        // show
        static TaskStep Step(string title, bool done = false) => new(title, done, "/base/catalog", done ? "catalog.p7a.tick.undo" : "catalog.p7a.tick.named") { Drop = new PostButton("/base/catalog", "common.close") { Kind = ButtonKind.Quiet, IconName = Ic.X, IconOnly = true } };
        return new TaskSheet([TaskSheet.Steps([Step("Collect the numbers", true), Step("Write a draft"), Step("Send it")])], [
            new TaskFact(Ic.Calendar, "whenpick.day_label", new Text("Today, 24 Dec"), "/base/catalog"),
            new TaskFact(Ic.Clock, "whenpick.time_label", new Text("09:00"), "/base/catalog"),
        ]);
        // end
    }

    [Example("Parts with script", "Optional day and time", "WhenPick: Today, Tomorrow and Weekend (the next Saturday), then the day (the base's calendar) and the time (the browser's own clock field), each with a small x. Both are optional, a time alone means today. Without script the two native fields. For a script of the app: el.suggest({day, time}) shows what was read from a sentence without posting it, a choice by hand posts it and fires the event whenpick, el.reset() goes back.", typeof(WhenPick))]
    private static IComponent WhenPickExample()
    {
        // show
        return new El(Tag.Div,
            new WhenPick { Id = "example-empty" },
            new WhenPick(new DateOnly(2026, 12, 26), new TimeOnly(18, 0)) { Id = "example-set", DayName = "set_day", TimeName = "set_time" }).Class("stack");
        // end
    }
}
