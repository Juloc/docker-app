using System.Globalization;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Catalogue;

/// <summary>
/// The examples of step 7b of the kit: the chart, the live feed, the day list, the category picker, the side panel and the file drop. Each is a server component with a working first state; the script adds only what
/// a live view needs. The class is partial so each step's examples stand in a file of their own; the code shown under an example is cut from this file as from the other.
/// </summary>
internal static partial class CatalogueExamples
{
    // ---- Parts with script (step 7b) ----

    [Example("Parts with script", "Chart", "A stacked area chart drawn on the server: smooth layers in the category colours (or a tone: ok, warn, danger, as the third layer here, and neutral for a series that is neither good nor bad, the last one), three guide lines with their numbers (four round steps, whole numbers for counts), an axis, a legend and a sentence and a hidden table for a screen reader. The title of a tip is a text key with values (ChartPoint.TitleKey and TitleValues), so it follows the person's language. With script a dark tip with every value follows the pointer, a tap and the arrow keys, and the keys of the legend become buttons that hide or show a layer (the scale stays, the table keeps every value). Without script that is the whole chart and the legend is plain text.", typeof(Chart), typeof(ChartSeries), typeof(ChartPoint))]
    private static IComponent ChartExample()
    {
        // show
        string[] months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
        double[][] values =
        [
            [820, 340, 120], [820, 310, 160], [820, 360, 90], [830, 420, 210], [830, 390, 140], [830, 450, 80],
            [830, 480, 260], [830, 430, 190], [840, 400, 150], [840, 460, 120], [840, 520, 310], [840, 610, 380],
        ];
        var points = new ChartPoint[months.Length];
        for (var i = 0; i < months.Length; i++) points[i] = new ChartPoint(months[i], [.. values[i], 60 + i * 8]) { TitleKey = "catalog.live.chart.month", TitleValues = [("month", months[i]), ("year", "2026")] };
        return new Chart("catalog-chart", [ChartSeries.Keyed("catalog.live.chart.rent"), new("Food"), new("Fun", Tone: "danger"), new("Other", Tone: "neutral")], points) { TitleKey = "catalog.live.chart.title" };
        // end
    }

    [Example("Parts with script", "Chart bars", "The same chart as bars (Kind = ChartKind.Bars): a group of vertical bars per point, one bar per series side by side (months of this year against last year), drawn on the server in the series' colours. The scale is the highest single value, not the sum; the legend, the tip, Format and Height work as on the area chart. Without script it is the whole chart.", typeof(Chart), typeof(ChartKind), typeof(ChartMath))]
    private static IComponent ChartBarsExample()
    {
        // show
        string[] months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun"];
        double[][] values = [[120, 90], [140, 110], [95, 130], [180, 150], [160, 170], [210, 160]];
        var points = new ChartPoint[months.Length];
        for (var i = 0; i < months.Length; i++) points[i] = new ChartPoint(months[i], values[i]);
        return new Chart("catalog-chart-bars", [new ChartSeries("2026", 1), new ChartSeries("2025", Tone: "neutral")], points) { Kind = ChartKind.Bars, Height = 160 };
        // end
    }

    [Example("Parts with script", "Chart horizontal bars", "One row per point with a bar per series (Kind = ChartKind.BarsHorizontal): the names of the rows stand at the left, the values under the bars. Good for a ranking or long names; the height is the plot's usual Height, so give a chart with many rows more of it.", typeof(Chart), typeof(ChartKind))]
    private static IComponent ChartBarsHorizontalExample()
    {
        // show
        string[] names = ["Files", "Notes", "Calendar", "Photos"];
        double[][] values = [[42, 30], [18, 24], [35, 12], [60, 55]];
        var points = new ChartPoint[names.Length];
        for (var i = 0; i < names.Length; i++) points[i] = new ChartPoint(names[i], values[i]);
        return new Chart("catalog-chart-bars-h", [new ChartSeries("This month", 0), new ChartSeries("Last month", Tone: "neutral")], points) { Kind = ChartKind.BarsHorizontal, Height = 190 };
        // end
    }

    [Example("Parts with script", "Live feed", "Rows with a colour dot, the newest first. The server writes the first rows, so without script it is a plain list. With a Stream (the address of a server-sent event stream of the app, whose events are one row each, written with LiveFeed.Row) and script the element follows it, a button pauses it and counts the rows that wait. This example has no stream, so it shows the plain state.", typeof(LiveFeed), typeof(FeedItem), typeof(FeedTone))]
    private static IComponent LiveFeedExample()
    {
        // show
        var day = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        FeedItem[] items =
        [
            new(Base.Ui.Words.Data("Backup finished"), FeedTone.Ok, Sub: Base.Ui.Words.Join(" · ", Base.Ui.Words.Data("12 files"), Base.Ui.Words.Data("3.4 MB")), At: day.AddHours(10).AddMinutes(42), Href: "/base/catalog", MarkKey: "catalog.live.feed.new"),
            new("Disk almost full", FeedTone.Warn, Sub: "91 % of 40 GB used", At: day.AddHours(10).AddMinutes(31)),
            new("Sign-in from a new device", FeedTone.Info, At: day.AddHours(10).AddMinutes(12), Meta: "192.0.2.17"),
            new("Update failed", FeedTone.Danger, Sub: "The package source did not answer", At: day.AddHours(9).AddMinutes(58)),
            new("Idle", FeedTone.Muted, At: day.AddHours(9).AddMinutes(0)),
        ];
        return new LiveFeed("catalog.live.feed.label", items) { TitleKey = "catalog.live.feed.title" };
        // a feed that follows events: new LiveFeed(label, items) { Stream = "/events" } and, in the stream, data: <the markup of LiveFeed.Row(texts, item)>
        // end
    }

    [Example("Parts with script", "Live log", "The log (LogView) with a bar: the title and the download of the whole log (DownloadHref, a plain link). With a Stream and script it appends each event log ({t, text, level}, LiveHub.PublishLog) at the bottom and scrolls along only while it stands at the bottom; the bar gets a search that filters the lines, a switch for the times (kept in this browser) and pause, which counts the lines that wait. This example has no stream, so it shows the plain state.", typeof(LiveLog))]
    private static IComponent LiveLogExample()
    {
        // show
        LogLine[] lines =
        [
            new("info", "proxy started on :443", "14:02:11"),
            new("warn", "certificate for files.example.com expires in 9 days", "14:02:12"),
            new("info", "GET /app 200 12ms", "14:02:15"),
            new("error", "upstream 192.0.2.7:8080 refused the connection, retrying in 5 s", "14:02:19"),
        ];
        return new LiveLog("catalog.live.log.label", lines) { TitleKey = "catalog.live.log.title", DownloadHref = "/base/catalog" };
        // a log that follows events: new LiveLog(label, lines) { Stream = "/api/live/x", DownloadHref = "/x/log.txt" } and, on the server, live.PublishLog(topic, text, "14:02:20", "warn")
        // end
    }

    [Example("Parts with script", "Live region", "A piece of the page that is asked for again when the live stream names it. The page writes the piece as it is at load, so without script that is the page. With script the element follows the page's stream (one connection per address, shared with a live feed) and, when the event region names it (LiveHub.PublishRegion), asks the part again, keeps what is equal, replaces what changed and glows; it never empties itself, so nothing moves. This example has no stream, so it shows the plain state.", typeof(LiveRegion))]
    private static IComponent LiveRegionExample()
    {
        // show
        return new LiveRegion("tiles", "/base/catalog", null,
            new El(Tag.Div, new NumberBox(Ic.Clock, 12, "catalog.live.region.open"), new NumberBox(Ic.Check, 40, "catalog.live.region.done")).Class("cat-grid"));
        // a page with a stream: new LiveRegion("tiles", "/parts/tiles", "/api/live/overview", <the part's own components>), and a write publishes hub.PublishRegion(topic, "tiles")
        // end
    }

    [Example("Parts with script", "Job panel", "What a long job looks like on its page: the step in words, n of m with a bar, the way on when it is done, the reason and \"try again\" when it failed, and a way to start again when it is gone (JobPanel, decision 679). Inside JobPanel.Region it follows the app's stream and the page reloads itself when the job is done; without script a refresh every 3 seconds does the same. The registry of jobs and the step texts (StepPrefix + step) are the app's; these examples use made-up steps.", typeof(JobPanel), typeof(JobProgress), typeof(NoScriptRefresh))]
    private static IComponent JobPanels()
    {
        // show
        return new El(Tag.Div,
            new JobPanel(new JobProgress("running", "copy", 3, 5, null), "/base/catalog", "/base/catalog") { StepPrefix = "catalog.job.step." },
            new JobPanel(new JobProgress("running", "check", 0, 0, null), "/base/catalog", "/base/catalog") { StepPrefix = "catalog.job.step." },
            new JobPanel(new JobProgress("done", null, 5, 5, null), "/base/catalog", "/base/catalog"),
            new JobPanel(new JobProgress("failed", null, 2, 5, null), "/base/catalog", "/base/catalog"),
            new JobPanel(null, "/base/catalog", "/base/catalog")).Class("stack");
        // a page with a stream: JobPanel.Region("job", "/jobs/panel?job=" + id, "/api/live/jobs", progress, "/result", "/start"), and the app's registry publishes hub.PublishRegion(topic, "job") when a step moves
        // end
    }

    [Example("Parts with script", "Job with steps", "A job with steps that survives a restart (JobPanel with a StepJobView, decision 785): the steps with their state, ONE bar from the real part-progress of the steps (a step that has done 40 of 100 counts 40 %, a step that took longer weighs more), and, while the app is away, the line \"{what} – back in about N s\" with a running clock while the bar stands still. With script the panel asks the app's part by itself from its last seq (long poll, every 2 seconds again during a gap or after a lost connection) and continues exactly where the job is; when the job ended the page reads itself again: green when it is ok, the reason when it failed (the app adds its own way-back button below). The store is JobRuns (steps, progress, gap, end; all in the database) and the hub follows the same runs at GET /api/jobs/v1 with the scope jobs. The panels below are made-up states (Live = false) and do not poll.", typeof(JobPanel), typeof(StepJobView), typeof(JobEvent), typeof(JobStepDef))]
    private static IComponent JobWithSteps()
    {
        // show
        static StepJobView Run(params JobEvent[] events)
        {
            var view = new StepJobView([new("pull", 3), new("stop", 1), new("restart", 1), new("verify", 1)]);
            foreach (var e in events) view.Apply(e);
            return view;
        }
        var t = new DateTimeOffset(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);   // a made-up time: the panels are demo states
        JobEvent Pull(long seq) => new(seq, t, "step", "pull", "running");
        JobEvent Done(long seq, string step) => new(seq, t, "step", step, "done");
        // a step runs and says how far it is: the bar is the weighted share of all steps
        var running = Run(Pull(1), new(2, t, "progress", "pull", Done: 40, Total: 100, Unit: "MB"));
        // the app announced its restart: the line counts down by itself, the bar stands still
        var gap = Run(Pull(1), Done(2, "pull"), new(3, t, "step", "restart", "running"), new(4, t, "gap", GapWhat: "Calendar restarts", GapSeconds: 20));
        var ok = Run(Pull(1), Done(2, "pull"), Done(3, "stop"), Done(4, "restart"), Done(5, "verify"), new(6, t, "end", Outcome: "ok"));
        var failed = Run(Pull(1), new(2, t, "step", "pull", "failed"), new(3, t, "end", Outcome: "pull_failed"));
        return new El(Tag.Div,
            new JobPanel(running, "/base/catalog/job-demo") { StepPrefix = "catalog.job.s.", Live = false },
            new JobPanel(gap, "/base/catalog/job-demo") { StepPrefix = "catalog.job.s.", Live = false },
            new JobPanel(ok, "/base/catalog/job-demo") { StepPrefix = "catalog.job.s.", Live = false },
            new JobPanel(failed, "/base/catalog/job-demo") { StepPrefix = "catalog.job.s.", Live = false }).Class("stack");
        // in an app: var id = await runs.StartAsync("update", "Update Calendar", [new("pull", 3), new("stop"), new("restart"), new("verify")]);  await runs.ProgressAsync(id, "pull", 40, 100, "MB");  await runs.GapAsync(id, "Calendar restarts", 20);  await runs.EndAsync(id);
        // and the page: var (run, view) = (await runs.ReadViewAsync(id))!;  new JobPanel(view, "/jobs/events?job=" + id);  with the app's part answering  await runs.WriteAnswerAsync(ctx, id)  after it checked that the person may see the run
        // end
    }

    [Example("Parts with script", "Wake a sleeping resource", "The question before a step that needs a machine that is asleep, and its progress (WakeAsk, decision 734): a blocking dialog with the sentence of what lies there, the facts, \"cancel\" (quiet), an optional \"wait\" choice and the main action, which is a normal form post with the form's token. After the post the app writes WakeAsk.Waking: the steps (done, now, open), the seconds against the estimate, and \"close\". With script the part asks the status address (GET, JSON {state, step, readyInSeconds, error?}) every 3 seconds while the dialog is open, goes on when it is ready and shows the error text of the code (err.<code> of the app's texts) when it failed; without script a refresh link does it. The words are the app's (texts or keys); these examples use made-up data.", typeof(WakeAsk), typeof(WakeStep), typeof(WakeWord))]
    private static IComponent WakeAskExample()
    {
        // show
        return new El(Tag.Div,
            new WakeAsk(WakeWord.Key("catalog.wake.title"), WakeWord.Key("catalog.wake.what"),
                [(WakeWord.Key("catalog.wake.f_time"), WakeWord.Key("catalog.wake.v_time")), (WakeWord.Key("catalog.wake.f_awake"), WakeWord.Key("catalog.wake.v_awake")), (WakeWord.Key("catalog.wake.f_next"), WakeWord.Key("catalog.wake.v_next"))],
                WakeWord.Key("catalog.wake.main"), "/base/catalog", "/base/catalog") { WaitText = WakeWord.Key("catalog.wake.wait"), WaitAction = "/base/catalog", Id = "wake-ask-form" },
            WakeAsk.Waking(WakeWord.Key("catalog.wake.title"),
                [new WakeStep("signal", WakeWord.Key("catalog.wake.s_signal"), ApplyState.Done), new WakeStep("answers", WakeWord.Key("catalog.wake.s_answers"), ApplyState.Running), new WakeStep("share", WakeWord.Key("catalog.wake.s_share"))],
                42, 120, "/base/catalog/wake-status", "/base/catalog", "/base/catalog", "/base/catalog", ["wake_unreachable"])).Class("stack");
        // the app's status address answers {"state":"waking","step":"answers","readyInSeconds":70}, then {"state":"ready"} or {"state":"error","error":"wake_unreachable"}
        // end
    }

    private sealed record Spend(Guid Id, DateOnly Day, string Name, string Place, decimal Amount);

    // the example's own "today" (made-up data; an app takes it from its TimeProvider in the person's zone)
    internal static readonly DateOnly Today = new(2026, 11, 30);

    private static Spend[] Spending(int firstDay, int lastDay)
    {
        string[] names = ["Groceries", "Train ticket", "Coffee", "Rent", "Book", "Pharmacy", "Cinema", "Fuel", "Bakery", "Gift"];
        string[] places = ["Corner market", "Rail company", "Station kiosk", "Landlord", "Book shop", "Pharmacy", "Cinema", "Fuel station", "Bakery", "Gift shop"];
        var rows = new List<Spend>();
        for (var d = firstDay; d <= lastDay; d++)
            for (var k = 0; k < 2 + d % 2; k++)
            {
                var n = (d * 3 + k) % names.Length;
                rows.Add(new Spend(new Guid(d, (short)k, 0, 0, 0, 0, 0, 0, 0, 0, 0), Today.AddDays(-d), names[n], places[n], -Math.Round(3.4m + (d * 7 + k * 11) % 58 + n * 1.35m, 2)));
            }
        return [.. rows];
    }

    private static string Money(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    [Example("Parts with script", "Day list", "Rows grouped by day, written straight into the buffer: every day is a card whose band (the day, its sum) sticks under the top bar. Without script 'Earlier days' is a real link with a cursor in its address; with script the earlier days load in place when the end comes near (through a Part, which answers days as a fragment) and the place is kept. Choosing rows is the plain form of the table: a check box in every row; with script the boxes appear after Select and a bar shows the count.", typeof(DayList<>), typeof(DayMore), typeof(TableSelection<>))]
    private static IComponent DayListExample()
    {
        // show
        var rows = Spending(0, 3);
        return new DayList<Spend>(rows, static r => r.Day, "catalog.live.days.label", static (ref Html h, Spend r) => h.Text(r.Name))
        {
            Sub = static (ref Html h, Spend r) => h.Text(r.Place),
            Amount = static (ref Html h, Spend r) => h.Text(Money(r.Amount)),
            DayValue = static (ref Html h, IReadOnlyList<Spend> all, int from, int count) =>
            {
                var sum = 0m;
                for (var i = from; i < from + count; i++) sum += all[i].Amount;
                h.Text(Money(sum));
            },
            Link = static (ref Html h, Spend r) => h.SetUrl(Attr.Href, "/base/catalog?spend=", r.Id),
            Today = Today,
            Earlier = new DayMore("/base/catalog/days", Part: "/base/catalog/days"),
            Selectable = static r => r.Place != "Landlord",      // the rent is only expected: a line with a link and no box
            Selection = new TableSelection<Spend>(Here, "spend", static (ref Html h, Spend r) => h.SetValue(Attr.Value, r.Id), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
        };
        // the part that answers the earlier days: a class with [Part(route, permission)] whose Define returns the same list with Fragment = true (see CatalogueDaysPart)
        // end
    }

    [Example("Parts with script", "Day list without a date", "Rows that have no day (Undated) form a last group 'No date' at the end of the list, after the oldest day. The list's own Select button is left out (SelectInBar) and the page puts a DaySelectButton into its action bar; with script it starts choosing as the list's own button does (here the bar is held in its box). Without script the button is not shown and the plain form works as before.", typeof(DaySelectButton))]
    private static IComponent DayListInBarExample()
    {
        // show
        var rows = new List<Spend>(Spending(0, 1)) { new(new Guid(99, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), default, "Insurance (date open)", "Agency", -41.00m) };
        return new El(Tag.Div,
            new DayList<Spend>(rows, static r => r.Day, "catalog.live.days.label", static (ref Html h, Spend r) => h.Text(r.Name))
            {
                Sub = static (ref Html h, Spend r) => h.Text(r.Place),
                Amount = static (ref Html h, Spend r) => h.Text(Money(r.Amount)),
                Today = Today,
                Id = "days-bar",
                Undated = static r => r.Day == default,
                SelectInBar = true,
                Selection = new TableSelection<Spend>(Here, "spend-bar", static (ref Html h, Spend r) => h.SetValue(Attr.Value, r.Id), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
            },
            new ActionBar(null, null, new DaySelectButton("days-bar"), new LinkButton("/base/catalog", "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Check }));
        // end
    }

    [Example("Parts with script", "Category picker", "A page: a search field, the latest used as chips, then the tree (a root and its children, each with its round mark), 'No category' first, 'New category' last as a link. Every row is a real radio button (one choice) or check box (several) in a plain form, so it works without script; the search is a plain GET, and its answer is the flat list of matches with the parent in grey (the second one). With script the tree narrows as you type, a single choice is finished by choosing, a root ticks its children and can be folded. The latest used come from the app, not from the browser.", typeof(CategoryPicker), typeof(PickerItem))]
    private static IComponent CategoryPickerExample()
    {
        // show
        PickerItem[] items =
        [
            new("food", "Food", Colour: 2, Icon: "cart"),
            new("groceries", "Groceries", "food", 2, "cart"),
            new("bakery", "Bakery", "food", 2, "fork"),
            new("home", "Home", Colour: 0, Icon: "house-loan"),
            new("rent", "Rent", "home", 0, "house-loan"),
            new("energy", "Energy", "home", 0, "bolt"),
            new("transport", "Transport", Colour: 4, Icon: "bus"),
            new("fuel", "Fuel", "transport", 4, "fuel"),
            new("fun", "Fun", Colour: 6, Icon: "ticket"),
        ];
        return new El(Tag.Div,
            new CategoryPicker("/base/catalog", "category", items) { SearchAction = "/base/catalog", Fields = [("tx", "42")], Value = "bakery", Recent = ["bakery", "fuel", "rent"], NewHref = "/base/catalog", CancelHref = "/base/catalog" },
            new CategoryPicker("/base/catalog", "several", items) { SearchAction = "/base/catalog", Query = "ba", Multiple = true, Selected = ["bakery"], AlwaysKey = "catalog.live.picker.always" }).Class("stack");
        // end
    }

    [Example("Parts with script", "Side panel", "A page first: the address opens the panel and its close link is the address without it. On a wide screen it is docked at the right and the page narrows beside it; on a phone it is a full sheet over the page with a back arrow. With script it takes the focus and Escape closes it. Here it is held in its box (Held), which a page never sets.", typeof(SidePanel))]
    private static IComponent SidePanelExample()
    {
        // show
        return new SidePanel("/base/catalog", new El(Tag.P, new T("catalog.live.panel.text")))
        {
            TitleKey = "catalog.live.panel.title",
            Foot = new El(Tag.P, new T("catalog.live.panel.foot")).Class("muted"),
            Held = true,
        };
        // end
    }

    [Example("Parts with script", "File drop", "A real file input in a real form (multipart, the session's token first), so it works without script. With script the field takes dropped files (it lights up while you drag over it), a button opens the chooser, the chosen files are listed with their sizes and can be removed, and a file that does not fit is refused in words. This form posts to the catalogue, whose body limit is 64 KiB: an upload page needs a larger MaxBody and reads c.Request.Form.Files. Folder chooses a whole folder: each file arrives with its path inside it, and UploadPaths.Read checks them (no .. , no absolute path, no backslash, no control characters, caps on depth, count and bytes). FilesAndFolder is one box with two choosers (files, folder) that also takes a dropped folder, each file arriving with its path inside it; SendOnChoose posts the form as soon as something is chosen or dropped (the button stays without script). Capture (\"environment\" or \"user\", with Accept = \"image/*\") makes a phone open its camera for a picture instead of the chooser.", typeof(FileDrop), typeof(UploadPaths))]
    private static IComponent FileDropExample()
    {
        // show
        return new El(Tag.Div,
            new FileDrop("/base/catalog", "file") { HintKey = "catalog.live.drop.hint", Accept = ".csv,.txt", Multiple = true },
            new FileDrop("/base/catalog", "site") { Folder = true, Id = "drop-folder", HintKey = "catalog.live.drop.folder_hint" },
            // FilesAndFolder: one box for dropped files and dropped folders (and two choosers); SendOnChoose posts as soon as something is chosen
            new FileDrop("/base/catalog", "both") { FilesAndFolder = true, SendOnChoose = true, Id = "drop-both", HintKey = "catalog.live.drop.both_hint" },
            // Capture: a phone opens its camera (the back one) for a picture instead of the file chooser
            new FileDrop("/base/catalog", "photo") { Accept = "image/*", Capture = "environment", Id = "drop-camera", HintKey = "catalog.live.drop.camera_hint" }).Class("stack");
        // end
    }
}

/// <summary>The earlier days of the catalogue's day list: a part like any other (its own route and permission, one component), asked for by the list's script and, when somebody opens its address, a small page of its own.</summary>
[Part("/base/catalog/days", Base.Service.Permissions.Session)]
internal sealed class CatalogueDaysPart : Part
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override string? TitleKey => "catalog.title";

    public override IComponent Define()
    {
        // made-up rows again: four older days, the last page (no further link)
        string[] names = ["Dinner", "Taxi", "Flowers", "Phone", "Lunch", "Tea"];
        var rows = new List<(DateOnly Day, string Name, decimal Amount)>();
        for (var d = 4; d <= 7; d++)
            for (var k = 0; k < 2; k++) rows.Add((CatalogueExamples.Today.AddDays(-d), names[(d + k * 2) % names.Length], -(8.5m + d * 3 + k * 6)));
        return new DayList<(DateOnly Day, string Name, decimal Amount)>(rows, static r => r.Day, "catalog.live.days.label", static (ref Html h, (DateOnly Day, string Name, decimal Amount) r) => h.Text(r.Name))
        {
            Amount = static (ref Html h, (DateOnly Day, string Name, decimal Amount) r) => h.Text(r.Amount.ToString("0.00", CultureInfo.InvariantCulture)),
            Today = CatalogueExamples.Today,
            Fragment = true,
        };
    }
}
