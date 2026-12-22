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
            if (i > 0) new T("restore.what.and").Write(ref h);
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

/// <summary>
/// The apps of a set as a radio group, one choice for each app that can be put back (<c>choices</c> and <c>choice</c> of the base's choice tiles, with the app's name as data in the title). Stopgap: the base's <see cref="ChoiceTiles"/> takes text keys only;
/// the base chief chat is told (base request), and this part goes when the base has tiles from data.
/// </summary>
internal sealed class AppChoices(string name, string labelKey, IReadOnlyList<RestoreApp> apps, string chosen) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("choices"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var a in apps)
        {
            h.Open(Tag.Label); h.Class("choice"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, a.Stack); if (a.Stack == chosen) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.Class("choice-title"u8); h.Text(a.Stack); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("choice-line"u8); new AppLine(a).Write(ref h); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
    }
}

internal static class RestoreWords
{
    public static string Set(PageContext c) => c.Route("set") ?? "";

    public static string Path(string set, string tail = "") => "/backup/restore/" + set + tail;

    /// <summary>About how long an app is away: a minute for the stop and start and a minute for each 200 MB; never shown as less than one.</summary>
    public static int Minutes(long bytes) => (int)Math.Clamp(1 + bytes / (200L << 20), 1, 600);

    public static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);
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
        page.Add(new Card("restore.set_card",
            new Facts(("restore.fact.set", new Stamped(v.At)), ("restore.fact.kind", new T("backup.kind." + v.Kind)), ("restore.fact.size", new SayBytes("backup.size_value", [("size", v.SizeBytes)])),
                ("restore.fact.apps", new Say("restore.fact.apps_value", ("n", RestoreWords.Number(v.Apps.Count)))))));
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
        var can = result.Value.Apps.Where(a => a.Can).Select(a => a.Stack).ToList();
        if (form.Get("art") == "all" && can.Count > 0) return PageResult.Redirect(RestoreWords.Path(set, "/confirm?stack=all"));
        if (form.Get("art") != "all" && form.Get("app") is { } app && can.Contains(app)) return PageResult.Redirect(RestoreWords.Path(set, "/confirm?stack=" + Uri.EscapeDataString(app)));
        return PageResult.Again(Error.Invalid("restore_choose", "Choose what should go back."));
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        page.Title("restore.title").Back("/backup").Layout("narrow stack");
        page.Add(new Card("restore.set_card",
            new Facts(("restore.fact.set", new Stamped(v.At)), ("restore.fact.size", new SayBytes("backup.size_value", [("size", v.SizeBytes)])),
                ("restore.fact.apps", new Say("restore.fact.apps_value", ("n", RestoreWords.Number(v.Apps.Count)))))));
        var can = v.Apps.Where(a => a.Can).ToList();
        if (!v.ContentsKnown) { page.Add(new Card(null, Notice.Info("restore.contents_unknown"))); return; }
        if (can.Count == 0) { page.Add(new Card(null, Notice.Info("restore.none"), new ListIfAny(v.Apps))); return; }
        var tiles = new Tile[] { new("app", "restore.tile.app", "restore.tile.app_line"), new("all", "restore.tile.all", "restore.tile.all_line") };
        page.Add(new Form(RestoreWords.Path(_set),
            new Card("restore.what", new ProblemNotice(Form.Problem), new ChoiceTiles("art", "restore.art", Form, tiles, "app")),
            new Card("restore.which", new AppChoices("app", "restore.which", can, can[0].Stack), new El(Tag.P, new T("restore.which_hint")).Class("muted"))) { Id = "restore-form" });
        if (v.Apps.Any(a => !a.Can)) page.Add(new Card("restore.not_here", new RowList(v.Apps.Where(a => !a.Can).Select(a => (IComponent)new ListRow(null, new Text(a.Stack), new AppLine(a))))));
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
        if (_stack != "all" && !_view.Apps.Any(a => a.Stack == _stack && a.Can)) c.Fail(Error.NotFound());
        if (_stack == "all" && !_view.Apps.Any(a => a.Can)) c.Fail(Error.NotFound());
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
        page.Title("restore.title").AddDialog(new ConfirmDialog("restore.confirm.title", question, "restore.confirm.go", action, back, danger: false, icon: Ic.Refresh)
        {
            TitleValues = [("name", all ? "" : _stack)],
        });
    }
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
        page.Add(new El(Tag.P, r.IsBack ? new T("restore.scope_back") : r.Scope == "all" ? new T("restore.scope_all") : new Say("restore.scope_one", ("name", r.Scope ?? ""))).Class("muted"));
        page.Add(new JobPanel(_view, BackupDoors.RestoreHref(_job)) { StepPrefix = "restore.step." });
        if (_view.State == "ok") page.Add(new Notice("ok", new T(r.IsBack ? "restore.back_done" : "restore.done")));
        if (_view.State == "ok" && !r.IsBack) page.Add(new El(Tag.P, new T("restore.keep_hint")).Class("muted"));
        if (_view.State == "failed" && _view.Outcome is "rs_not_back") page.Add(Notice.Danger("restore.not_back_hint"));
        if (running) { page.Add(new El(Tag.P, new T("restore.leave")).Class("muted")); return; }
        var actions = new List<IComponent> { new LinkButton("/backup", "restore.to_backup", ButtonKind.Primary) { IconName = Ic.Left } };
        if (r.CanGoBack) actions.Add(new PostButton("/backup/restores/" + RestoreWords.Number(_job) + "/back", "restore.way_back") { Kind = ButtonKind.Quiet, Mini = false, IconName = Ic.Refresh });
        page.Add(new ActionBar(null, null, [.. actions]) { Pill = true });
    }
}

/// <summary>"Back to the old state": starts the way back of a restore (a post that acts at once, the old state is what the restore kept for this) and leads to the page of its job.</summary>
[Page("/backup/restores/{job}/back", BasePermissions.Settings, MaxBody = 4096)]
public sealed class RestoreBackPage(RestoreWayBack back) : Page
{
    private string _job = "";

    public override ValueTask Load(PageContext c)
    {
        _job = c.Route("job") ?? "";
        if (c.Request.Method == "GET") c.Redirect("/backup/restores/" + _job);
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
        page.Title("restore.way_back").AddDialog(new ConfirmDialog("restore.way_back", [new ProblemNotice(Form.Problem)], "restore.way_back", "/backup/restores/" + _job + "/back", "/backup/restores/" + _job, danger: false, icon: Ic.Refresh));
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
