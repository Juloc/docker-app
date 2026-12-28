using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Versions;

/// <summary>
/// The settings of a stack (decision 89): the tab "Umgebung" of the edit page and its small pages (add, change, remove). A value that looks like a secret is dots; "zeigen" opens it for that one variable (the name is in the address, never the value),
/// and without script nothing is shown. Every change is the next version of the stack, saved and rolled out like an edit of the file.
/// </summary>
internal static class EnvTab
{
    public const string Dots = "••••";
    private static string Path(string stack, string tail = "") => "/stacks/" + stack + "/env" + tail;
    private static string Back(string stack) => "/stacks/" + stack + "/edit?tab=env";
    public static IComponent Body(EnvView v, string? shown)
    {
        var help = new Notice("info", new T("env.help"));
        if (v.Why is not null) return new El(Tag.Div, help, new Notice("warn", new T("env.why." + v.Why))).Class("stack");
        if (!v.Exists)
            return new El(Tag.Div, help, new EmptyState(Ic.Plus, "env.none", "env.none.text", Path(v.Stack, "/new"), "env.new", Ic.Plus)).Class("stack");
        Column<EnvRow>[] columns =
        [
            new("env.col.name", static (ref Html h, EnvRow r) => new MonoText(r.Name).Write(ref h)) { Wrap = true },
            new("env.col.value", (ref Html h, EnvRow r) =>
            {
                if (!r.Secret) new MonoText(r.Value ?? "").Write(ref h);
                else if (r.Shown) { new MonoText(r.Value ?? "").Write(ref h); h.Text(" "); new LinkButton(Back(v.Stack), "env.hide", ButtonKind.Quiet) { IconName = "eye-off", Mini = true }.Write(ref h); }
                else { new MonoText(Dots).Write(ref h); h.Text(" "); new LinkButton(Back(v.Stack) + "&show=" + Uri.EscapeDataString(r.Name), "env.show", ButtonKind.Quiet) { IconName = "eye", Mini = true }.Write(ref h); }
            }) { OwnLine = true },
        ];
        var panel = new Table<EnvRow>(v.Rows, columns, "env.empty")
        {
            LabelKey = "env.label", Explorer = true, Key = "env",
            Head = new El(Tag.B, new Say("env.head", ("n", v.Rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
            RowMenu = new TableMenu<EnvRow>(r => RowIds.Of(Path(v.Stack, "/" + Uri.EscapeDataString(r.Name))), MenuItem.Link("env.change", "/go/" + TableMenu<EnvRow>.IdMark + "/edit", Ic.Edit), MenuItem.Link("env.remove", "/go/" + TableMenu<EnvRow>.IdMark + "/remove-env", Ic.Trash)),
        };
        return new El(Tag.Div, help, panel, v.Guarded ? new Muted("env.guarded") : new Text("")).Class("stack");
    }

    public static string Hint(SaveResult s) => s.Outcome == "nothing_changed" ? "edit.nothing_changed" : s.Outcome == "env_own_value" ? "env.saved_own_value" : s.Deploy is { Guarded: true } ? "edit.saved_guarded" : "edit.saved";
    public static string Landing(SaveResult s, string stack) => s.DeployError is null ? Back(stack) : "/stacks/" + stack + "?tab=versions";
    public static string? LandingHint(SaveResult s) => s.DeployError is null ? Hint(s) : "env.saved_not_rolled";
}

/// <summary>
/// What a page says when the app cannot take over what runs because an exception is missing (decision 257): one notice for each, what the stack uses and the key that leads to the question of the exception. The app never allows anything by itself.
/// </summary>
internal static class MissingExceptions
{
    public static IEnumerable<IComponent> Notices(string stack, IReadOnlyList<StackException> needs) => needs.Select(need =>
    {
        var key = "edit.needs." + need.Kind + (need.Kind == "bind_mount" ? need.ReadOnly ? "_ro" : "_rw" : "");
        IComponent detail = new T("edit.needs.why");
        // two services with two images need one each: the image tells them apart
        if (needs.Count(n => (n.Kind, n.Value, n.Target) == (need.Kind, need.Value, need.Target)) > 1) detail = new Sequence().Add(detail).Add(new Text(" ")).Add(DockerApp.Exceptions.ExceptionBodies.ImageLine(need));
        return (IComponent)Notice.State(NoticeKind.Warn, new Say(key, ("value", need.Value), ("target", need.Target ?? "")), detail,
            new LinkButton(DockerApp.Exceptions.ExceptionBodies.AskAddress(stack, need, "edit"), "exceptions.allow", ButtonKind.Tonal) { IconName = "check" });
    });

    /// <summary>The error of a refused save says the same thing with less: the notices stand for it.</summary>
    public static bool Says(IReadOnlyList<StackException> needs, Error? problem) => needs.Count > 0 && problem?.Code == "running_newer";
}

/// <summary>Add a variable.</summary>
[Page("/stacks/{name}/env/new", "docker.write", MaxBody = 16_384)]
public sealed class StackEnvNewPage(ReadStackEnv read, SaveStackEnv save, TakeRunningForEdit take) : Page
{
    private EnvView? _v;
    private string _name = "", form0 = "";
    private IReadOnlyList<StackException> _needs = [];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var taken = await c.Run(take, new StackName(_name));            // the settings of what runs (decision 213)
        _needs = taken.Ok ? taken.Value!.Needs : [];
        var r = await c.Run(read, new StackEnvIn(_name));
        if (!r.Ok) { c.Fail(r.Error!); return; }
        _v = r.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);                                                  // the choice of services and what stands in the way are shown again
        form0 = form.Get("base");
        int? basis = int.TryParse(form.Get("base"), out var b) ? b : null;
        var r = await c.Run(save, new EnvSaveInput(_name, "add", form.Get("name").Trim(), form.Get("value"), basis, form.Get("service") is { Length: > 0 } chosen ? chosen : null));
        return !r.Ok ? Failed(r.Error!) : PageResult.Redirect(EnvTab.Landing(r.Value, _name), EnvTab.LandingHint(r.Value));
    }

    public override void Define(PageBody page)
    {
        page.Title("env.new.title").Back("/stacks/" + _name + "/edit?tab=env").Layout("narrow stack");
        foreach (var notice in MissingExceptions.Notices(_name, _needs)) page.Add(notice);
        var fields = new List<IComponent>
        {
            new HiddenField("base", _v?.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? form0),
            new FormControl("name", "env.field.name", Form, maxLength: 128, start: "").Required().Hint("env.field.name_hint").Hints("off").Raw(),
            new FormControl("value", "env.field.value", Form, maxLength: 4000, start: "").Hint("env.field.value_hint").Hints("off").Raw(),
        };
        // one service: no question; several: which of them gets it
        if (_v?.Services is { Count: > 1 } services)
            fields.Add(new FormSelect("service", "env.field.service", Form, [.. services.Select(s => new Choice(s, "", Text: s)), new Choice(EnvSaveInput.EveryService, "env.field.service_all")], EnvSaveInput.EveryService));
        page.Add(new Card(null, MissingExceptions.Says(_needs, Form.Problem) ? new Text("") : new ProblemNotice(Form.Problem), new Form("/stacks/" + _name + "/env/new", [.. fields]) { Id = "env-new" }));
        page.Add(new Muted("env.new.note"));
        page.Add(new ActionBar(null, null, new LinkButton("/stacks/" + _name + "/edit?tab=env", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("env.save", ButtonKind.Primary) { FormId = "env-new", IconName = "check" }) { Pill = true });
    }
}

/// <summary>Change the value of a variable. A secret is not filled in: an empty field keeps it.</summary>
[Page("/stacks/{name}/env/{var}/edit", "docker.write", MaxBody = 16_384)]
public sealed class StackEnvChangePage(ReadStackEnv read, SaveStackEnv save, TakeRunningForEdit take) : Page
{
    private EnvView _v = null!;
    private EnvRow _row = null!;
    private string _name = "", _var = "";
    private IReadOnlyList<StackException> _needs = [];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _var = c.Route("var") ?? "";
        var taken = await c.Run(take, new StackName(_name));            // the settings of what runs (decision 213)
        _needs = taken.Ok ? taken.Value!.Needs : [];
        var r = await c.Run(read, new StackEnvIn(_name, null, _var));
        if (!r.Ok) { c.Fail(r.Error!); return; }
        _v = r.Value;
        _row = _v.Rows[0];
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (_v is null) return Failed(Error.NotFound());
        var value = form.Get("value");
        if (_row.Secret && value.Length == 0) return PageResult.Redirect("/stacks/" + _name + "/edit?tab=env");
        var r = await c.Run(save, new EnvSaveInput(_name, "set", _var, value, _v.Version));
        return !r.Ok ? Failed(r.Error!) : PageResult.Redirect(EnvTab.Landing(r.Value, _name), EnvTab.LandingHint(r.Value));
    }

    public override void Define(PageBody page)
    {
        page.TitleOf(_var).Sub("env.change.sub").Back("/stacks/" + _name + "/edit?tab=env").Layout("narrow stack");
        foreach (var notice in MissingExceptions.Notices(_name, _needs)) page.Add(notice);
        page.Add(new Card(null, MissingExceptions.Says(_needs, Form.Problem) ? new Text("") : new ProblemNotice(Form.Problem),
            new Form("/stacks/" + _name + "/env/" + Uri.EscapeDataString(_var) + "/edit",
                new FormControl("value", "env.field.value", Form, maxLength: 4000, start: _row.Secret ? "" : _row.Value ?? "").Hint(_row.Secret ? "env.field.secret_hint" : "env.field.value_hint").Hints("off").Raw()) { Id = "env-change" }));
        page.Add(new ActionBar(null, null, new LinkButton("/stacks/" + _name + "/edit?tab=env", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("env.save", ButtonKind.Primary) { FormId = "env-change", IconName = "check" }) { Pill = true });
    }
}

/// <summary>The question before a variable goes.</summary>
[Page("/stacks/{name}/env/{var}/remove", "docker.write", MaxBody = 4096)]
public sealed class StackEnvRemovePage(ReadStackEnv read, SaveStackEnv save, TakeRunningForEdit take) : Page
{
    private EnvView _v = null!;
    private string _name = "", _var = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _var = c.Route("var") ?? "";
        await c.Run(take, new StackName(_name));                        // the settings of what runs (decision 213)
        var r = await c.Run(read, new StackEnvIn(_name, null, _var));
        if (!r.Ok) { c.Fail(r.Error!); return; }
        _v = r.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _name = c.Route("name") ?? "";
        _var = c.Route("var") ?? "";
        var r = await c.Run(save, new EnvSaveInput(_name, "remove", _var, null, null));
        if (!r.Ok) await Load(c);                                       // the question is shown again
        return !r.Ok ? Failed(r.Error!) : PageResult.Redirect(EnvTab.Landing(r.Value, _name), EnvTab.LandingHint(r.Value));
    }

    public override void Define(PageBody page)
    {
        var back = "/stacks/" + _name + "/edit?tab=env";
        var question = new List<IComponent> { new Muted(new TWith("env.remove.text", "name", _var)) };
        // (decision 258) what happens to the Compose file, and where the name stays
        if (_v.Listed) question.Add(new Muted("env.remove.line"));
        if (_v.Places.Count > 0)
        {
            var number = System.Globalization.CultureInfo.InvariantCulture;
            var places = new Sequence();
            var first = true;
            foreach (var p in _v.Places.Take(20))
            {
                if (!first) places.Add(new Text("; "));
                first = false;
                places.Add(p.Service is { } service ? new Say("env.remove.place", ("service", service), ("line", p.Line.ToString(number))) : new TWith("env.remove.place_line", "line", p.Line.ToString(number)));
            }
            question.Add(new Muted(new Sequence().Add(new T("env.remove.still")).Add(new Text(" ")).Add(places)));
        }
        question.Add(new Muted("env.remove.keeps"));
        page.Title("env.remove.title").AddDialog(new ConfirmDialog("env.remove.title", [.. question], "env.remove", "/stacks/" + _name + "/env/" + Uri.EscapeDataString(_var) + "/remove", back, danger: true, icon: Ic.Trash));
    }
}
