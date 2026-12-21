using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The parts of kit slice 2 (1.4): the interactive parts apps asked for. Each one is server markup that works without script (PAGE-01); script only adds comfort. The moments are fixed, so the demo page stays the same from day to day.
/// The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.
/// </summary>
internal static partial class CatalogueExamples
{
    [Example("Messages", "Toast with Undo", "A toast in place, with one action at its end. The action is a link, or with HintAction.Post a button in a small form with the session's token: Undo is one tap; a deleted row goes to the bin for 30 days (Bin, AddBinPurge) and the Undo restores it (decision 484). The toast waits while a pointer or a key is on it and goes after about 8 seconds. The Hint after a redirect is this toast, placed by the page: PageResult.Redirect(to, key, values, new HintAction(\"/list/undo\", \"list.undo\", Post: true)).", typeof(Toast), typeof(HintAction))]
    private static IComponent KitToastExample()
    {
        // show
        return new El(Tag.Div,
            new Toast(new T("catalog.kp2.saved"), new HintAction("/base/catalog", "catalog.kp2.undo", Post: true)),
            new Toast(new T("catalog.kp2.failed")) { Tone = "danger" }).Class("stack");
        // end
    }

    [Example("Forms", "Date, month and time fields, and a choice of three", "A date, a month and a time of day (ControlKind.Date, Month, Time). A date has the base's own date picker (with script: the day in the page's language with a calendar icon, a month calendar as a popover or a sheet on a phone, keys, the value stays ISO under the same name); a month and a time use the browser's own pickers. Below, a choice of three (any, yes, no) posted as an empty value, 1 or 0; TriState.Parse reads it.", typeof(FormControl), typeof(ControlKind), typeof(TriState))]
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

    [Example("Lists", "Time rail", "A day as a time rail: the hours at the left, each block as high as it lasts (a quarter of an hour is the step), blocks that overlap side by side, and a line where it is now. Server markup and style only; a place and a size are classes, so a page writes no style.", typeof(DayRail), typeof(TimeBlock), typeof(TimeGrid))]
    private static IComponent KitTimeRailExample()
    {
        // show
        return new DayRail("catalog.kp2.day", [
            new TimeBlock("Stand-up", 9 * 60, 15, 0),
            new TimeBlock("Design review", 10 * 60, 90, 6, "/base/catalog"),
            new TimeBlock("Lunch", 12 * 60 + 30, 45, 2),
            new TimeBlock("Call with Mia", 13 * 60 + 15, 60, 3),
            new TimeBlock("Backup window", 13 * 60 + 30, 90, 5),
            new TimeBlock("Planning", 16 * 60, 60, 4)])
        { FromHour = 8, ToHour = 18, Now = 11 * 60 + 20 };
        // end
    }

    [Example("Lists", "Week grid and weekday strip", "A week as seven columns with blocks (today in the colour of the accent, a line where it is now), and the strip of the days of one week with a dot for each thing that is due (at most three) and the day chosen; a day with an address is a link, so the choice lives in the address.", typeof(WeekGrid), typeof(DayHead), typeof(WeekStrip), typeof(StripDay))]
    private static IComponent KitWeekExample()
    {
        // show
        DayHead[] days = [new(1, 30), new(2, 1), new(3, 2), new(4, 3, true), new(5, 4), new(6, 5), new(7, 6)];
        return new El(Tag.Div,
            new WeekStrip("catalog.kp2.week", [
                new StripDay(days[0], 0, false, "/base/catalog"), new StripDay(days[1], 2, false, "/base/catalog"), new StripDay(days[2], 1, false, "/base/catalog"),
                new StripDay(days[3], 3, true, "/base/catalog"), new StripDay(days[4], 5, false, "/base/catalog"), new StripDay(days[5], 0, false, "/base/catalog"), new StripDay(days[6], 1, false, "/base/catalog")]),
            new WeekGrid("catalog.kp2.week", days, [
                (0, new TimeBlock("Stand-up", 9 * 60, 30, 0)), (1, new TimeBlock("Review", 10 * 60, 90, 6)), (2, new TimeBlock("Lunch", 12 * 60, 60, 2)),
                (3, new TimeBlock("Planning", 9 * 60 + 30, 120, 4)), (3, new TimeBlock("Call", 10 * 60, 45, 3)), (4, new TimeBlock("Release", 14 * 60, 90, 5)), (5, new TimeBlock("Run", 8 * 60 + 30, 60, 1))])
            { FromHour = 8, ToHour = 16, Now = 11 * 60 }).Class("stack");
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
