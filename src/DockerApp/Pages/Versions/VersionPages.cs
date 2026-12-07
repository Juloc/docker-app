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
[Page("/stacks/{name}/versions/{n}", "docker.read", MaxBody = 4096), Budget(Kb = 300)]
public sealed class StackVersionPage(ReadStackVersion read) : Page
{
    private VersionView? _view;
    private bool _canWrite;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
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
            IComponent body = v.Added + v.Removed == 0 ? new El(Tag.Div, KitParts.Quiet("info", new T("versions.same"))).Class("dk-pad") : new DiffBox(v.Diff, "edit.diff_label");
            main.Add(new El(Tag.Section, head, body).Class("panel").Class("table-panel"));
        }
        main.Add(new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new TWith("adopt.file_of", "name", _name + " · " + n))).Class("dk-dpanel-h"), new CodeBox(v.Compose, "adopt.file_label")).Class("panel"));
        var facts = new El(Tag.Div,
            KitParts.Quiet("clock", new Sequence().Add(new Moment(v.Row.At))),
            KitParts.Quiet("user", VersionBodies.Who(v.Row)),
            KitParts.Quiet("info", VersionBodies.Note(v.Row.Note))).Class("dk-pad").Class("stack");
        if (v.Row.Current) facts.Add(StackTags.Of(new StackTag("ok", "versions.current", "check-circle")));
        else if (_canWrite) facts.Add(new LinkButton(VersionBodies.Address(_name, v.Row.Version, "/restore"), "versions.restore_long", ButtonKind.Primary) { IconName = "refresh" });
        var side = new El(Tag.Div, new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new TWith("versions.version_n", "n", n))).Class("dk-dpanel-h"), facts).Class("panel")).Class("stack");
        page.Add(new El(Tag.Div, main, side).Class("dk-grid"));
    }
}

/// <summary>
/// The question before an old version is put back (DECISIONS 67 style: one click and one question, works without script, no step-up). The answer writes the old file and its settings as the NEXT version, checks it as today's rules see it and rolls it out
/// (under the guard when the stack has a health check). Nothing of the history is deleted: the version that ran stays in the list.
/// </summary>
[Page("/stacks/{name}/versions/{n}/restore", "docker.write", MaxBody = 4096)]
public sealed class StackVersionRestorePage(ReadStackVersion read, RestoreStackVersion restore) : Page
{
    private VersionView? _view;
    private string _name = "";

    private static int N(PageContext c) => int.TryParse(c.Route("n"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var result = await c.Run(read, new StackVersionIn(_name, N(c)));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        if (_view.Row.Current) c.Fail(Error.Conflict("already_current", "This version runs now."));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        var result = await c.Run(restore, new RestoreInput(name, N(c), form.Get("dump") == "1"));
        if (!result.Ok) return Failed(result.Error!);
        return PageResult.Redirect("/stacks/" + name + "?tab=versions", result.Value.DeployError is not null ? "edit.saved_not_started" : result.Value.Deploy!.Guarded ? "edit.saved_guarded" : "edit.saved");
    }

    public override void Define(PageBody page)
    {
        var n = _view!.Row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var question = new List<IComponent> { new Muted(new TWith("versions.restore.text", "n", n)), new Muted("versions.restore.note") };
        if (_view.Guarded) question.Add(new FormCheck("dump", "edit.dump_taken", Form));
        page.Title("versions.restore.title").AddDialog(new ConfirmDialog("versions.restore.title", [.. question], "versions.restore", VersionBodies.Address(_name, _view.Row.Version, "/restore"), VersionBodies.Address(_name, _view.Row.Version), danger: false, icon: Ic.Refresh, problem: Form.Problem));
    }
}
