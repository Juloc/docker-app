using System.Globalization;
using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web;

namespace DockerApp.Backup;

/// <summary>A moment in the family's one way (decision 522).</summary>
internal sealed class Stamped(DateTimeOffset at) : IComponent
{
    public void Write(ref Html h) => h.Stamp(at);
}

/// <summary>Where a target's key lies (decision 210), and that the next backup still has to apply it.</summary>
internal sealed class KeyState(TargetView target) : IComponent
{
    public void Write(ref Html h)
    {
        h.T(target.KeyBeside ? "backup.key.beside" : "backup.key.recovery");
        if (target.KeyBeside == target.KeyThere) return;
        h.Text(" · ");
        h.T(target.KeyBeside ? "backup.key.not_yet" : "backup.key.still_there");
    }
}

/// <summary>The words of a fixed code: the text <c>err.mb_&lt;code&gt;</c> when there is one, else the general one. Never the code itself in the person's face.</summary>
internal sealed class CodeText(string code) : IComponent
{
    public void Write(ref Html h)
    {
        if (!h.TryT("err.mb_" + code)) h.T("err.mb_failed");
    }
}

/// <summary>The words of the last code of a nas target (<c>backup.nas_code.&lt;code&gt;</c>), else the general ones.</summary>
internal sealed class NasCodeText(string code) : IComponent
{
    public void Write(ref Html h)
    {
        if (!h.TryT("backup.nas_code." + code)) h.T("backup.nas_code.failed");
    }
}

/// <summary>
/// The backup of the whole machine (decision 188): the last set (time, size, how it ended and where), the next daily run, the targets with their free room, the recovery key (shown ONCE, with "I saved it"), the last test restore and the two buttons. For whoever may
/// change the installation's settings. A run in progress shows the base's job panel; without script the panel refreshes the page by itself. Without a recovery key the page says plainly that a restore on a new machine is impossible.
/// </summary>
[Page("/backup", BasePermissions.Settings, MaxBody = 4096)]
public sealed class BackupPage(ReadMachineBackup read, ReadRecoveryKey readKey, RunMachineBackup run, RunBackupTestByPerson test, AddNasBackupTarget addNas, AcceptNasHostKey acceptKey, MakeRecoveryKey make, AcknowledgeRecoveryKey ack, JobRuns runs) : Page
{
    private BackupView? _view;
    private string? _pending;
    private StepJobView? _job;
    private long _jobId;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var key = await c.Run(readKey, default);
        _pending = key.Ok ? key.Value.Text : null;
        if (_view.Job is { } job && await runs.ReadViewAsync(job, c.Ct) is { } found)
        {
            // the run ended between the two reads: its row is written before the job's end, so a second look shows how it ended (a panel of an ended job follows nothing)
            if (found.View.State != "running" && await c.Run(read, default) is { Ok: true } again && again.Value.Job != job) _view = again.Value;
            else { _job = found.View; _jobId = job; }
        }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        switch (form.Get("act"))
        {
            case "run":
                var started = await c.Run(run, default);
                return started.Ok ? PageResult.Redirect("/backup", "backup.started") : PageResult.Again(started.Error!);
            case "test":
                var tested = await c.Run(test, default);
                return tested.Ok ? PageResult.Redirect("/backup", "backup.tested") : PageResult.Again(tested.Error!);
            case "nas":
                var added = await c.Run(addNas, default);
                return added.Ok ? PageResult.Redirect("/backup", "backup.nas_added") : PageResult.Again(added.Error!);
            case "nas_key":
                var accepted = await c.Run(acceptKey, default);
                return accepted.Ok ? PageResult.Redirect("/backup", "backup.nas_key_accepted") : PageResult.Again(accepted.Error!);
            case "recovery":
                var made = await c.Run(make, default);
                return made.Ok ? PageResult.Redirect("/backup", "backup.recovery_made") : PageResult.Again(made.Error!);
            case "ack":
                await c.Run(ack, default);
                return PageResult.Redirect("/backup", "backup.recovery_saved");
            default:
                return PageResult.Redirect("/backup");
        }
    }

    private static IComponent Small(string act, string label, ButtonKind kind, string icon) =>
        new Form("/backup", new Button(label, kind) { Name = "act", Value = act, IconName = icon }) { Layout = "" };

    private static MenuItem KeyItem(TargetView t) => MenuItem.Link("backup.key_title", "/backup/targets/" + t.Id.ToString("N") + "/key", Ic.Key);

    private static IComponent SetState(RunRow r) => r.State switch
    {
        "ok" => new StateTag("ok") { TextKey = "backup.state.ok" },
        "running" => new StateTag("hidden") { TextKey = "backup.state.running" },
        _ => new StateTag("blocked") { TextKey = "backup.state.failed" },
    };

    public override void Define(PageBody page)
    {
        page.Title("backup.title").Sub("backup.sub").Layout("narrow stack");
        var v = _view!;
        page.Add(new Card(null, new ProblemNotice(Form.Problem), new El(Tag.Div, Small("run", "backup.run_now", ButtonKind.Primary, Ic.Refresh), Small("test", "backup.test_now", ButtonKind.Tonal, Ic.Check)).Class("cluster")));   // the two buttons wrap on a phone

        // the recovery key
        if (_pending is { } key)
            page.Add(new Card("backup.recovery_title",
                new Notice("warn", new T("backup.recovery_once")),
                new CopyText(key, "backup.recovery_copy"),
                new El(Tag.P, new T("backup.recovery_hint")).Class("muted"),
                Small("ack", "backup.recovery_saved_button", ButtonKind.Primary, Ic.Check)));
        else if (!v.RecoveryMade)
            page.Add(new Card("backup.recovery_title",
                new Notice("danger", new T("backup.no_recovery")),
                Small("recovery", "backup.recovery_make", ButtonKind.Primary, Ic.Plus)));
        else
            page.Add(new Card("backup.recovery_title",
                new El(Tag.P, new T("backup.recovery_ok")).Class("muted"),
                Small("recovery", "backup.recovery_new", ButtonKind.Quiet, Ic.Refresh)));

        // the last set and the next run
        var last = v.Sets.FirstOrDefault();
        var lines = new List<(string, IComponent)> { ("backup.next", new Stamped(v.Next)) };
        if (last is not null)
        {
            lines.Insert(0, ("backup.last", new El(Tag.Span, new Stamped(last.StartedAt), new Text(" "), SetState(last))));
            lines.Add(("backup.last_kind", new T("backup.kind." + last.Kind)));
            if (last.State == "ok")
            {
                lines.Add(("backup.last_size", new SayBytes("backup.size_value", [("size", last.SizeBytes)])));
                lines.Add(("backup.last_files", new Say("backup.files_value", ("n", last.Files.ToString(CultureInfo.InvariantCulture)))));
                if (last.Skipped is { Count: > 0 } skipped)           // what the set does not hold, with the reason: never silently left out
                    lines.Add(("backup.skipped", new El(Tag.Ul, [.. skipped.Select(i => (IComponent)new El(Tag.Li, new Text(i.Item + " – "), new T("backup.skip." + i.Reason)))]).Class("mini-list")));
                if (last.Changed is { Count: > 0 } changed)
                    lines.Add(("backup.changed", new Text(string.Join(", ", changed))));
            }
            else if (last.State == "failed")
            {
                lines.Add(("backup.last_step", new T("backup.step." + (last.Step ?? "dumps"))));
                lines.Add(("backup.last_why", new CodeText(last.Error ?? "failed")));
            }
        }
        var set = new List<IComponent> { new Facts([.. lines]) };
        if (last is null) set.Insert(0, new El(Tag.P, new T("backup.none")).Class("muted"));
        if (_job is not null) set.Add(new JobPanel(_job, BackupDoors.JobHref(_jobId)) { StepPrefix = "backup.step." });
        page.Add(new Card("backup.last_title", [.. set]));

        // the sets, each with its "⋮": put back (decision 203) and look at the content
        if (v.Sets.Count > 0)
            page.Add(new Card("backup.sets_title", new RowList(v.Sets.Select(r => (IComponent)new ListRow(null, new Stamped(r.StartedAt),
                new Sequence().Add(new T("backup.kind." + r.Kind)).Add(new Text(" · ")).Add(new SayBytes("backup.size_value", [("size", r.SizeBytes)])).Add(new Text(" · ")).Add(new Say("backup.files_value", ("n", r.Files.ToString(CultureInfo.InvariantCulture)))),
                SetState(r), r.State == "ok" ? new Menu("backup.set_more",
                    MenuItem.Link("backup.set_restore", "/backup/restore/" + r.SetName, Ic.Refresh), MenuItem.Link("backup.set_view", "/backup/sets/" + r.SetName, Ic.Search)) : new Text(""))))));

        // the targets, and under them the way to set the NAS up
        var rows = new List<IComponent>();
        if (v.Targets.Count == 0) rows.Add(new El(Tag.P, new T("backup.no_target")).Class("muted"));
        foreach (var t in v.Targets)
        {
            if (t.Source == "nas")
            {
                var facts = new List<(string, IComponent)> { ("backup.target", new T("backup.nas")), ("backup.nas_last", t.LastCode is { } code ? new NasCodeText(code) : new T("backup.nas_fine")) };
                if (t.FreeBytes is { } nasFree) facts.Add(("backup.free", new SayBytes("backup.size_value", [("size", nasFree)])));
                facts.Add(("backup.key_mode", new KeyState(t)));
                rows.Add(new Facts([.. facts]));
                rows.Add(new El(Tag.Div, new Menu("backup.nas_more", KeyItem(t), MenuItem.Link("backup.nas_remove", "/backup/nas/remove", Ic.Trash, danger: true))).Class("cluster"));
                if (t.SeenKey is { } seen)             // a person decides whether the NAS's new key is right
                {
                    rows.Add(new Facts(("backup.nas_key_old", new Text(t.HostKey ?? "–")), ("backup.nas_key_new", new Text(seen))));
                    rows.Add(new El(Tag.P, new T("backup.nas_key_hint")).Class("muted"));
                    rows.Add(Small("nas_key", "backup.nas_key_accept", ButtonKind.Tonal, Ic.Check));
                }
            }
            else
            {
                rows.Add(new Facts(
                    ("backup.target", new Text(t.Name + " (" + t.Kind + ")")),
                    ("backup.free", t.Error is { } e ? new T("backup.target_err." + e) : t.FreeBytes is { } free ? new SayBytes("backup.size_value", [("size", free)]) : new Text("–")),
                    ("backup.key_mode", new KeyState(t))));
                rows.Add(new El(Tag.Div, new Menu("backup.target_more", KeyItem(t))).Class("cluster"));
            }
        }
        // the NAS as a target: one button when this app is connected to the NAS app, else one line to the connect page of the base
        rows.Add(v.NasConnected
            ? Small("nas", "backup.nas_setup", ButtonKind.Tonal, Ic.Plus)
            : new El(Tag.P, new T("backup.nas_not_connected"), new Text(" "), new LinkButton("/settings/connect", "backup.nas_connect_link")).Class("muted"));
        page.Add(new Card("backup.targets_title", [.. rows]));

        // the last test restore
        page.Add(new Card("backup.test_title", v.LastTest is { } t1
            ? new Facts(("backup.test_at", new Stamped(t1.RunAt)),
                ("backup.test_state", new StateTag(t1.State == "ok" ? "ok" : t1.State == "failed" ? "blocked" : "hidden") { TextKey = "backup.test_state." + t1.State }),
                ("backup.test_stack", new Text(t1.Stack ?? "–")),
                ("backup.test_detail", new Text(t1.Detail)))
            : new El(Tag.P, new T("backup.test_none")).Class("muted")));
        page.Add(new El(Tag.P, new T("backup.foot")).Class("muted"));
        page.Add(new ActionBar(null, null, new LinkButton("/backup/emergency-sheet", "backup.sheet_link") { InMenu = true }) { Pill = true });
    }
}
