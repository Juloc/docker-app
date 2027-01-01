using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The parts of kit slice 2 (1.4): the interactive parts apps asked for. Each one is server markup that works without script (PAGE-01); script only adds comfort. The moments are fixed, so the demo page stays the same from day to day.
/// The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.
/// </summary>
internal static partial class CatalogueExamples
{
    [Example("Messages", "Install question", "Asks once whether the app shall be installed as a window of its own (decision 970). In a page it is hidden until the browser offers the installation (Chrome and Edge on a computer), and floats at the lower right; the answer is remembered on the device. The desk shows it with DeskFrame.AskInstall; Still shows the card in place, as here.", typeof(InstallAsk))]
    private static IComponent KitInstallExample()
    {
        // show
        return new InstallAsk("Notes") { Still = true };
        // end
    }

    [Example("Messages", "Install key", "The place in the settings where a person installs the app (decision 1174): its picture, its name and the key. The browser's own question comes after the press where it has one; elsewhere the press says how it is done, and on an iPhone or in Safari the way stands there at once. The base shows it on Appearance; the installed window and a window of the hub do not have it.", typeof(InstallKey))]
    private static IComponent KitInstallKeyExample()
    {
        // show
        return new El(Tag.Div,
            new InstallKey("Notes"),
            new InstallKey("Notes") { Apple = true }).Class("stack");
        // end
    }

    [Example("Messages", "Toast with Undo", "A toast in place, with one action at its end. The action is a link, or with HintAction.Post a button in a small form with the session's token: Undo is one tap; a deleted row goes to the bin for 30 days (Bin, AddBinPurge) and the Undo restores it (decision 484). A toast that goes away by itself shows the time left as a ring round its sign, waits while a pointer or a key is on it and goes after about 8 seconds (6 without an action); an error stays until it is closed. The Hint after a redirect is this toast, placed by the page: PageResult.Redirect(to, key, values, new HintAction(\"/list/undo\", \"list.undo\", Post: true)).", typeof(Toast), typeof(HintAction))]
    private static IComponent KitToastExample()
    {
        // show
        return new El(Tag.Div,
            new Toast(new T("catalog.kp2.saved"), new HintAction("/base/catalog", "catalog.kp2.undo", Post: true)) { Icon = "trash", Detail = "Einkauf am Samstag" },
            new Toast(new T("catalog.kp2.failed")) { Tone = "danger" }).Class("stack");
        // end
    }

    [Example("Frame", "Actions that fit their card, and the keys at a row's end", "FitActions: the actions of one thing as keys side by side; below 560 px of the card one \"⋮\" holds them all, so a phone shows one key. RowEnd: the keys at the end of a list row (two answers of a request), at the right where there is room and on a line of their own under the text on a phone. Without script both work (a menu is a details element).", typeof(FitActions), typeof(RowEnd))]
    private static IComponent KitFitActionsExample()
    {
        // show
        return new El(Tag.Div,
            new Card(null, new FitActions("bar.more",
                new FitAction("/base/catalog", "common.edit", Ic.Edit),
                new FitAction("/base/catalog", "common.delete", Ic.Trash, Danger: true))),
            new Card(null, new RowList(new ListRow(new Avatar("Alex"), new Text("Alex asks for Calendar"), new Text("today 09:12"),
                new RowEnd(new LinkButton("/base/catalog", "common.save", ButtonKind.Primary), new LinkButton("/base/catalog", "common.cancel", ButtonKind.Outline)))))).Class("stack");
        // end
    }

    [Example("Frame", "Rows that decide which keys stand", "RowKeys: the main key and further actions at the end of a list row. The width of the row (not of the window) decides how many stand as keys; the rest is in the \"⋯\", and nothing stands in both places. One action is always a key. On a phone: the main key, round, and the \"⋯\" as a sheet with the row's name.", typeof(RowKeys))]
    private static IComponent KitRowKeysExample()
    {
        // show
        const string Here = "/base/catalog";
        return new Card(null, new RowList(
            new ListRow(new Lead(Ic.Globe), new Text("One action"), new Text("Always a key"),
                new RowKeys("One action", MenuItem.Link("table.open", Here, Ic.External))),
            new ListRow(new Lead(Ic.Key), new Text("Two actions"), new Text("The second joins when there is room"),
                new RowKeys("Two actions", MenuItem.Link("table.open", Here, Ic.External), MenuItem.Link("common.edit", Here, Ic.Edit))),
            new ListRow(new Lead(Ic.Shield), new Text("Four actions"), new Text("The dangerous one stays in the menu"),
                new RowKeys("Four actions", MenuItem.Link("table.open", Here, Ic.External), MenuItem.Link("common.edit", Here, Ic.Edit), MenuItem.Link("table.add", Here, Ic.Plus), MenuItem.Link("common.delete", Here, Ic.Trash, danger: true))))) { Flush = true };
        // end
    }

    [Example("Forms", "Date, month and time fields, and a choice of three", "A date, a month and a time of day (ControlKind.Date, Month, Time). A date has the base's own date field (with script: a text to type into in the page's language with a calendar, a popover or a sheet on a phone, keys, the value stays ISO under the same name); a month and a time use the browser's own pickers. Below, a choice of three (any, yes, no) posted as an empty value, 1 or 0; TriState.Parse reads it.", typeof(FormControl), typeof(ControlKind), typeof(TriState))]
    private static IComponent KitPickersExample()
    {
        // show
        var state = FormState.Empty;
        return new El(Tag.Div,
            new FieldPair(
                new FormControl("day", "catalog.kp.date", state, ControlKind.Date, start: "2026-12-04"),
                new FormControl("at", "catalog.kp.time", state, ControlKind.Time, start: "14:30")),
            new FormControl("month", "catalog.kp2.month", state, ControlKind.Month, start: "2026-12"),
            new TriState("late", "catalog.kp2.tri", state, true)).Class("stack");
        // end
    }

    [Example("Forms", "A day to type or to pick, and a range of days", "The date field is a text to type into (24.12.2026, 24.12.26, 24.12., 24122026, 2026-12-24, 24 Dec 2026) with a key that opens the calendar; its title leads to the months and the years, and all three have one size. With limits (Range) nothing outside can be chosen, and a typed day outside, or a text that is no day, stays as typed with a sentence at the field. A range has two texts and one calendar.", typeof(FormControl), typeof(DateRange))]
    private static IComponent KitDatesExample()
    {
        // show
        var state = FormState.Empty;
        return new El(Tag.Div,
            new FormControl("born", "catalog.kp2.born", state, ControlKind.Date).Range("1900-01-01", "2026-12-31"),
            new DateRange("away_from", "away_to", "catalog.kp2.range", "2026-12-24", "2027-01-06")).Class("stack");
        // end
    }

    [Example("Lists", "Apply steps with states", "The steps of a change that is applied to something live: check, apply, verify, roll back. Each has a mark (an empty dot, a ring that turns, a check, a cross) and its state in words. ApplySteps.Progress makes the states from where the run stands; the second list failed at the verify step and rolls back.", typeof(ApplySteps), typeof(ApplyStep), typeof(ApplyState))]
    private static IComponent KitApplyExample()
    {
        // show
        string[] keys = ["catalog.kp2.check", "catalog.kp2.apply", "catalog.kp2.verify"];
        var failed = ApplySteps.Progress(keys, 2, failed: true, rollbackKey: "catalog.kp2.rollback");
        failed[2] = failed[2] with { NoteKey = "catalog.kp2.verify_failed" };
        return new El(Tag.Div,
            new ApplySteps("catalog.kp2.apply_label", ApplySteps.Progress(keys, 1)),
            new ApplySteps("catalog.kp2.apply_label", failed)).Class("stack");
        // end
    }

    [Example("Calendar", "Time rail", "A day as a time rail: the hours at the left, each block a coloured plate as high as it lasts (a quarter of an hour is the step), blocks that overlap side by side, a line where it is now, and an all-day row with plates and a task chip that ticks. A block can be done (pale, a check), skipped (pale, struck) or busy (grey stripes), and carry a small icon and a text after the time. Server markup and style only; a place and a size are classes, so a page writes no style.", typeof(DayRail), typeof(TimeBlock), typeof(BlockState), typeof(AllDayItem), typeof(TimeGrid))]
    private static IComponent KitTimeRailExample()
    {
        // show
        return new DayRail("catalog.kp2.day", [
            new TimeBlock("Stand-up", 8 * 60 + 30, 30, 0, State: BlockState.Done),
            new TimeBlock("Mail check", 9 * 60 + 15, 15, 4),
            new TimeBlock("Send report", 9 * 60 + 30, 15, 1),
            new TimeBlock("Design review", 10 * 60, 90, 6, "/base/catalog", Sub: "Room 2"),
            new TimeBlock("Lunch", 12 * 60 + 30, 45, 2),
            new TimeBlock("Call with Mia", 13 * 60 + 15, 60, 3),
            new TimeBlock("Backup window", 13 * 60 + 30, 90, 5, Mark: "spark"),
            new TimeBlock("Run", 15 * 60, 45, 2, State: BlockState.Skipped),
            new TimeBlock("Sam", 16 * 60, 60, 9, State: BlockState.Busy, Sub: "busy")])
        {
            FromHour = 8, ToHour = 18, Now = 11 * 60 + 20,
            AllDay = [new AllDayItem("Holiday", 1), new AllDayItem("Pay the invoice", 0, "/base/catalog") { TickAction = Here, TickFields = [("id", "7")] }, new AllDayItem("Wrap the gift", 0) { TickAction = Here, TickFields = [("id", "8")], Done = true }],
        };
        // end
    }

    [Example("Calendar", "Week grid and weekday strip", "One to seven days as columns with blocks (the same part for a day, three days and a week; Google's head with the weekday over a round date, today filled in the accent; an all-day row, where an entry over several days (Span) is one bar and, with AllDayMoreHref, \"+n\" leads to the day; a line where it is now), and the strip of the days of one week with a dot for each thing that is due (at most three) and the day chosen, or, where the app marks a day as done, a check in place of the dots; a day with an address is a link, so the choice lives in the address.", typeof(WeekGrid), typeof(DayHead), typeof(AllDayItem), typeof(WeekStrip), typeof(StripDay), typeof(BlockAlert))]
    private static IComponent KitWeekExample()
    {
        // show
        DayHead[] days = [new(1, 30), new(2, 1), new(3, 2), new(4, 3, true), new(5, 4), new(6, 5), new(7, 6)];
        return new El(Tag.Div,
            new WeekStrip("catalog.kp2.week", [
                new StripDay(days[0], 0, false, "/base/catalog"), new StripDay(days[1], 2, false, "/base/catalog"), new StripDay(days[2], 1, false, "/base/catalog"),
                new StripDay(days[3], 3, true, "/base/catalog"), new StripDay(days[4], 5, false, "/base/catalog"), new StripDay(days[5], 0, false, "/base/catalog"), new StripDay(days[6], 1, false, "/base/catalog")]),
            new WeekStrip("catalog.kp2.week", [
                new StripDay(days[0]) { Done = true }, new StripDay(days[1]) { Done = true }, new StripDay(days[2]), new StripDay(days[3], Chosen: true) { Done = true },
                new StripDay(days[4]), new StripDay(days[5]), new StripDay(days[6])]),
            new WeekGrid("catalog.kp2.week", days, [
                (0, new TimeBlock("Stand-up", 9 * 60, 30, 0)), (1, new TimeBlock("Review", 10 * 60, 90, 6) { Edge = 0 }), (2, new TimeBlock("Lunch", 12 * 60, 60, 2)),
                (2, new TimeBlock("Mail check", 9 * 60 + 15, 15, 4)), (2, new TimeBlock("Pay rent", 9 * 60 + 30, 15, 1)),
                (3, new TimeBlock("Planning", 9 * 60 + 30, 120, 4) { Alert = new("catalog.kp2.clash", ("other", "Call")) }), (3, new TimeBlock("Call", 10 * 60, 45, 3)), (4, new TimeBlock("Release", 14 * 60, 90, 5)), (5, new TimeBlock("Run", 8 * 60 + 30, 60, 1, State: BlockState.Done))])
            { FromHour = 8, ToHour = 16, Now = 11 * 60, AllDay = [[new("Conference in the north", 6) { Span = "c", Before = true }], [new("Conference in the north", 6) { Span = "c" }, new("Recycling collection", 7)], [new("Holiday", 1), new("Conference in the north", 6) { Span = "c" }, new("Birthday of Mia", 3) { Edge = 0 }, new("Delivery window", 4), new("Rent due", 9)],
                    [new AllDayItem("Pay the invoice", 0) { TickAction = Here, TickFields = [("id", "7")] }], [new("Winter break for the school", 2) { Span = "w" }], [new("Winter break for the school", 2) { Span = "w" }], [new("Winter break for the school", 2) { Span = "w", After = true }]], AllDayMoreHref = d => "/base/catalog?day=" + d },
            new WeekGrid("catalog.kp2.week", [days[2], days[3], days[4]], [
                (0, new TimeBlock("Lunch", 12 * 60, 60, 2)), (1, new TimeBlock("Planning", 9 * 60 + 30, 120, 4, Mark: "spark")), (2, new TimeBlock("Release", 14 * 60, 90, 5))])
            { FromHour = 8, ToHour = 16, Now = 11 * 60 }).Class("stack");
        // end
    }

    [Example("Calendar", "Calendar bar", "The one-line bar of a calendar: Today, back, forward, the date (which opens a date choice, here as a dialog) and a menu of views. The date has a long wording from 900 px and a short one below; a search button stands before the menu on a wide screen only. Everything stays on one line on a narrow phone, where only the date is cut. Every button is a link, so it works without script.", typeof(CalendarBar), typeof(CalendarToggle))]
    private static IComponent KitCalendarBarExample()
    {
        // show
        MenuItem[] Views(string current) =>
        [
            .. new[] { "day", "three", "week", "month", "year", "overview" }.Select(v => MenuItem.Link("catalog.calbar." + v, "/base/catalog?view=" + v, current: v == current)),
            MenuItem.Separator(),
            MenuItem.Link("catalog.calbar.family", "/base/catalog?family=1", Ic.User),
        ];
        IComponent Search() => new LinkButton("/base/catalog", "catalog.calbar.search", ButtonKind.Quiet) { IconName = Ic.Search, IconOnly = true };
        return new El(Tag.Div,
            new CalendarBar("/base/catalog?day=2026-12-23", "/base/catalog?day=2026-12-14", "/base/catalog?day=2026-12-28",
                "21–27 December 2026 · week 52", "Week 52", "/base/catalog?pick=1", "catalog.calbar.week", Views("week")) { DateDialog = true, Trailing = Search() },
            new CalendarBar("/base/catalog?day=2026-12-23", "/base/catalog?day=2026-12-21", "/base/catalog?day=2027-01-04",
                "28 December 2026 – 3 January 2027 · week 53", "28 Dec – 3 Jan", "/base/catalog?pick=1", "catalog.calbar.overview", Views("overview")) { Trailing = Search() },
            new CalendarBar("/base/catalog?day=2026-12-23", "/base/catalog?day=2026-12-14", "/base/catalog?day=2026-12-28", "21–27 December", "21–27 Dec", null, "catalog.calbar.week")
            {
                Keys = true, Segments = [new NavLink("/base/catalog?view=day", "catalog.calbar.day"), new NavLink("/base/catalog?view=week", "catalog.calbar.week", true), new NavLink("/base/catalog?view=month", "catalog.calbar.month")],
                Trailing = new CalendarToggle("/base/catalog?family=1", "catalog.calbar.family", Ic.HeartLine, true),
            }).Class("stack");
        // end
    }

    [Example("Calendar", "View without an end", "A view that goes on in both directions (Endless), here down with one box for each week; what comes in beside it is a part of its own (EndlessMore). A card with forms of its own swaps itself (SwapCard).", typeof(Endless), typeof(EndlessItem), typeof(EndlessMore), typeof(Stretch), typeof(SwapCard))]
    private static IComponent KitEndlessExample()
    {
        // show
        var week = new Stretch("2026-12-21", "21–27 December 2026", "21–27 Dec", "/base/catalog");
        return new Endless("catalog-endless", "catalog.kp2.week", new EndlessItem(week, new SwapCard(new MediaCard("The Lighthouse", "/base/catalog") { Id = "cat-endless" })));
        // end
    }

    // the releases of the three examples below
    private static ReleaseCard KitRelease(string title, string line, MediaAvailability state, TimeOnly? time = null) => new(title, "/base/catalog") { Line = line, State = state, Time = time };

    private static ReleaseDate KitDate(DateOnly day, params ReleaseCard[] releases) => new(day, releases) { Href = "/base/catalog?view=day", PickHref = "/base/catalog?view=week" };

    [Example("Calendar", "Releases, a week", "A week of releases as a board: those without a time first, then one row per hour, so the same time stands at the same height on every day; a cell shows three cards or two and \"+n more\". On a phone the strip of the seven days with the chosen day below. Every card is one link.", typeof(ReleaseHours), typeof(ReleaseStrip), typeof(ReleaseCard), typeof(ReleaseDate))]
    private static IComponent KitReleaseWeekExample()
    {
        // show
        var monday = new DateOnly(2026, 12, 21);
        ReleaseDate[] week = [
            KitDate(monday, KitRelease("The Lighthouse", "S1 · E5", MediaAvailability.Have, new(17, 30))), KitDate(monday.AddDays(1), KitRelease("Night Train", "Film", MediaAvailability.Searching)),
            KitDate(monday.AddDays(2), KitRelease("Paper Garden", "S2 · E1", MediaAvailability.Requested, new(17, 0))), KitDate(monday.AddDays(3)), KitDate(monday.AddDays(4)), KitDate(monday.AddDays(5)), KitDate(monday.AddDays(6))];
        return new ReleaseHours(week, monday.AddDays(2), monday.AddDays(2));
        // end
    }

    [Example("Calendar", "Releases, a day", "Everything that comes out on one day in the small cards of the week, sorted in roughly by the time, with the mark of now on today; the days stand under each other in an Endless.", typeof(ReleaseDay))]
    private static IComponent KitReleaseDayExample()
    {
        // show
        var day = new DateOnly(2026, 12, 23);
        var date = KitDate(day, KitRelease("Night Train", "Film", MediaAvailability.Upcoming), KitRelease("Paper Garden", "S2 · E1", MediaAvailability.Have, new(15, 0)), KitRelease("The Lighthouse", "S1 · E5", MediaAvailability.Missing, new(19, 30)));
        return new ReleaseDay(date, day) { Now = new(17, 5) };
        // end
    }

    [Example("Calendar", "Releases, a month", "A month of releases: raised days on a set-in board with up to three small tiles each and \"+n more\"; on a phone the first cover of a day, and the chosen day below. The days of the months before and after stand faint in the first and last week.", typeof(ReleaseMonthBoard))]
    private static IComponent KitReleaseMonthExample()
    {
        // show
        var first = new DateOnly(2026, 12, 1);
        var days = Enumerable.Range(-1, 35).Select(i => first.AddDays(i)).Select(d => d.Day == 4       // whole weeks, from Monday, 30 November
            ? KitDate(d, KitRelease("Paper Garden", "S2 · E1", MediaAvailability.Have, new(15, 0)), KitRelease("Night Train", "Film", MediaAvailability.Missing), KitRelease("The Lighthouse", "S1 · E5", MediaAvailability.Requested, new(19, 30)), KitRelease("The Orchard", "Volume 3", MediaAvailability.Have))
            : KitDate(d)).ToArray();
        return new ReleaseMonthBoard(days, first.AddDays(3), first.AddDays(3));
        // end
    }

    [Example("Calendar", "Twelve months of a year", "A year as twelve small months (Google's year view): seven columns of days from the first day of the week, a dot under a day that has entries (with Colours up to three dots in the colours of the entries), today a filled circle in the accent, and every day a link. No script.", typeof(YearMonths))]
    private static IComponent KitYearMonthsExample()
    {
        // show
        HashSet<DateOnly> busy = [new(2026, 1, 6), new(2026, 3, 17), new(2026, 5, 21), new(2026, 12, 3), new(2026, 12, 24), new(2026, 12, 25)];
        var colours = new Dictionary<DateOnly, IReadOnlyList<int>> { [new(2026, 12, 3)] = [0, 3, 2], [new(2026, 12, 8)] = [5], [new(2026, 12, 15)] = [6, 8], [new(2026, 7, 9)] = [1, 4, 7, 0] };
        return new YearMonths("catalog.year.label", 2026, new DateOnly(2026, 12, 3), busy, static day => "/base/catalog?day=" + day.ToString("yyyy-MM-dd")) { Colours = colours };
        // end
    }

    [Example("Calendar", "Agenda (schedule view)", "Google's schedule view: a heading for each month, a row for each day (the weekday over a round date, today filled), its entries at the right. On a wide screen an entry is a row of dot, time and title; on a phone it is a coloured plate. An entry can be done, skipped or busy and carry a small icon; its place has a column of its own (Place). Narrow is the list beside the details of an entry (title first, the Selected one marked); After continues a list loaded later, without card and heading. No script.", typeof(Agenda), typeof(AgendaDay), typeof(AgendaEntry))]
    private static IComponent KitAgendaExample()
    {
        // show
        AgendaDay[] days = [
            new AgendaDay(new DateOnly(2026, 12, 3), [
                new AgendaEntry("Holiday", "all day", 1),
                new AgendaEntry("Stand-up", "08:30–09:00", 0, "/base/catalog", State: BlockState.Done),
                new AgendaEntry("Backup window", "13:30–15:00", 5, "/base/catalog", Mark: "spark"),
                new AgendaEntry("Sam", "16:00–17:00 · busy", 9, State: BlockState.Busy)], "/base/catalog"),
            new AgendaDay(new DateOnly(2026, 12, 24), [new AgendaEntry("Family dinner with everyone", "16:00–19:00", 3, "/base/catalog") { Place = "Community hall, Example Road 2", Selected = true, Edge = 0 }], "/base/catalog"),
            new AgendaDay(new DateOnly(2027, 1, 1), [new AgendaEntry("New year", "all day", 6), new AgendaEntry("Run", "10:00–10:45", 2, State: BlockState.Skipped) { Place = "City park" }], "/base/catalog")];
        var today = new DateOnly(2026, 12, 3);
        return new El(Tag.Div, new Agenda("catalog.agenda.label", today, days), new Agenda("catalog.agenda.label", today, days) { Narrow = true }).Class("stack");
        // end
    }

    [Example("Calendar", "Agenda with entries over several days", "Runs turn the list into a table with two lanes: an entry over several days is one soft band down its rows, its name written vertically once and kept in sight while scrolling. A band too short for its name, and a third one at the same time, is an entry of its first day. Days that only hold bands are one low row. A list that loads more carries the lanes (LanesOf, Lanes) and the band goes on as one.", typeof(Agenda), typeof(AgendaRun))]
    private static IComponent KitAgendaRunsExample()
    {
        // show
        static DateOnly D(int day) => new(2026, 12, day);
        AgendaDay[] days = [
            new AgendaDay(D(21), [new AgendaEntry("Dentist", "10:00–11:00", 2, "/base/catalog")], "/base/catalog"),
            new AgendaDay(D(24), [new AgendaEntry("Family dinner", "18:00–20:00", 3, "/base/catalog")], "/base/catalog"),
            new AgendaDay(D(28), [new AgendaEntry("Run", "08:00–08:45", 2, "/base/catalog")], "/base/catalog")];
        AgendaRun[] runs = [
            new("holiday", "Holiday", "to 6 Jan", 5, D(21), new DateOnly(2027, 1, 6), "/base/catalog"),
            new("visit", "Grandma visits", "24 to 28 Dec", 6, D(24), D(28), "/base/catalog") { Selected = true },
            new("fair", "Trade fair", "29 to 30 Dec", 1, D(29), D(30), "/base/catalog")];
        return new Agenda("catalog.agenda.label", D(21), days) { Runs = runs, RunsFrom = D(21), RunsTo = D(31), Id = "cat-runs" };
        // end
    }

    [Example("Lists", "Week-square year grid", "A year as one square for each week, in five shades by how much there was that week (a habit kept, a backup made), the week of today ringed. The picture is one image for a screen reader.", typeof(YearGrid))]
    private static IComponent KitYearExample()
    {
        // show
        int[] weeks = [0, 3, 5, 5, 2, 0, 7, 8, 8, 6, 4, 0, 1, 2, 5, 6, 7, 3, 0, 0, 4, 6, 8, 8, 5, 3, 2, 0, 1, 4, 6, 7, 8, 5, 2, 0, 3, 5, 6, 4, 2, 7, 8, 6, 3, 1, 0, 2, 4, 5, 6, 0, 0];
        return new Card(null, new YearGrid("catalog.kp2.year", 2026, weeks) { CurrentWeek = 49 });
        // end
    }

    [Example("Lists", "File rows and file tiles", "A file or a folder as a row with a menu of actions at its end , and the same files as tiles in a grid: the thumbnail of an image (Thumb), or the ending of the name on the colour of its kind. The upload field itself is FileDrop, which already takes a dropped file with script and a chosen file without.", typeof(FileRow), typeof(FileTile), typeof(FileGrid))]
    private static IComponent KitFilesExample()
    {
        // show
        MenuItem[] actions = [MenuItem.Link("catalog.kp2.down", "/base/catalog", "download"), MenuItem.Link("catalog.kp2.rename", "/base/catalog", Ic.Edit), MenuItem.Separator(), MenuItem.Post("catalog.kp2.delete", Here, Ic.Trash, true)];
        return new El(Tag.Div,
            new Card("catalog.kp2.files", new RowList(
                new FileRow("Photos", "12 items", true, actions),
                new FileRow("report-2026.pdf", "2.4 MB · yesterday", false, actions),
                new FileRow("backup.tar.gz", "812 MB · 3 days ago", false, actions))),
            new FileGrid("catalog.kp2.tiles",
                new FileTile("Photos", "12 items") { Folder = true, Href = "/base/catalog" },
                new FileTile("report-2026.pdf", "2.4 MB") { Ending = FileTile.EndingOf("report-2026.pdf"), Cat = 8, Href = "/base/catalog" },
                new FileTile("backup.tar.gz", "812 MB") { Ending = "GZ", Cat = 1 },
                new FileTile("notes.txt", "3 KB") { Ending = "TXT", Cat = 4 })).Class("stack");
        // end
    }

    [Example("Lists", "File lines", "Files and folders as the lines of one list, for a window that opens or saves: a picture (folder, thumbnail, the ending of the name on its kind's colour, or an icon), a name, a second line (words, a size and a moment) and one end: a link, a check box, a radio, a radio with a field (a new folder) or nothing. A tap anywhere on a line chooses it. Under a field label with LabelKey. The list is in the rows look in every app.", typeof(FileLines), typeof(FileLine))]
    private static IComponent KitFileLinesExample()
    {
        // show
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        return new El(Tag.Div,
            new Card(null, new FileLines(
                new FileLine(LinePicture.Folder, new Text("Photos"), LineEnd.Link("/base/catalog")),
                new FileLine(LinePicture.File("report-2026.pdf"), new Text("report-2026.pdf"), LineEnd.Check("p", "/report-2026.pdf", true)) { Size = 2_400_000, At = at },
                new FileLine(LinePicture.File("notes.txt"), new Text("notes.txt")) { Sub = new Say("catalog.kp2.from", ("name", "Notes")), Size = 3_000 })),
            new Card(null, new FileLines(
                new FileLine(LinePicture.Of(Ic.Folder), new T("catalog.kp2.this_folder"), LineEnd.Radio("dest", "here", true)) { Sub = new Text("/Documents") },
                new FileLine(LinePicture.Of(Ic.Plus), new T("catalog.kp2.new_folder"), LineEnd.Radio("dest", "new", false, new LineField("newdir", "catalog.kp2.new_folder_name"))))
                { LabelKey = "catalog.kp2.folder" })).Class("stack");
        // end
    }

    [Example("Frame", "Page inside another app's dialog", "The frame of a page that another app shows inside a dialog: the body scrolls, the foot stays at the bottom with its buttons at the right, and no shell or padding of the door stands around it (page.Door().Add). Post makes body and foot one form; Data gives the page's script its data attributes, encoded.", typeof(EmbeddedPage))]
    private static IComponent KitEmbeddedPageExample()
    {
        // show
        return new EmbeddedPage(
            [new FileLines(new FileLine(LinePicture.File("floor-plan.pdf"), new Text("floor-plan.pdf"), LineEnd.Check("f", "1")) { Size = 812_000 })],
            new Button("catalog.kp2.cancel", ButtonKind.Quiet), new Button("catalog.kp2.choose", ButtonKind.Primary))
        { Data = new Dictionary<string, string> { ["pick"] = "demo" } };
        // end
    }

    [Example("Lists", "Attachments", "The files that belong to something of an app (decision 407): a dense list of the files of one owner key, each with a menu (open for a picture or a PDF, download, share by link, delete), and under it the upload field. It is links and forms of the file part, so it works without script; with script the field takes dropped files. A page passes it what the service ListFiles gave (one call) and the page to come back to; put it in a Card. The links here lead nowhere: the catalogue has no files.", typeof(Attachments), typeof(AttachmentEntry), typeof(AttachmentMeta), typeof(FileMenu))]
    private static IComponent KitAttachmentsExample()
    {
        // show
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        AttachmentEntry[] files =
        [
            new(Guid.Parse("00000000-0000-7000-8000-00000000a001"), "floor-plan.pdf", 2_400_000, "application/pdf", now.AddDays(-1), Links: 1),
            new(Guid.Parse("00000000-0000-7000-8000-00000000a002"), "front.png", 812_000, "image/png", now.AddDays(-3)),
        ];
        return new Card("catalog.kp2.attachments", new Attachments("catalog:demo", files, "/base/catalog") { Id = "attach-demo", Thumbs = false });
        // end
    }

    [Example("Lists", "Log", "A log: lines in a fixed-width face on a dark ground, the level of each in a colour and in its word (debug, info, warn, error). It is a log region that does not announce itself. The lines are written by the server; a stream that follows by itself is the live feed.", typeof(LogView), typeof(LogLine))]
    private static IComponent KitLogExample()
    {
        // show
        return new LogView("catalog.kp2.log", [
            new LogLine("info", "proxy started on :443", "14:02:11"),
            new LogLine("debug", "loaded 4 sites from the config", "14:02:11"),
            new LogLine("warn", "certificate for files.example.com expires in 9 days", "14:02:12"),
            new LogLine("info", "GET /app 200 12ms", "14:02:15"),
            new LogLine("error", "upstream 192.0.2.7:8080 refused the connection, retrying in 5 s", "14:02:19")]);
        // end
    }

    [Example("Lists", "Terminal and remote desktop screens", "The frame of a terminal and of a remote desktop: a title bar with the state of the connection in words (a pulsing amber dot while it connects, green, red when lost), the screen, and the bar of extra keys a phone lacks (buttons with data-key for the app's script). The frame is markup and style; the app's script talks to the machine and draws the screen.", typeof(TerminalScreen), typeof(RemoteScreen), typeof(ConnectionState))]
    private static IComponent KitScreensExample()
    {
        // show
        return new El(Tag.Div,
            new TerminalScreen("admin@server-1: ~", ConnectionState.Connected, ["$ docker ps", "CONTAINER ID   IMAGE    STATUS", "3f2a9c1d7b10   proxy    Up 3 days", "$"]),
            new RemoteScreen("Desktop of server-1", ConnectionState.Connecting),
            new RemoteScreen("Desktop of server-2", ConnectionState.Lost)).Class("stack");
        // end
    }

    [Example("Forms", "Country list", "Countries to choose from, a row each with its flag, name and code and a check box. The boxes share one name; CountryList.Read takes the ticked codes of the countries that were offered. The flag is made of the two letters of the code.", typeof(CountryList), typeof(Country))]
    private static IComponent KitCountriesExample()
    {
        // show
        return new CountryList("blocked", "catalog.kp2.countries", [
            new Country("DE", "Germany"), new Country("FR", "France", true), new Country("IT", "Italy"), new Country("JP", "Japan"),
            new Country("NL", "Netherlands", true), new Country("SE", "Sweden"), new Country("US", "United States")]);
        // end
    }
}
