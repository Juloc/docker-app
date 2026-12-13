using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.History;
using DockerApp.Machine;
using static DockerApp.Databases.Answers;

namespace DockerApp.Schedules;

/// <summary>The words of a schedule, in one place for the list, the page of one schedule and the form (owner's decision 11 of 9 Dec 2026: plain words with a short explanation; no cron text).</summary>
internal static class ScheduleWords
{
    public static IComponent Help(string key) => new Notice("info", new El(Tag.B, new T("sch.help.lead")), new Text(" "), new T(key));

    /// <summary>What the schedule does, in a line: the kind's sentence with its stack or container in it.</summary>
    public static void Task(ref Html h, ScheduleRow s) => h.T("sch.kind." + s.Kind + ".desc", ("target", s.Target ?? ""));

    /// <summary>When it runs, in plain words: "every Sunday 03:00".</summary>
    public static void When(ref Html h, ScheduleWhen w)
    {
        var time = ScheduleRules.TimeText(w.Hour, w.Minute);
        switch (w.Freq)
        {
            case "weekly": h.T("sch.when.weekly." + w.Weekday, ("time", time)); break;
            case "monthly": h.T("sch.when.monthly", ("day", w.MonthDay!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("time", time)); break;
            default: h.T("sch.when.daily", ("time", time)); break;
        }
    }

    public static IComponent WhenText(ScheduleWhen w) => new Written((ref Html h) => { When(ref h, w); return ""; });

    /// <summary>The state of a schedule as a tag: on, paused, or on but the last run failed.</summary>
    public static void State(ref Html h, ScheduleLine l)
    {
        if (l.Row.Paused) StateTag.Write(ref h, "waiting", "sch.state.paused", icon: "pause");
        else if (l.Last is { Failed: true }) StateTag.Write(ref h, "blocked", "sch.state.error", icon: "alert");
        else StateTag.Write(ref h, "ok", "sch.state.active");
    }

    /// <summary>The short word of a failure ("Container is stopped"), as the history says it.</summary>
    public static void Why(ref Html h, ScheduleRun run, DateTimeOffset now) => h.T("history.result." + HistoryRules.Word(run.Result, run.StartedAt, now));

    public static string ResultState(ScheduleRun run) => run.Running ? "waiting" : run.Failed ? "blocked" : "ok";

    public static string Path(Guid id, string tail = "") => "/schedules/" + id.ToString("D") + tail;

    /// <summary>The address of the history line of a run (its panel), or the history itself when the run has no line.</summary>
    public static string HistoryOf(ScheduleRun run) => run.HistoryId is { } id ? "/history?" + TablePanel<HistoryLine>.Query + "=" + RowIds.Of("/history/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToString("D") : "/history";
}

/// <summary>The explorer table of the schedules (decision 91): what (name and a line of what it does), when in words, the last and the next run, the state; four fixed places for a person who may write (run now, change, pause or go on, delete).</summary>
public static class ScheduleTable
{
    public static readonly IReadOnlyDictionary<string, Func<ScheduleLine, IComparable>> Sorts = new Dictionary<string, Func<ScheduleLine, IComparable>>
    {
        ["name"] = l => l.Row.Name.ToLowerInvariant(),
        ["last"] = l => l.Last?.StartedAt ?? DateTimeOffset.MinValue,
        ["next"] = l => l.Row.NextRunAt ?? DateTimeOffset.MaxValue,
        ["state"] = l => l.Row.Paused ? 2 : l.Last is { Failed: true } ? 0 : 1,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static Column<ScheduleLine>[] Columns(DateTimeOffset now) =>
    [
        new("sch.col.what", static (ref Html h, ScheduleLine l) =>
        {
            h.Text(l.Row.Name);
            h.Open(Tag.Span); h.Class("sch-sub"u8); ScheduleWords.Task(ref h, l.Row); h.Close(Tag.Span);
        }) { Link = static (ref Html h, ScheduleLine l) => h.Set(Attr.Href, ScheduleWords.Path(l.Row.Id)), SortKey = "name" },
        new("sch.col.when", static (ref Html h, ScheduleLine l) => ScheduleWords.When(ref h, l.Row.When)) { PhoneHide = true, From = ColumnFrom.M },
        new("sch.col.last", (ref Html h, ScheduleLine l) =>
        {
            if (l.Last is not { } run) { h.T("sch.never"); return; }
            if (run.Running) { h.T("sch.running"); return; }
            h.At(run.StartedAt);
            if (run.Failed) { h.Open(Tag.Span); h.Class("sch-sub"u8); h.Class("sch-why"u8); ScheduleWords.Why(ref h, run, now); h.Close(Tag.Span); }
        }) { SortKey = "last", From = ColumnFrom.L, PhoneHide = true },
        new("sch.col.next", static (ref Html h, ScheduleLine l) => { if (l.Row.NextRunAt is { } next && !l.Row.Paused) h.At(next); else h.Text("–"); }) { SortKey = "next", From = ColumnFrom.M, PhoneHide = true },
        new("sch.col.state", static (ref Html h, ScheduleLine l) => ScheduleWords.State(ref h, l)) { State = true, SortKey = "state" },
    ];

    private static string Go(string tail) => "/schedules/" + TableMenu<ScheduleLine>.IdMark + tail;

    private static readonly TableMenu<ScheduleLine> MenuRead = new(static l => l.Row.Id, MenuItem.Link("row.open", Go(""), Ic.Eye));

    private static readonly TableMenu<ScheduleLine> MenuWrite = new(static l => l.Row.Id,
        MenuItem.Link("row.open", Go(""), Ic.Eye), MenuItem.Separator(), MenuItem.Link("sch.run", Go("/confirm/run"), "play", dialog: true), MenuItem.Link("sch.edit", Go("/edit"), Ic.Edit),
        MenuItem.Post("sch.toggle", Go("/toggle"), "pause", fields: ("next", "/schedules")), MenuItem.Separator(), MenuItem.Link("sch.delete", Go("/confirm/delete"), Ic.Trash, danger: true, dialog: true));

    private static void Slots(ref Html h, ScheduleLine l, bool canWrite, string here)
    {
        var id = l.Row.Id;
        RowAction.Link(ref h, "/schedules/", id, "", "row.open", Ic.Eye);
        if (!canWrite) return;
        RowAction.Link(ref h, "/schedules/", id, "/confirm/run", "sch.run", "play");
        RowAction.Link(ref h, "/schedules/", id, "/edit", "sch.edit", Ic.Edit);
        RowAction.Post(ref h, "/schedules/", id, "/toggle", l.Row.Paused ? "sch.resume" : "sch.pause", l.Row.Paused ? "play" : "pause", RowKind.Quiet, "do", "1", here);
        RowAction.Link(ref h, "/schedules/", id, "/confirm/delete", "sch.delete", Ic.Trash, RowKind.Danger);
    }

    public static Table<ScheduleLine> Build(IReadOnlyList<ScheduleLine> lines, bool canWrite, IComponent empty, IComponent head, IComponent foot, TableSort sort, string here, DateTimeOffset now) =>
        new(lines, Columns(now), "sch.none")
        {
            LabelKey = "sch.label", Explorer = true, Key = "schedules", Head = head, Foot = foot, Sort = sort, Empty = empty,
            RowMenu = canWrite ? MenuWrite : MenuRead, Actions = (ref Html h, ScheduleLine l) => Slots(ref h, l, canWrite, here),
        };
}

/// <summary>
/// The schedules (decision 91, owner's decision 11 of 9 Dec 2026): what the program does by itself at a fixed time, as one explorer table with the explanation on top. "New schedule" is the pill's main action. Everything is read from the
/// app's own table: nothing here asks Docker.
/// </summary>
[Page("/schedules", "docker.read")]
public sealed class SchedulesPage(ReadSchedules read, TimeProvider time) : Page
{
    private SchedulesView _view = SchedulesView.None;
    private string? _query;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, ScheduleTable.SortKeys, "name");
        var result = await c.Run(read, default(None));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        var lines = result.Value.Lines;
        if (_query is { } word) lines = [.. lines.Where(l => l.Row.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || l.Row.Target?.Contains(word, StringComparison.OrdinalIgnoreCase) == true)];
        _view = result.Value with { Lines = Explorer.Sorted(lines, _sort.Key, _sort.Descending, ScheduleTable.Sorts) };
    }

    private string Here(bool withSort = true) => Explorer.Address("/schedules", ("q", _query), ("sort", withSort && _sort != ("name", false) ? _sort.Key : null), ("dir", withSort && _sort != ("name", false) ? (_sort.Descending ? "desc" : "asc") : null));

    public override void Define(PageBody page)
    {
        page.Title("sch.title").Sub("sch.sub");
        page.Add(ScheduleWords.Help("sch.help"));
        List<(string, string)> keep = [];
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        var head = Explorer.Head("sch.search", "/schedules", _query, "sch.search", keep, null);
        var zone = new El(Tag.Span, new Say("sch.zone", ("zone", _view.Zone))).Class("muted");
        page.Add(ScheduleTable.Build(_view.Lines, _canWrite, new EmptyState(Ic.Search, "sch.none", _query is null ? "sch.none.text" : "sch.none.search"), head, Explorer.Foot(_view.Lines.Count, null, zone), new TableSort(_sort.Key, _sort.Descending, Here(false)), Here(), time.GetUtcNow()));
        if (_canWrite && _view.CanAddMore) page.Add(new ActionBar(null, null, new LinkButton("/schedules/new", "sch.new", ButtonKind.Primary) { IconName = Ic.Plus }) { Pill = true, InHeadWide = true });
    }
}

/// <summary>One schedule: what it does, when, its state and its last runs (time, how long, how it ended, and the link to the line of the history). A person who may write finds the actions in the pill.</summary>
[Page("/schedules/{id}", "docker.read", MaxBody = 4096)]
public sealed class SchedulePage(ReadSchedule read, TimeProvider time) : Page
{
    private ScheduleDetail _detail = null!;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, id);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _detail = result.Value;
    }

    public override void Define(PageBody page)
    {
        var s = _detail.Row;
        var now = time.GetUtcNow();
        var last = _detail.Runs.FirstOrDefault();
        var line = new ScheduleLine(s, last);
        page.TitleOf(s.Name).Back("/schedules");
        page.Sub("sch.sub_one");
        page.Add(ScheduleWords.Help("sch.help_one"));
        page.Add(new Card("sch.facts", new ValuesBox(
            new ValueLine(new T("sch.field.task"), new Written((ref Html h) => { h.T("sch.kind." + s.Kind); return ""; })),
            new ValueLine(new T("sch.field.what_it_does"), new Written((ref Html h) => { ScheduleWords.Task(ref h, s); return ""; })),
            new ValueLine(new T("sch.col.when"), new Written((ref Html h) => { ScheduleWords.When(ref h, s.When); h.Text(" · "); h.T("sch.zone_short", ("zone", _detail.Zone)); return ""; })),
            new ValueLine(new T("sch.col.state"), new Written((ref Html h) => { ScheduleWords.State(ref h, line); return ""; })),
            new ValueLine(new T("sch.col.next"), s.NextRunAt is { } next && !s.Paused ? new Moment(next) : new Text("–")),
            new ValueLine(new T("sch.created_by"), new Text(s.CreatedBy)))));
        var columns = new Column<ScheduleRun>[]
        {
            new("sch.col.time", static (ref Html h, ScheduleRun r) => h.At(r.StartedAt)),
            new("sch.col.result", (ref Html h, ScheduleRun r) =>
            {
                var state = ScheduleWords.ResultState(r);
                if (r.Running) StateTag.Write(ref h, state, "history.result.running");
                else if (r.Failed) StateTag.Write(ref h, state, "history.result." + HistoryRules.Word(r.Result, r.StartedAt, now), null, "x-circle");
                else StateTag.Write(ref h, state, "history.result.ok");
            }) { State = true },
            new("sch.col.duration", static (ref Html h, ScheduleRun r) => { if (r.Running) h.Text("–"); else { h.Num(r.Seconds); h.Text(" "); h.T("sch.seconds"); } }) { PhoneHide = true, End = true },
            new("sch.col.detail", static (ref Html h, ScheduleRun r) => { if (r.Freed is > 0 and var freed) new SayBytes("sch.freed", [("size", freed)]).Write(ref h); else h.Text("–"); }) { PhoneHide = true, From = ColumnFrom.L },
            new("sch.col.by", static (ref Html h, ScheduleRun r) => h.T(r.ByHand ? "sch.by_hand" : "sch.by_clock")) { PhoneHide = true, From = ColumnFrom.M },
            new("sch.col.history", static (ref Html h, ScheduleRun r) => { h.Open(Tag.A); h.Set(Attr.Href, ScheduleWords.HistoryOf(r)); h.T("sch.in_history"); h.Close(Tag.A); }) { PhoneHide = true, From = ColumnFrom.M },
        };
        page.Add(new Table<ScheduleRun>(_detail.Runs, columns, "sch.runs.none") { LabelKey = "sch.runs.label", Empty = new EmptyState(Ic.Search, "sch.runs.none", "sch.runs.none.text") });
        if (!_canWrite) return;
        page.Add(new ActionBar(null, null,
            new LinkButton(ScheduleWords.Path(s.Id, "/confirm/delete"), "sch.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash, Dialog = true },
            new LinkButton(ScheduleWords.Path(s.Id, "/edit"), "sch.edit", ButtonKind.Quiet) { IconName = Ic.Edit },
            new PostButton(ScheduleWords.Path(s.Id, "/toggle"), s.Paused ? "sch.resume" : "sch.pause") { Kind = ButtonKind.Quiet, Mini = false, IconName = s.Paused ? "play" : "pause", Fields = [("next", ScheduleWords.Path(s.Id))] },
            new LinkButton(ScheduleWords.Path(s.Id, "/confirm/run"), "sch.run", ButtonKind.Primary) { IconName = "play", Dialog = true }) { Pill = true, InHeadWide = true });
    }
}

/// <summary>The form of a schedule, new or changed (the two pages share it): name, what it does, the stack or container, and when. Every choice is a plain one; the time is hours and minutes in the installation's zone.</summary>
public abstract class ScheduleFormPage(ReadScheduleForm read, SaveSchedule save) : Page
{
    private ScheduleForm _form = new(null, [], [], "UTC");
    private Guid? _id;

    protected abstract bool Editing { get; }

    public override async ValueTask Load(PageContext c)
    {
        if (Editing) { if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; } _id = id; }
        var result = await c.Run(read, new ScheduleKey(_id));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _form = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (Editing) { if (!Guid.TryParse(c.Route("id"), out var id)) return PageResult.From(Error.NotFound()); _id = id; }
        var kind = form.Get("kind");
        var freq = form.Get("freq");
        if (!ScheduleRules.TryParseTime(form.Get("time"), out var hour, out var minute)) { var v = new Validator(); v.Fail("time", Validator.NotValid); return Failed(v.Error!); }
        int? Number(string name, bool wanted) => wanted && int.TryParse(form.Get(name), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
        // one list of stacks and containers: the value says which it is ("stack:demo"), and it must be the one the task needs
        var want = kind == ScheduleRules.RestartContainer ? "container:" : "stack:";
        var chosen = form.Get("target");
        var target = !ScheduleRules.IsKind(kind) || !ScheduleRules.NeedsTarget(kind) ? null : chosen.StartsWith(want, StringComparison.Ordinal) ? chosen[want.Length..] : "";
        var input = new ScheduleInput(_id, form.Get("name").Trim(), kind, target, freq, Number("weekday", freq == "weekly"), Number("month_day", freq == "monthly"), hour, minute);
        var result = await c.Run(save, input);
        return result.Ok ? PageResult.Redirect(ScheduleWords.Path(result.Value.Id)) : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var row = _form.Row;
        page.Title(Editing ? "sch.edit.title" : "sch.new.title").Back(row is null ? "/schedules" : ScheduleWords.Path(row.Id)).Layout("narrow stack");
        page.Add(ScheduleWords.Help(Editing ? "sch.edit.help" : "sch.new.help"));
        var kinds = ScheduleRules.Kinds.Select(k => new Choice(k, "sch.kind." + k)).ToArray();
        var targets = new List<Choice> { new("", "sch.target.none") };
        var ownTarget = row?.Target is { } t ? (row.Kind == ScheduleRules.RestartContainer ? "container:" : "stack:") + t : "";
        targets.AddRange(_form.Stacks.Select(n => new Choice("stack:" + n, "", Text: "Stack: " + n)));
        targets.AddRange(_form.Containers.Select(n => new Choice("container:" + n, "", Text: "Container: " + n)));
        if (ownTarget.Length > 0 && !targets.Any(c => c.Value == ownTarget)) targets.Add(new Choice(ownTarget, "", Text: ownTarget));
        var days = Enumerable.Range(0, 7).Select(d => new Choice(d.ToString(System.Globalization.CultureInfo.InvariantCulture), "sch.day." + d)).ToArray();
        var monthDays = Enumerable.Range(1, 31).Select(d => new Choice(d.ToString(System.Globalization.CultureInfo.InvariantCulture), "", Text: d.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".")).ToArray();
        var when = row?.When;
        page.Add(new Card(null,
            new ProblemNotice(Form.Problem),
            new Form(row is null ? "/schedules/new" : ScheduleWords.Path(row.Id, "/edit"),
                new FormControl("name", "sch.field.name", Form, maxLength: ScheduleRules.MaxNameLength, start: row?.Name ?? "").Required().Hint("sch.field.name_hint").Hints("off"),
                new FormSelect("kind", "sch.field.kind", Form, kinds, row?.Kind ?? ScheduleRules.CleanupImages).Hint("sch.field.kind_hint"),
                new FormSelect("target", "sch.field.target", Form, [.. targets], ownTarget) { Search = true }.Hint("sch.field.target_hint"),
                new FormSelect("freq", "sch.field.freq", Form, [.. ScheduleRules.Freqs.Select(f => new Choice(f, "sch.freq." + f))], when?.Freq ?? "daily"),
                new FormSelect("weekday", "sch.field.weekday", Form, days, (when?.Weekday ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new FormSelect("month_day", "sch.field.month_day", Form, monthDays, (when?.MonthDay ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new FormControl("time", "sch.field.time", Form, maxLength: 5, start: when is null ? "03:00" : ScheduleRules.TimeText(when.Hour, when.Minute)).Required().Hint("sch.field.time_hint", ("zone", _form.Zone)).Hints("off")) { Id = "sch-form" }));
        page.Add(new ActionBar(null, null, new LinkButton(row is null ? "/schedules" : ScheduleWords.Path(row.Id), "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button(row is null ? "sch.make" : "sch.save", ButtonKind.Primary) { FormId = "sch-form", IconName = "check" }) { Pill = true });
    }
}

/// <summary>A new schedule.</summary>
[Page("/schedules/new", "docker.write", MaxBody = 8192)]
public sealed class ScheduleNewPage(ReadScheduleForm read, SaveSchedule save) : ScheduleFormPage(read, save)
{
    protected override bool Editing => false;
}

/// <summary>A schedule changed: the same form, its own values in it. The next run is worked out again.</summary>
[Page("/schedules/{id}/edit", "docker.write", MaxBody = 8192)]
public sealed class ScheduleEditPage(ReadScheduleForm read, SaveSchedule save) : ScheduleFormPage(read, save)
{
    protected override bool Editing => true;
}

/// <summary>Pause or go on: a small post (one click, nothing is lost), then back to where the person was. The address only leads to the schedule.</summary>
[Page("/schedules/{id}/toggle", "docker.write", MaxBody = 4096)]
public sealed class ScheduleTogglePage(ReadSchedule read, SetSchedulePaused set) : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect(Guid.TryParse(c.Route("id"), out var id) ? ScheduleWords.Path(id) : "/schedules");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!Guid.TryParse(c.Route("id"), out var id)) return PageResult.From(Error.NotFound());
        var one = await c.Run(read, id);
        if (!one.Ok) return PageResult.From(one.Error!);
        var done = await c.Run(set, new SchedulePause(id, !one.Value.Row.Paused));
        if (!done.Ok) return PageResult.From(done.Error!);
        var next = form.Get("next");
        return PageResult.Redirect(next.StartsWith("/schedules", StringComparison.Ordinal) && RequestChecks.IsLocalPath(next) ? next : "/schedules");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The question before a schedule runs by hand: what it does and that it counts like a run at its time. The post starts the run and leads to the schedule's page, which shows it.</summary>
[Page("/schedules/{id}/confirm/run", "docker.write", MaxBody = 4096)]
public sealed class ScheduleRunPage(ReadSchedule read, RunSchedule run) : Page
{
    private ScheduleRow _row = null!;

    public override async ValueTask Load(PageContext c)
    {
        if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, id);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _row = result.Value.Row;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!Guid.TryParse(c.Route("id"), out var id)) return PageResult.From(Error.NotFound());
        var result = await c.Run(run, id);
        return result.Ok ? PageResult.Redirect(ScheduleWords.Path(id)) : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var back = ScheduleWords.Path(_row.Id);
        page.TitleOf(_row.Name).AddDialog(new ConfirmDialog("sch.confirm.run.title", [new Muted(new TWith("sch.confirm.run.text", "name", _row.Name)), new Muted(new Written((ref Html h) => { ScheduleWords.Task(ref h, _row); return ""; })), new Muted("sch.confirm.run.note")], "sch.run", ScheduleWords.Path(_row.Id, "/confirm/run"), back, danger: false, icon: "play") { TitleValues = [("name", _row.Name)] });
    }
}

/// <summary>The question before a schedule is deleted: only the schedule and its list of runs go; what its runs did and the lines of the history stay.</summary>
[Page("/schedules/{id}/confirm/delete", "docker.write", MaxBody = 4096)]
public sealed class ScheduleDeletePage(ReadSchedule read, DeleteSchedule delete) : Page
{
    private ScheduleRow _row = null!;

    public override async ValueTask Load(PageContext c)
    {
        if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, id);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _row = result.Value.Row;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!Guid.TryParse(c.Route("id"), out var id)) return PageResult.From(Error.NotFound());
        var result = await c.Run(delete, id);
        return result.Ok ? PageResult.Redirect("/schedules") : Failed(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.TitleOf(_row.Name).AddDialog(new ConfirmDialog("sch.confirm.delete.title", [new Muted(new TWith("sch.confirm.delete.text", "name", _row.Name)), new Muted("sch.confirm.delete.keeps")], "sch.delete", ScheduleWords.Path(_row.Id, "/confirm/delete"), ScheduleWords.Path(_row.Id), danger: true, icon: Ic.Trash) { TitleValues = [("name", _row.Name)] });
}
