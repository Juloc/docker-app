using Base.Core;
using Base.Ui;
using DockerApp.Machine;
using DockerApp.Deploy;
using static DockerApp.Databases.Answers;

namespace DockerApp.Actions;

/// <summary>
/// The page of one action (the two sheets of the design: "an action is running" and "the action is done"): its steps with their state, how far it has come, what Docker has reported, and at the end the result. The job lives in
/// memory for an hour; a live region redraws the body at every step (DECISIONS 36, 37). Without script the page shows the state at load and a reload shows the next.
/// </summary>
[Page("/actions/{id}", "docker.read")]
public sealed class ActionPage(ReadAction read) : Page
{
    private ActionView _job = null!;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ActionId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _job = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("act.tab").WithoutHead().Layout("narrow stack");   // the tab says "Job", not only the app (F10)
        page.Add(new LiveRegion(LiveNames.RegionAction, ActionPart.Address(_job.Id), LiveNames.ActionStream(_job.Id), ActionBody.Write(_job)));
    }
}

/// <summary>The body of the page of an action on its own address.</summary>
[Part("/parts/actions/{id}", "docker.read")]
public sealed class ActionPart(ReadAction read) : Part
{
    private ActionView _job = null!;

    public static string Address(string id) => "/parts/actions/" + id;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ActionId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _job = result.Value;
    }

    public override IComponent Define() => ActionBody.Write(_job);
}

/// <summary>What the page of an action shows: a running action (steps, a bar, the log, a button that leaves it running) or a finished one (the result, the steps, who confirmed it).</summary>
public static class ActionBody
{
    public static IComponent Write(ActionView job)
    {
        var body = new Sequence();
        if (!job.Done)
        {
            body.Add(Heading(new Say("act.title.running." + job.Verb, ("target", job.Label ?? job.Target))));
            body.Add(new El(Tag.P, new T("act.running_note")).Class("page-sub"));
            body.Add(new Card(null, new RowList(job.Steps.Select(Step))));
            body.Add(new Meter(job.Percent, 100) { LabelKey = "act.progress" });
            if (job.Log.Count > 0) body.Add(new ValuesBox([.. job.Log.TakeLast(8).Select(l => new ValueLine(new ClockText(l.At), new Say("act.log." + Word(l.Phase) + "." + Word(l.State), ("name", l.Name))))]));
            body.Add(new LinkButton("/", "act.background", ButtonKind.Tonal) { Wide = true });
            return body;
        }
        var ok = job.Succeeded;
        body.Add(new ResultBox(ok ? "check" : "alert", ok,
            new Say(ok ? "act.title.done." + job.Verb : "act.title.failed", ("target", job.Label ?? job.Target)),
            ok ? job.Freed is { } freed ? new SayBytes("act.done_cleanup", [("size", freed)], ("seconds", job.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture))) : new Say("act.done_text", ("seconds", job.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture))) : new T("act.err." + ActionPlan.Word(job.Outcome!))));
        body.Add(new Card(null, new RowList(job.Steps.Where(s => s.State != StepState.Wait).Select(Step))));
        if (job.PointAt is { } pointAt) body.Add(new QuietLine(Ic.Clock, new SayAt("act.point_at", "when", pointAt)));
        if (job.BackAt is { } backAt) body.Add(new QuietLine(Ic.Clock, new SayAt("act.data_back", "when", backAt)));
        if (job.Kept is { } kept) body.Add(new QuietLine(Ic.Lock, new Say("act.data_kept", ("files", kept))));
        body.Add(new QuietLine(Ic.Lock, new SayAt("act.audited", "when", job.Started, ("person", job.Person))));
        // a deletion that made a copy: it is kept for a while and puts the volume back with one click
        if (ok && job.Verb == "delete" && job.CopyId is { } copy) body.Add(new PostButton("/copies/" + copy.ToString("N") + "/restore", "history.undo") { Kind = ButtonKind.Tonal, Mini = false, IconName = "left" });
        if (job.WithoutBackup) body.Add(new LinkButton("/actions/" + job.Id + "/without-backup", "act.without_backup", ButtonKind.Tonal) { Wide = true, IconName = "left" });
        body.Add(new LinkButton(Back(job), "act.done_button", ButtonKind.Primary) { Wide = true });
        return body;
    }

    private static string Word(string s) => s is "stop" or "start" or "copy" or "remove" or "restore" or "pull" or "create" or "pause" or "unpause" or "layer" or "begin" or "done" or "unchanged" or "failed" ? s : "other";

    /// <summary>Where the button at the end of an action leads: back to what it was about (a removed container and a deleted volume are no more, so the list).</summary>
    private static string Back(ActionView job) => job.Scope switch
    {
        "project" => "/stacks/" + job.Target,
        "container" => job.Verb == "remove" && job.Succeeded ? "/containers" : "/containers/" + job.Target,
        "image" or "cleanup" => "/images",
        "network" => job.Verb == "remove" && job.Succeeded ? "/networks" : "/networks/" + job.Target,
        _ => "/volumes",
    };

    private static IComponent Heading(IComponent words) => new El(Tag.H1, words).Class("page-title");

    private static ListRow Step(StepView s)
    {
        var (icon, key) = s.Key switch { "stop" => ("power", "act.step.stop"), "start" => ("bolt", "act.step.start"), "copy" => ("download", "act.step.copy"), "remove" => ("trash", "act.step.remove"), "restore" => ("left", "act.step.restore"), "pull" => ("download", "act.step.pull"), "backup" => ("download", "act.step.backup"), "create" => ("plus", "act.step.create"), "pause" => ("pause", "act.step.pause"), "unpause" => ("play", "act.step.unpause"), "images" => ("trash", "act.step.images"), "containers" => ("trash", "act.step.containers"), "cache" => ("trash", "act.step.cache"), _ => ("check-circle", "act.step.health") };
        var (badge, kind) = s.State switch { StepState.Done => ("act.state.done", "ok"), StepState.Run => ("act.state.run", "wait"), StepState.Failed => ("act.state.failed", "danger"), _ => ("act.state.wait", "no") };
        IComponent sub = s.Detail.Length > 0 ? new Text(s.Detail) : new T(s.State == StepState.Wait ? "act.waiting_for_start" : "act.step.no_names");
        return ListRow.Of(icon, s.State == StepState.Failed ? "d" : "", new T(key), sub, null, false, null, [new Badge(badge, kind)]);
    }
}

/// <summary>
/// The one question after a roll-out ended with <c>backup_failed</c> (decision 189): the update would run without a way back for the data. A get shows it (only for a job that offers it), the yes posts and starts the same roll-out again without the
/// point; the page of the new job opens.
/// </summary>
[Page("/actions/{id}/without-backup", "docker.write", MaxBody = 4096)]
public sealed class WithoutBackupPage(ReadAction read, ContinueWithoutBackup go) : Page
{
    private string _id = "";
    private ActionView? _job;

    public override async ValueTask Load(PageContext c)
    {
        _id = c.Route("id") ?? "";
        var result = await c.Run(read, new ActionId(_id));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _job = result.Value;
        if (c.Request.Method == "GET" && !_job.WithoutBackup) c.Redirect("/actions/" + _id);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(go, new ActionId(c.Route("id") ?? ""));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Job) : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var back = "/actions/" + _id;
        page.Title("act.without_backup").Back(back).Layout("narrow stack");
        page.Add(new ProblemNotice(Form.Problem));
        page.Add(new Card("act.without_backup_what",
            new El(Tag.P, new Say("act.without_backup_text", ("target", _job?.Target ?? ""))),
            new Form(back + "/without-backup") { Id = "without-backup" }));
        page.Add(new ActionBar(null, null, new LinkButton(back, "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("act.without_backup_go", ButtonKind.Primary) { FormId = "without-backup", IconName = "left" }) { Pill = true });
    }
}
