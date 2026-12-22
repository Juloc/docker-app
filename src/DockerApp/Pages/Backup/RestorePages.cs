using System.Globalization;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using DockerApp.Machine;

namespace DockerApp.Backup;

/// <summary>What a restore of an app replaces, in words: "the database and the folder 'library'" (the database, then one folder by name or several by number). Words from the texts, names as data.</summary>
internal sealed class Replaces(RestoreApp app) : IComponent
{
    public void Write(ref Html h)
    {
        var parts = new List<IComponent>();
        if (app.Database) parts.Add(new T("restore.what.db"));
        if (app.Volumes.Count == 1) parts.Add(new Say("restore.what.vol", ("name", app.Volumes[0])));
        else if (app.Volumes.Count > 1) parts.Add(new Say("restore.what.vols", ("n", app.Volumes.Count.ToString(CultureInfo.InvariantCulture))));
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) { h.Text(" "); new T("restore.what.and").Write(ref h); h.Text(" "); }
            parts[i].Write(ref h);
        }
    }
}

/// <summary>The line under an app: its size and what a restore replaces; the reason when it cannot be put back here.</summary>
internal sealed class AppLine(RestoreApp app) : IComponent
{
    public void Write(ref Html h)
    {
        if (!app.Can) { new T("restore.state." + app.State).Write(ref h); return; }
        new SayBytes("restore.app_size", [("size", app.Size)]).Write(ref h);
        h.Text(" · ");
        new T("restore.replaces").Write(ref h);
        h.Text(" ");
        new Replaces(app).Write(ref h);
    }
}

internal static class RestoreWords
{
    public static string Set(PageContext c) => c.Route("set") ?? "";

    public static string Path(string set, string tail = "") => "/backup/restore/" + set + tail;

    /// <summary>About how long an app is away: a minute for the stop and start and a minute for each 200 MB; never shown as less than one.</summary>
    public static int Minutes(long bytes) => (int)Math.Clamp(1 + bytes / (200L << 20), 1, 600);

    /// <summary>A size as a plain number with its unit (the same in every language), for the words of a select.</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0", CultureInfo.InvariantCulture) + " MB",
        _ => "< 1 MB",
    };

    public static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The apps one can choose from a set: those of its list that can be put back, or (no list) those this machine keeps.</summary>
    public static IReadOnlyList<string> Choices(BackupSetView v) => v.ContentsKnown ? [.. v.Apps.Where(a => a.Can).Select(a => a.Stack)] : v.Kept ?? [];

    /// <summary>The facts of a set, with the number of its apps when that is known.</summary>
    public static (string, IComponent)[] WithApps((string, IComponent)[] facts, BackupSetView v) =>
        v.ContentsKnown ? [.. facts, ("restore.fact.apps", new Say("restore.fact.apps_value", ("n", Number(v.Apps.Count))))] : facts;
}

/// <summary>
/// The content of one set ("Inhalt ansehen"): its time, kind and size, and every app in it with what a restore would replace, and why an app cannot be put back here (a core stack, an app this machine does not keep). Read from what the run kept; nothing is opened, no NAS is woken.
/// </summary>
[Page("/backup/sets/{set}", BasePermissions.Settings, MaxBody = 4096)]
public sealed class BackupSetPage(ReadBackupSet read) : Page
{
    private BackupSetView? _view;
    private string _set = "";

    public override async ValueTask Load(PageContext c)
    {
        _set = RestoreWords.Set(c);
        var result = await c.Run(read, new ReadSetInput(_set));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        page.Title("restore.view_title").Back("/backup").Layout("narrow stack");
        (string, IComponent)[] facts = [("restore.fact.set", new Stamped(v.At)), ("restore.fact.kind", new T("backup.kind." + v.Kind)), ("restore.fact.size", new SayBytes("backup.size_value", [("size", v.SizeBytes)]))];
        page.Add(new Card("restore.set_card", new Facts(RestoreWords.WithApps(facts, v))));
        if (!v.ContentsKnown) { page.Add(new Card(null, Notice.Info("restore.contents_unknown"))); return; }
        page.Add(new Card("restore.apps_card", new RowList(v.Apps.Select(a => (IComponent)new ListRow(null, new Text(a.Stack), new AppLine(a))))));
        if (v.Apps.Any(a => a.Can)) page.Add(new ActionBar(null, null, new LinkButton(RestoreWords.Path(_set), "restore.go", ButtonKind.Primary) { IconName = Ic.Refresh }) { Pill = true });
    }
}

/// <summary>"What should go back?": two tiles (one app or the whole machine), then the apps of the set. The button leads to the one question (the base's confirm dialog); nothing is changed here.</summary>
[Page("/backup/restore/{set}", BasePermissions.Settings, MaxBody = 4096)]
public sealed class RestoreChoosePage(ReadBackupSet read) : Page
{
    private BackupSetView? _view;
    private string _set = "";

    public override async ValueTask Load(PageContext c)
    {
        _set = RestoreWords.Set(c);
        var result = await c.Run(read, new ReadSetInput(_set));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var set = RestoreWords.Set(c);
        var result = await c.Run(read, new ReadSetInput(set));
        if (!result.Ok) return PageResult.Again(result.Error!);
        var known = result.Value.ContentsKnown;
        var can = RestoreWords.Choices(result.Value);
        if (known && form.Get("art") == "all" && can.Count > 0) return PageResult.Redirect(RestoreWords.Path(set, "/confirm?stack=all"));
        if (form.Get("art") != "all" && form.Get("app") is { } app && can.Contains(app)) return PageResult.Redirect(RestoreWords.Path(set, "/confirm?stack=" + Uri.EscapeDataString(app)));
        return PageResult.Again(Error.Invalid("restore_choose", "Choose what should go back."));
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        page.Title("restore.title").Back("/backup").Layout("narrow stack");
        (string, IComponent)[] facts = [("restore.fact.set", new Stamped(v.At)), ("restore.fact.size", new SayBytes("backup.size_value", [("size", v.SizeBytes)]))];
        page.Add(new Card("restore.set_card", new Facts(RestoreWords.WithApps(facts, v))));
        if (!v.ContentsKnown) { DefineUnlisted(page, v); return; }
        var can = v.Apps.Where(a => a.Can).ToList();
        if (can.Count == 0) { page.Add(new Card(null, Notice.Info("restore.none"), new ListIfAny(v.Apps))); return; }
        var tiles = new Tile[] { new("app", "restore.tile.app", "restore.tile.app_line"), new("all", "restore.tile.all", "restore.tile.all_line") };
        page.Add(new Form(RestoreWords.Path(_set),
            new Card("restore.what", new ProblemNotice(Form.Problem), new ChoiceTiles("art", "restore.art", Form, tiles, "app")),
            new Card("restore.which", new FormSelect("app", "restore.which", Form, [.. can.Select(a => new Choice(a.Stack, "", Text: a.Stack + " · " + RestoreWords.Size(a.Size)))], can[0].Stack), new Muted("restore.which_hint"))) { Id = "restore-form" });
        if (v.Apps.Any(a => !a.Can)) page.Add(new Card("restore.not_here", new RowList(v.Apps.Where(a => !a.Can).Select(a => (IComponent)new ListRow(null, new Text(a.Stack), new AppLine(a))))));
        page.Add(new ActionBar(null, null, new Button("restore.next", ButtonKind.Primary) { FormId = "restore-form", IconName = Ic.Right }) { Pill = true });
    }

    /// <summary>A set whose run kept no list: one app of this machine, without sizes and without "the whole machine"; the restore opens the set first.</summary>
    private void DefineUnlisted(PageBody page, BackupSetView v)
    {
        var kept = RestoreWords.Choices(v);
        if (kept.Count == 0) { page.Add(new Card(null, Notice.Info("restore.none"))); return; }
        page.Add(new Form(RestoreWords.Path(_set),
            new Card("restore.what", new ProblemNotice(Form.Problem), new FormSelect("app", "restore.which", Form, [.. kept.Select(n => new Choice(n, "", Text: n))], kept[0]), new Muted("restore.opened_first"))) { Id = "restore-form" });
        page.Add(new ActionBar(null, null, new Button("restore.next", ButtonKind.Primary) { FormId = "restore-form", IconName = Ic.Right }) { Pill = true });
    }
}

internal sealed class ListIfAny(IReadOnlyList<RestoreApp> apps) : IComponent
{
    public void Write(ref Html h)
    {
        if (apps.Count > 0) new RowList(apps.Select(a => (IComponent)new ListRow(null, new Text(a.Stack), new AppLine(a)))).Write(ref h);
    }
}

/// <summary>
/// The one question before the restore (the base's confirm dialog): one sentence with what is replaced, two notices (today's state stays as the way back; how long the app is away). "Put back" starts the job and leads to its page.
/// </summary>
[Page("/backup/restore/{set}/confirm", BasePermissions.Settings, MaxBody = 4096)]
public sealed class RestoreConfirmPage(ReadBackupSet read, RestoreFromBackupByPerson start) : Page
{
    private BackupSetView? _view;
    private string _set = "", _stack = "";

    public override async ValueTask Load(PageContext c)
    {
        _set = RestoreWords.Set(c);
        _stack = c.Query("stack") ?? "";
        var result = await c.Run(read, new ReadSetInput(_set));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        if (_stack == "all" ? !_view.Apps.Any(a => a.Can) : !RestoreWords.Choices(_view).Contains(_stack)) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var set = RestoreWords.Set(c);
        var result = await c.Run(start, new RestoreInput(set, c.Query("stack") ?? ""));
        if (!result.Ok) return PageResult.Again(result.Error!);
        return PageResult.Redirect("/backup/restores/" + RestoreWords.Number(result.Value.Job));
    }

    public override void Define(PageBody page)
    {
        var back = RestoreWords.Path(_set);
        var v = _view;
        var action = back + "/confirm?stack=" + Uri.EscapeDataString(_stack);
        if (v is null) { page.Title("restore.title").AddDialog(new ConfirmDialog("restore.confirm.title", [new ProblemNotice(Form.Problem)], "restore.confirm.go", action, back, danger: false, icon: Ic.Refresh)); return; }
        if (!v.ContentsKnown)                       // no list: no sizes, so nothing about what is replaced or how long it takes
        {
            Ask(page, action, back, [new ProblemNotice(Form.Problem), new El(Tag.P, new SayAt("restore.confirm.text", "when", v.At, ("name", _stack))), Notice.Ok("restore.confirm.keep"), Notice.Warn(new Say("restore.confirm.away_unknown", ("name", _stack)))], _stack);
            return;
        }
        var all = _stack == "all";
        var apps = all ? v.Apps.Where(a => a.Can).ToList() : v.Apps.Where(a => a.Stack == _stack).ToList();
        var minutes = RestoreWords.Minutes(apps.Sum(a => a.Size));
        IComponent sentence = all
            ? new El(Tag.P, new SayAt("restore.confirm.text_all", "when", v.At, ("n", RestoreWords.Number(apps.Count))))
            : new El(Tag.P, new SayAt("restore.confirm.text", "when", v.At, ("name", _stack)), new Text(" "), new T("restore.confirm.replaces"), new Text(" "), new Replaces(apps[0]), new Text("."));
        IComponent[] question =
        [
            new ProblemNotice(Form.Problem),
            sentence,
            Notice.Ok("restore.confirm.keep"),
            Notice.Warn(all ? new Say("restore.confirm.away_all", ("minutes", RestoreWords.Number(minutes))) : new Say("restore.confirm.away", ("name", _stack), ("minutes", RestoreWords.Number(minutes)))),
        ];
        Ask(page, action, back, question, all ? "" : _stack);
    }

    private static void Ask(PageBody page, string action, string back, IComponent[] question, string name) =>
        page.Title("restore.title").AddDialog(new ConfirmDialog("restore.confirm.title", question, "restore.confirm.go", action, back, danger: false, icon: Ic.Refresh)
        {
            TitleValues = [("name", name)],
        });
}

/// <summary>
/// A restore as steps (the base's job with steps, <see cref="JobPanel"/>): while it runs the panel follows it (a poll, and a refresh without script); when it ended the panel says how, and the pill's "⋮" offers "Back to the old state" (puts the point of that restore back). The page can be left:
/// the job runs on in the app.
/// </summary>
[Page("/backup/restores/{job}", BasePermissions.Settings, MaxBody = 4096)]
public sealed class RestoreRunPage(ReadBackupSet read, JobRuns runs) : Page
{
    private RestoreRunView? _run;
    private StepJobView? _view;
    private long _job;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("job"), NumberStyles.None, CultureInfo.InvariantCulture, out _job)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new ReadSetInput(null, _job));
        if (!result.Ok && result.Error!.Code != "not_found" || result.Ok && result.Value.Restore is null) { c.Fail(Error.NotFound()); return; }
        _run = result.Ok ? result.Value.Restore : null;
        var found = await runs.ReadViewAsync(_job, c.Ct);
        if (_run is null || found is null) { c.Fail(Error.NotFound()); return; }
        _view = found.Value.View;
        _run = _run with { State = _view.State, Outcome = _view.Outcome };
    }

    public override void Define(PageBody page)
    {
        var r = _run!;
        page.Title("restore.title").Layout("narrow stack").Back("/backup");
        var running = _view!.State == "running";
        page.Add(new Muted(r.IsBack ? new T("restore.scope_back") : r.Scope == "all" ? new T("restore.scope_all") : new Say("restore.scope_one", ("name", r.Scope ?? ""))));
        page.Add(new JobPanel(_view, BackupDoors.RestoreHref(_job)) { StepPrefix = "restore.step." });
        if (_view.State == "ok") page.Add(new Notice("ok", new T(r.IsBack ? "restore.back_done" : "restore.done")));
        if (_view.State == "ok" && r.CanGoBack) page.Add(new Muted(new T("restore.keep_hint")));
        if (_view.State == "failed" && _view.Outcome is "rs_not_back") page.Add(Notice.Danger("restore.not_back_hint"));
        if (running) return;   // the job panel says itself that the page may be left
        var actions = new List<IComponent> { new LinkButton("/backup", "restore.to_backup", ButtonKind.Primary) { IconName = Ic.Left } };
        if (r.CanGoBack) actions.Add(new LinkButton("/backup/restores/" + RestoreWords.Number(_job) + "/back", "restore.way_back", ButtonKind.Quiet) { IconName = Ic.Refresh, InMenu = true });
        page.Add(new ActionBar(null, null, [.. actions]) { Pill = true });
    }
}

/// <summary>"Back to the old state": the one question before the way back of a restore (what was written since the restore is lost, so it asks once), then the page of its job.</summary>
[Page("/backup/restores/{job}/back", BasePermissions.Settings, MaxBody = 4096)]
public sealed class RestoreBackPage(RestoreWayBack back) : Page
{
    private string _job = "";

    public override ValueTask Load(PageContext c)
    {
        _job = c.Route("job") ?? "";
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _job = c.Route("job") ?? "";
        if (!long.TryParse(_job, NumberStyles.None, CultureInfo.InvariantCulture, out var job)) return PageResult.Again(Error.NotFound());
        var result = await c.Run(back, new WayBackInput(job));
        return result.Ok ? PageResult.Redirect("/backup/restores/" + RestoreWords.Number(result.Value.Job)) : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("restore.way_back").AddDialog(new ConfirmDialog("restore.way_back", [new ProblemNotice(Form.Problem), Notice.Warn(new T("restore.back_warn"))], "restore.way_back", "/backup/restores/" + _job + "/back", "/backup/restores/" + _job, danger: false, icon: Ic.Refresh));
}

/// <summary>The question before the NAS is no backup target any more: its row and stored password go, the sets on the NAS stay.</summary>
[Page("/backup/nas/remove", BasePermissions.Settings, MaxBody = 4096)]
public sealed class NasRemovePage(RemoveNasBackupTargetByPerson remove) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(remove, default);
        return result.Ok ? PageResult.Redirect("/backup", "backup.nas_removed") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("backup.nas_remove").AddDialog(new ConfirmDialog("backup.nas_remove", [new ProblemNotice(Form.Problem), new El(Tag.P, new T("backup.nas_remove_text")), Notice.Info("backup.nas_remove_keep")], "backup.nas_remove", "/backup/nas/remove", "/backup", danger: true, icon: Ic.Trash));
}
