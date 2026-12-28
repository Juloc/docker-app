using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Versions;

/// <summary>
/// One change of a stack's settings as a window over the settings page (decision 264): a variable, a storage place, a port or the program, with its two or three fields and one key that saves the next version and rolls it out. A refusal stands in the
/// window in plain words and what was typed stays; a question comes only when something would be lost or an older image would start.
/// </summary>
[Page("/stacks/{name}/change/{what}", "docker.write", MaxBody = 16_384), Budget(Kb = 100, Trips = 4)]
public sealed class StackChangePage(ReadStackSettings read, SaveStackSetting save, TakeRunningForEdit take, DockerApp.Exceptions.GrantException grant) : Page
{
    private const string NewPlace = "+";
    private string _name = "", _what = "", _service = "", _var = "";
    private int? _index;
    private bool _remove, _reach;
    private StackSettingsView? _view;
    private SettingSaved? _answer;
    private IReadOnlyList<StackException> _needs = [];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _what = c.Route("what") ?? "";
        if (_what is not ("var" or "storage" or "port" or "program")) { c.Fail(Error.NotFound()); return; }
        _service = c.Query("svc") ?? "";
        _var = c.Query("var") ?? "";
        _index = int.TryParse(c.Query("i"), out var i) ? i : null;
        _remove = c.Query("remove") == "1";
        _reach = c.Query("reach") == "1";
        await Read(c);
    }

    private async Task Read(PageContext c)
    {
        var taken = await c.Run(take, new StackName(_name));
        _needs = taken.Ok ? taken.Value!.Needs : [];
        var result = await c.Run(read, new StackSettingsIn(_name, null, _service.Length > 0 ? _service : null, _remove && _var.Length > 0 ? _var : null));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        if (_view.Why is not null) c.Redirect(SettingsAddress.Of(_name));
    }

    private SettingService? Current => _view!.Settings.Services.FirstOrDefault(s => s.Name == _service) ?? (_view.Settings.Services.Count > 0 ? _view.Settings.Services[0] : null);

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (_view is null) return Failed(Error.NotFound());
        // the key on the settings page that brings a value of .env into the only service
        var reach = form.Get("do") == "reach";
        string Field(string name) => form.Get(name).Trim();
        var service = form.Get("svc") is { Length: > 0 } chosen ? chosen : _service.Length > 0 ? _service : Current?.Name ?? "";
        // the window of "Add" says itself what is added
        var adding = !reach && !_remove && !_reach && _var.Length == 0 && _index is null && _what != "program";
        var what = adding && form.Get("add") is "var" or "storage" or "port" ? form.Get("add") : _what;
        if (adding && what == "var") service = form.Get("svcv") is { Length: > 0 } picked ? picked : Current?.Name ?? "";
        var change = what switch
        {
            "var" when reach => new SettingChange("var.reach", form.Get("svc"), form.Get("var")),
            "var" when _reach => new SettingChange("var.reach", service, _var),
            "var" when _remove => new SettingChange("var.remove", _service.Length > 0 ? _service : null, _var),
            "var" when _var.Length > 0 => new SettingChange("var.set", _service.Length > 0 ? _service : null, _var, form.Get("value")),
            "var" => new SettingChange("var.add", service, Field("name"), form.Get("value")),
            "storage" when _remove => new SettingChange("storage.remove", service, Index: _index),
            "storage" when _index is not null => new SettingChange("storage.set", service, Index: _index, Target: Field("target"), ReadOnly: form.Get("ro") == "1"),
            "storage" => new SettingChange("storage.add", service, Source: Source(form), Target: Field("target"), ReadOnly: form.Get("ro") == "1"),
            "port" when _remove => new SettingChange("port.remove", service, Index: _index),
            "port" => new SettingChange("port.set", service, Index: _index, Host: Field("host"), Container: Field("container"), OwnOnly: form.Get("reach") == "own"),
            _ => new SettingChange("program", service, Image: Field("image"), Restart: form.Get("restart")),
        };
        // a secret is not filled in: an empty field keeps it
        if (change.What == "var.set" && change.Value is { Length: 0 } && Variable() is { Secret: true }) return PageResult.Redirect(SettingsAddress.Of(_name));
        int? basis = int.TryParse(form.Get("base"), out var b) ? b : null;
        var r = await c.Run(save, new SettingSaveInput(_name, change, basis, form.Get("sure") == "1"));
        // "Allow and save" (decision 265): only what the window showed is allowed, and only when the check still asks for exactly that; the service lets nobody but a person in the browser say yes
        if (r.Ok && form.Get("allow") is { Length: > 0 } shown && Asked(r.Value.Refusals) is { } needs && Names(needs) == shown)
        {
            foreach (var need in needs)
                if (await c.Run(grant, new NewException(_name, need.Kind, need.Value, need.Target ?? "", need.ReadOnly, false, "", need.Image)) is { Ok: false } refused) return Failed(refused.Error!);
            r = await c.Run(save, new SettingSaveInput(_name, change, basis, form.Get("sure") == "1"));
        }
        if (!r.Ok) return r.Error!.Code == "env_unchanged" ? PageResult.Redirect(SettingsAddress.Of(_name), "edit.nothing_changed") : Failed(r.Error!);
        if (r.Value.Saved is not null) return Saved.Lead(r.Value, _name);
        // shown again with what was typed (and, for a question, the same key once more)
        _answer = r.Value;
        return PageResult.Again(Error.Conflict(r.Value.Refusals.Count > 0 ? "unsafe_compose" : "set_question", "Nothing was saved yet."));
    }

    /// <summary>What an exception could allow, when that is all the check has against the change; null otherwise.</summary>
    private static List<StackException>? Asked(IReadOnlyList<Finding> refusals) =>
        refusals.Count > 0 && refusals.All(f => f.Needs is not null) ? [.. refusals.Select(f => f.Needs!).Distinct()] : null;

    private static string Names(List<StackException> needs) => string.Join('|', needs.Select(n => n.WithImage));

    private static string Source(FormData form) =>
        form.Get("kind") == "folder" ? form.Get("path").Trim()
        : form.Get("place") is { Length: > 0 } place && place != NewPlace ? place
        // a folder is chosen as such: a name never starts with a slash
        : form.Get("new").Trim() is var name && name.StartsWith('/') ? "?" : name;

    private SettingVar? Variable() => _service.Length > 0
        ? _view!.Settings.Services.FirstOrDefault(s => s.Name == _service)?.Variables.FirstOrDefault(v => v.Name == _var)
        : _view!.Settings.Loose.FirstOrDefault(v => v.Name == _var);

    private string Version => _view!.Version?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

    public override void Define(PageBody page)
    {
        var back = SettingsAddress.Of(_name);
        var services = _view!.Settings.Services;
        var s = Current;
        var head = new List<IComponent>();
        var problem = Form.Problem;
        if (_answer is null && !MissingExceptions.Says(_needs, problem)) head.Add(new ProblemNotice(problem));
        head.AddRange(MissingExceptions.Notices(_name, _needs));
        var sure = false;
        string? allow = null;
        if (_answer is { } answer)
        {
            if (Asked(answer.Refusals) is { } needs) { allow = Names(needs); head.Add(Findings.Asked(needs)); }
            else if (answer.Refusals.Count > 0) head.AddRange(Findings.Refused(_name, answer.Refusals));
            else
            {
                sure = true;
                if (answer.Older) head.Add(Notice.Warn("set.older"));
                if (answer.Loses.Count > 0) head.Add(Findings.Taken(answer.Loses));
            }
        }

        if (_remove) { Question(page, head, sure, back); return; }

        var fields = new List<IComponent>(head);
        var title = "set.title." + _what;
        (string Name, string Value)[]? words = null;
        switch (_what)
        {
            case "var" when _reach:
                title = "set.title.reach"; words = [("name", _var)];
                if (services.Count > 1) fields.Add(new FormSelect("svc", "env.field.service", Form, [.. services.Select(x => new Choice(x.Name, "", Text: x.Name)), new Choice("*", "env.field.service_all")], services[0].Name));
                fields.Add(new Muted("set.reach.text"));
                break;
            case "var" when _var.Length > 0:
                title = "set.title.var_change"; words = [("name", _var)];
                var v = Variable();
                if (v is null) { page.Title(title).AddDialog(new ConfirmDialog("set.title.gone", [new Muted("set.gone")], "common.close", back, back, danger: false, icon: Ic.X)); return; }
                fields.Add(new FormControl("value", "env.field.value", Form, maxLength: 4000, start: v.Secret ? "" : v.Value ?? "").Hint(v.Secret ? "env.field.secret_hint" : "env.field.value_hint").Hints("off").Raw().Autofocus());
                break;
            case "storage" when _index is { } at:
                title = "set.title.storage_change";
                var m = s?.Mounts?.FirstOrDefault(x => x.Index == at);
                fields.Add(new FormControl("target", "set.storage.target", Form, maxLength: 500, start: m?.Target ?? "").Hint("set.storage.target_hint").Hints("off").Raw().Autofocus());
                fields.Add(new FormCheck("ro", "set.storage.ro", Form, m?.ReadOnly ?? false));
                break;
            case "port" when _index is { } at:
                title = "set.title.port_change";
                Port(fields, s?.Ports?.FirstOrDefault(x => x.Index == at));
                break;
            case "program":
                words = [("name", s?.Name ?? "")];
                if (s is { ImageEditable: true }) fields.Add(new FormControl("image", "set.program.image", Form, maxLength: 255, start: s.Image).Required().Hint("set.program.image_hint").Hints("off").Raw());
                if (s is { RestartEditable: true })
                {
                    var rules = new List<string> { "", "no", "always", "unless-stopped", "on-failure" };
                    if (!rules.Contains(s.Restart)) rules.Add(s.Restart);
                    fields.Add(new FormSelect("restart", "set.program.restart", Form, [.. rules.Select(r => r.StartsWith("on-failure:", StringComparison.Ordinal) ? new Choice(r, "set.restart.on-failure") : new Choice(r, "set.restart." + (r.Length == 0 ? "none" : r)))], s.Restart));
                }
                break;
            default:
                title = "set.title.add";
                Add(fields, services);
                break;
        }
        var hidden = new List<(string, string)> { ("base", Version) };
        if (sure) hidden.Add(("sure", "1"));
        if (allow is not null) hidden.Add(("allow", allow));
        Titled(page, title, words).AddDialog(new FormDialog<object>(title, Address(), back, this, _ => fields)
        {
            Hidden = hidden, Over = false, TitleValues = words, FormId = "change", SubmitKey = allow is not null ? "set.allow.save" : sure ? "set.save_anyway" : "common.save",
        });
    }

    private void Port(List<IComponent> fields, SettingPort? p)
    {
        fields.Add(new FormControl("host", "set.port.host", Form, maxLength: 11, start: p?.Host ?? "").Hints("off", "numeric"));
        fields.Add(new FormControl("container", "set.port.container", Form, maxLength: 11, start: p?.Container ?? "").Hints("off", "numeric"));
        fields.Add(new FormSegmented("reach", "set.port.reach", Form, [new("own", "set.port.own"), new("net", "set.port.net")], p is { OwnOnly: true } ? "own" : "net"));
    }

    // one window for everything that can be added: a choice of three, and under it the fields of the chosen one. A hidden field may not be required (it would block the key), so the server says what is missing
    private void Add(List<IComponent> fields, IReadOnlyList<SettingService> services)
    {
        fields.Add(new FormSegmented("add", "set.add.kind", Form, [new("var", "set.act.var"), new("storage", "set.act.storage"), new("port", "set.act.port")], _what));
        var choices = services.Select(x => new Choice(x.Name, "", Text: x.Name)).ToList();
        var variable = new List<IComponent>();
        if (services.Count > 1)
        {
            variable.Add(new FormSelect("svcv", "env.field.service", Form, [.. choices, new Choice("*", "env.field.service_all")], services[0].Name));
            fields.Add(new ShownWhen(Form, "add", ["storage", "port"], new FormSelect("svc", "env.field.service", Form, [.. choices], services[0].Name)));
        }
        variable.Add(new FormControl("name", "env.field.name", Form, maxLength: 128).Hint("env.field.name_hint").Hints("off").Raw().Autofocus());
        variable.Add(new FormControl("value", "env.field.value", Form, maxLength: 4000).Hints("off").Raw());
        fields.Add(new ShownWhen(Form, "add", ["var"], [.. variable]));
        var places = _view!.Settings.OwnPlaces;
        var name = new FormControl("new", "set.storage.name", Form, maxLength: 128).Hint("set.storage.name_hint").Hints("off").Raw();
        var own = new List<IComponent>();
        if (places.Count > 0)
        {
            own.Add(new FormSelect("place", "set.storage.place", Form, [.. places.Select(p => new Choice(p, "", Text: p)), new Choice(NewPlace, "set.storage.place.new")], NewPlace));
            own.Add(new ShownWhen(Form, "place", [NewPlace], name));
        }
        else own.Add(name);
        fields.Add(new ShownWhen(Form, "add", ["storage"],
            new FormSegmented("kind", "set.storage.kind", Form, [new("own", "set.storage.kind.own"), new("folder", "set.storage.kind.folder")], "own"),
            new ShownWhen(Form, "kind", ["own"], [.. own]),
            new ShownWhen(Form, "kind", ["folder"], new FormControl("path", "set.storage.path", Form, maxLength: 500).Hint("set.storage.permission").Hints("off").Raw()),
            new FormControl("target", "set.storage.target", Form, maxLength: 500).Hint("set.storage.target_hint").Hints("off").Raw(),
            new FormCheck("ro", "set.storage.ro", Form)));
        var port = new List<IComponent>();
        Port(port, null);
        fields.Add(new ShownWhen(Form, "add", ["port"], [.. port]));
    }

    // the tab's name: a title with a name in it is named by the name alone
    private static PageBody Titled(PageBody page, string key, (string Name, string Value)[]? words) => words is [var word] ? page.TitleOf(word.Value) : page.Title(key);

    private string Address() => SettingsAddress.Change(_name, _what, _service.Length > 0 ? _service : null, _var.Length > 0 ? _var : null, _index, _remove, _reach);

    // the question before something goes
    private void Question(PageBody page, List<IComponent> head, bool sure, string back)
    {
        var question = new List<IComponent>(head);
        var title = "set.remove." + _what;
        (string, string)[] words;
        switch (_what)
        {
            case "var":
                words = [("name", _var)];
                question.Add(new Muted("set.remove.var_text"));
                if (_view!.Places.Count > 0)
                {
                    var number = System.Globalization.CultureInfo.InvariantCulture;
                    var places = new Sequence();
                    var first = true;
                    foreach (var p in _view.Places.Take(20))
                    {
                        if (!first) places.Add(new Text("; "));
                        first = false;
                        places.Add(p.Service is { } service ? new Say("env.remove.place", ("service", service), ("line", p.Line.ToString(number))) : new TWith("env.remove.place_line", "line", p.Line.ToString(number)));
                    }
                    question.Add(new Muted(new Sequence().Add(new T("env.remove.still")).Add(new Text(" ")).Add(places)));
                }
                break;
            case "storage":
                var m = Current?.Mounts?.FirstOrDefault(x => x.Index == _index);
                words = [("name", m?.Target ?? "")];
                question.Add(new Muted(m is { Folder: true } ? "set.remove.folder_text" : "set.remove.storage_text"));
                break;
            default:
                var port = Current?.Ports?.FirstOrDefault(x => x.Index == _index);
                words = [("name", port is null ? "" : port.Host.Length > 0 ? port.Host : port.Container)];
                question.Add(new Muted("set.remove.port_text"));
                break;
        }
        Titled(page, title, words).AddDialog(new ConfirmDialog(title, [.. question], sure ? "set.save_anyway" : "env.remove", Address(), back, danger: true, icon: Ic.Trash)
        {
            TitleValues = words, Fields = sure ? [new HiddenField("base", Version), new HiddenField("sure", "1")] : [new HiddenField("base", Version)],
        });
    }
}
