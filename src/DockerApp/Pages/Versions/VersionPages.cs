using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Versions;

/// <summary>
/// One version of a stack's file (slice 4, DECISIONS 72): who made it and why, its difference to the version that runs, and the file as it is. "Put back" leads to the question that makes a NEW version of it. Nothing here changes anything.
/// </summary>
// a file is shown whole, and again as a difference: more than the default 100 kB of HTML
[Page("/stacks/{name}/versions/{n}", "docker.write", MaxBody = 4096), Budget(Kb = 300)]
public sealed class StackVersionPage(ReadStackVersion read, DeployDesk deploy) : Page
{
    private VersionView? _view;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        if (!int.TryParse(c.Route("n"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new StackVersionIn(_name, n));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        var n = v.Row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        page.TitleOf(_name).Sub("versions.one_sub").Back("/stacks/" + _name + "?tab=versions");
        var main = new El(Tag.Div).Class("stack");
        if (!v.Row.Current)
        {
            var head = new El(Tag.Div, new El(Tag.Span, new Say("versions.diff_head", ("n", n), ("current", (v.Current ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture)), ("added", v.Added.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("removed", v.Removed.ToString(System.Globalization.CultureInfo.InvariantCulture))))).Class("dk-dpanel-h");
            IComponent body = v.Added + v.Removed == 0 ? new El(Tag.Div, new QuietLine("info", new T("versions.same"))).Class("dk-pad") : new DiffBox(v.Diff, "edit.diff_label");
            main.Add(new El(Tag.Section, head, body).Class("panel").Class("table-panel"));
        }
        main.Add(new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new TWith("adopt.file_of", "name", _name + " · " + n))).Class("dk-dpanel-h"), new CodeBox(v.Compose, "adopt.file_label")).Class("panel"));
        var facts = new El(Tag.Div,
            new QuietLine("clock", new Sequence().Add(new Moment(v.Row.At))),
            new QuietLine("user", VersionBodies.Who(v.Row)),
            new QuietLine("info", VersionBodies.Note(v.Row.Note))).Class("dk-pad").Class("stack");
        if (v.Row.Current) facts.Add(StackTags.Of(new StackTag("ok", "versions.current", "check-circle")));
        else if (deploy.IsCore(_name)) facts.Add(new LinkButton(VersionBodies.Address(_name, v.Row.Version, "/restore"), "versions.restore_long", ButtonKind.Primary) { IconName = "refresh" });     // a core stack asks first (decision 183)
        else if (v.PointAt is { } at)
        {
            // decision 187: a point from before the update that this step undoes: with the data is the default
            facts.Add(new QuietLine("clock", new SayAt("versions.point_at", "when", at)));
            facts.Add(new PostButton(VersionBodies.Address(_name, v.Row.Version, "/restore"), "versions.restore_data") { Kind = ButtonKind.Primary, Mini = false, IconName = "refresh", Fields = [("data", "1")] });
            facts.Add(new PostButton(VersionBodies.Address(_name, v.Row.Version, "/restore"), "versions.restore_nodata") { Kind = ButtonKind.Tonal, Mini = false, IconName = "refresh" });
        }
        else facts.Add(new PostButton(VersionBodies.Address(_name, v.Row.Version, "/restore"), "versions.restore_long") { Kind = ButtonKind.Primary, Mini = false, IconName = "refresh" });
        var side = new El(Tag.Div, new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new TWith("versions.version_n", "n", n))).Class("dk-dpanel-h"), facts).Class("panel")).Class("stack");
        page.Add(new El(Tag.Div, main, side).Class("dk-grid"));
    }
}

/// <summary>
/// Puts an old version back (decision 165: no question, the button is the confirmation; nothing of the history is deleted, the version that ran stays in the list). The post writes the old file and its settings as the NEXT version, checks it as today's rules see it and rolls it out
/// (under the guard when the stack has a health check). The address only leads to the version.
/// </summary>
[Page("/stacks/{name}/versions/{n}/restore", "docker.write", MaxBody = 4096)]
public sealed class StackVersionRestorePage(RestoreStackVersion restore, DeployDesk deploy) : Page
{
    private string _name = "", _n = "";
    private bool _data;

    private static int N(PageContext c) => int.TryParse(c.Route("n"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

    public override ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _n = c.Route("n") ?? "";
        if (c.Request.Method == "GET" && !deploy.IsCore(_name)) c.Redirect(VersionBodies.Address(_name, N(c)));
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        // "1" with the data, "auto" (the row menu) with it when a point exists for exactly this step, anything else without
        var data = form.Get("data");
        _data = data == "1" || data == "auto" && await deploy.PointForAsync(name, N(c), c.Ct) is not null;
        var result = await c.Run(restore, new RestoreInput(name, N(c), WithData: _data, SkipBackup: form.Get("skip") == "1"));
        if (!result.Ok) return Failed(result.Error!);
        if (result.Value.DeployError == "backup_space") return PageResult.Again(Error.Conflict("backup_space", "There is no room for the backup before the update."));
        return PageResult.Redirect("/stacks/" + name + "?tab=versions", result.Value.DeployError is not null ? "edit.saved_not_started" : EnvTab.Hint(result.Value));
    }

    public override void Define(PageBody page)
    {
        var back = VersionBodies.Address(_name, int.TryParse(_n, out var n) ? n : 1);
        if (Form.Problem is { Code: "backup_space" })
            page.Title("versions.restore.title").AddDialog(NoRoomDialog.Of(back + "/restore", back, "backup.nospace.yes_restore", ("data", _data ? "1" : "0")));
        else if (Form.Problem is null && deploy.IsCore(_name))
            page.Title("versions.restore.title").AddDialog(new ConfirmDialog("versions.restore.title", [new Muted(new TWith("versions.restore.text", "n", _n)), new Muted("versions.restore.note")], "versions.restore", back + "/restore", back, icon: Ic.Left));
        else ActionFailed.Define(page, _name + " · " + _n, back, Form.Problem);
    }
}
