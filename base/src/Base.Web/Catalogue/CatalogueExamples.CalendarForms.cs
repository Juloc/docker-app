using System.Globalization;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The rows of an entry sheet (decision 946) and the time grid that takes a tap and a drag (decision 947), with a made-up calendar. The same rules as in <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    /// <summary>The made-up entry sheet of the dialog at <c>/base/catalog?sheet=1</c>: long German words, one row with a wrong field.</summary>
    internal static IComponent[] EntrySheet(string action, string when)
    {
        var state = FormState.Failed(
            new Dictionary<string, string> { ["title"] = "Schwimmen mit der ganzen Familie im Hallenbad am Stadtpark", ["place"] = "", ["calendar"] = "sport", ["remind1"] = "10", ["remind2"] = "60", ["remind3"] = "1440", ["repeat"] = "week", ["note"] = "", ["colour"] = "", ["busy"] = "true" },
            new Dictionary<string, string> { ["place"] = "required" }, focus: false);
        return
        [
            new Form(action,
                new FormControl("title", "catalog.entry.field_title", state),
                new DialogCols(
                    [new FoldRows(
                        new FoldRow("catalog.entry.when") { Icon = Ic.Clock, Value = when },
                        new FoldRow("catalog.entry.calendar",
                            new FormSelect("calendar", "catalog.entry.calendar", state, [new Choice("sport", "catalog.entry.sport"), new Choice("family", "catalog.entry.family")], "sport"))
                        { Cat = 5, Value = "Sport", Live = true },
                        new FoldRow("catalog.entry.remind",
                            new FormSelect("remind1", "catalog.entry.remind", state, Reminders, "10"),
                            new FormSelect("remind2", "catalog.entry.remind", state, Reminders, "60"),
                            new FormSelect("remind3", "catalog.entry.remind", state, Reminders, "1440"))
                        { Icon = Ic.Bell, Value = "10 Minuten vorher, 1 Stunde vorher und 1 Tag vorher", Live = true },
                        new FoldRow("catalog.entry.repeat",
                            new FormSelect("repeat", "catalog.entry.repeat", state, [new Choice("", "catalog.entry.repeat_none"), new Choice("week", "catalog.entry.repeat_week"), new Choice("month", "catalog.entry.repeat_month")], "week"))
                        { Icon = Ic.Refresh, Value = "Jede Woche am Dienstag", Live = true })],
                    [new FoldRows(
                        new FoldRow("catalog.entry.place", new FormControl("place", "catalog.entry.place", state))
                        { Icon = Ic.Globe, State = state, Names = ["place"], Live = true },
                        new FoldRow("catalog.entry.note", new FormControl("note", "catalog.entry.note", state, ControlKind.Multiline)) { Icon = Ic.Draft, Live = true },
                        new FoldRow("catalog.entry.attachment") { Icon = Ic.Paperclip },
                        new FoldRow("catalog.entry.colour",
                            new FormSelect("colour", "catalog.entry.colour", state, [new Choice("", "catalog.entry.colour_calendar"), new Choice("blue", "catalog.entry.colour_blue")]),
                            new FormSwitch("busy", "catalog.entry.busy", state, true))
                        { Colour = "#8e24aa", Value = "Farbe des Kalenders · beschäftigt", Live = true })])
                { LateColumns = true }) { Id = "entry-sheet", Layout = "stack" },
        ];
    }

    private static readonly Choice[] Reminders = [new("", "catalog.entry.no_reminder"), new("10", "catalog.entry.min10"), new("60", "catalog.entry.hour1"), new("1440", "catalog.entry.day1")];

    [Example("Calendar", "Entry rows", "The slim foldable rows of an entry form: an icon or a colour mark, a small label, the current value and a chevron; a tap opens the fields. A row with a wrong field after a post is open and says so. With Live the value in the head follows the fields while they are changed. Two groups in DialogCols with LateColumns stand in one column on a phone and in two from 900 px.", typeof(FoldRow), typeof(FoldRows))]
    private static IComponent KitFoldRowExample()
    {
        // show
        var state = FormState.Failed(new Dictionary<string, string> { ["place"] = "" }, new Dictionary<string, string> { ["place"] = "required" }, focus: false);
        return new El(Tag.Div,
            new FoldRows(
                new FoldRow("catalog.entry.calendar",
                    new FormSelect("calendar", "catalog.entry.calendar", state, [new Choice("sport", "catalog.entry.sport"), new Choice("family", "catalog.entry.family")], "sport"))
                { Cat = 5, Value = "Sport", Live = true },
                new FoldRow("catalog.entry.place", new FormControl("place", "catalog.entry.place", state))
                { Icon = Ic.Globe, State = state, Names = ["place"], Live = true },
                new FoldRow("catalog.entry.note", new FormControl("note", "catalog.entry.note", state, ControlKind.Multiline)) { Icon = Ic.Draft, Live = true }),
            new LinkButton("/base/catalog?sheet=1", "catalog.entry.open", ButtonKind.Neutral) { Dialog = true }).Class("stack");
        // end
    }

    [Example("Calendar", "Day, from and to", "The day and the two times of something with a start and an end in one line; All day and Several days are lines of their own with the switch at the right. The end follows the start and keeps the length, past midnight the last day follows. A wrong value is named below the whole line.", typeof(WhenRow))]
    private static IComponent KitWhenRowExample()
    {
        // show
        var wrong = FormState.Failed(new Dictionary<string, string> { ["b.date"] = "2026-12-22", ["b.start"] = "19:00", ["b.end"] = "18:00" }, new Dictionary<string, string> { ["b.end"] = "end_not_after_start" }, focus: false);
        return new El(Tag.Div,
            new Form(Catalogue.Here("hint=when"), new WhenRow(FormState.New()) { Date = "2026-12-22", From = "18:00", To = "19:00" }),
            new Form(Catalogue.Here("hint=when"), new WhenRow(wrong) { Names = new WhenNames("b.date", "b.start", "b.end", "b.endDate", "b.allDay", "b.days") })).Class("stack");
        // end
    }

    [Example("Calendar", "Move and new in a time grid", "A tap on an empty time opens the new entry at that half hour as a dialog (SlotHref). With a mouse, from 900 px, a block with a Move is dragged to another time or day and stretched at its lower edge, in quarters; the server answers the post. Here \"Swim\" is taken, \"Choir\" is refused and \"Team\" asks first. The catalogue keeps nothing.", typeof(SlotHref), typeof(BlockMove), typeof(BlockTimes))]
    private static IComponent KitMoveExample()
    {
        // show
        var monday = new DateOnly(2026, 12, 21);
        var days = Enumerable.Range(0, 7).Select(i => new DayHead(i + 1, 21 + i, i == 2) { Date = monday.AddDays(i) }).ToArray();
        BlockMove Move(string id) => new(Catalogue.Here("hint=move"), id);
        return new WeekGrid("catalog.kp2.week", days, [
            (0, new TimeBlock("Choir", 9 * 60, 90, 6) { Move = Move("no") }),
            (1, new TimeBlock("Team", 10 * 60, 60, 2) { Move = Move("ask") }),
            (2, new TimeBlock("Swim", 12 * 60, 60, 1, "/base/catalog?sheet=1") { Move = Move("yes") }),
            (2, new TimeBlock("Call", 14 * 60, 30, 3) { Move = Move("yes2") }),
            (4, new TimeBlock("Fixed", 11 * 60, 45, 4))])
        { FromHour = 8, ToHour = 18, Now = 11 * 60 + 20, SlotHref = "/base/catalog?slot={date}&at={time}" };
        // end
    }

    [Example("Calendar", "Keyboard shortcuts", "A page names its keys and what each presses: an address, or a control of the page by its id (its normal click, so a dialog link opens its dialog). Press ? for the list, which holds the switch that turns the keys off for you. Nothing acts while you type or a dialog, sheet or menu is open, or with Ctrl, Cmd or Alt held. A menu entry may show its key at its end (on a computer). Without script nothing acts.", typeof(PageKeys), typeof(Shortcut))]
    private static IComponent KitKeysExample()
    {
        // show
        return new El(Tag.Div,
            new LinkButton("/base/catalog?sheet=1", "catalog.keys.new", ButtonKind.Primary) { Dialog = true, Id = "catalog-new", IconName = Ic.Plus },
            new Menu("catalog.keys.menu",
                MenuItem.Link("catalog.keys.today", "/base/catalog?day=today") with { Key = "t" },
                PageKeys.Entry()),
            new PageKeys(
                Shortcut.Go("t", "catalog.keys.today", "/base/catalog?day=today"),
                Shortcut.Go("w", "catalog.keys.week", "/base/catalog?view=week"),
                Shortcut.Press("c", "catalog.keys.new", "catalog-new"),
                Shortcut.Go("left", "catalog.keys.back", "/base/catalog?day=back"),
                Shortcut.Go("right", "catalog.keys.on", "/base/catalog?day=on"))).Class("stack");
        // end
    }

    [Example("Calendar", "Print button", "Opens the browser's print: paper or a PDF, A4 or Letter. A printed page has no menu, bars or buttons, one line on top with the page's name, the app and the date, black on white whatever the scheme; the plates of a calendar keep their colours with an edge; a day, several days, a month and a year take one page. Without script the button is not drawn.", typeof(PrintButton))]
    private static IComponent KitPrintExample()
    {
        // show
        return new PrintButton();
        // end
    }
}
