using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Deploy;
using DockerApp.Drift;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Versions;

/// <summary>
/// Editing a stack's file (slice 4, DECISIONS 58, 72): as a form (the image, the restart rule, the ports, the environment and the volumes of each service) or as the whole text. Either way the next step is the same: "Check" shows what the check says, the difference to
/// the version that runs and what a roll-out would do; only then "Save and roll out" saves the next version and deploys it (under the guard when the stack has a health check). A file the form cannot hold is offered as text only. Works without script. The settings
/// (the .env text) are never shown here and stay as they are; a secret in the environment of the file is shown as dots and kept unless a new value is typed.
/// </summary>
// the text of a file is up to 700 lines, shown in the box and again in the difference: more than the default 100 kB of HTML; a file is sent back whole (MaxBody)
[Page("/stacks/{name}/edit", "docker.write", MaxBody = 700_000), Budget(Kb = 300, Trips = 4)]   // the head and the exceptions card of the stack page are on this page too (one more trip than a plain editor)
public sealed class StackEditPage(ReadStackFile read, PreviewStackForm previewForm, PreviewStackText previewText, SaveStackVersion save, PreviewStackSealed previewSealed, SaveStackSealed saveSealed, ReadStackEnv readEnv, StackHeads heads, DockerApp.Exceptions.ReadExceptions readExceptions, TakeRunningForEdit take, DockerApp.Updates.UpdateScanner updates) : Page
{
    public const string Mask = "••••";
    private static readonly string[] Rules = ["", "no", "always", "unless-stopped", "on-failure"];

    private StackFile? _file;
    private string _name = "", _tab = "form";
    private EditPreview? _preview;
    private SaveResult? _saved;
    private bool _forceText;
    private EnvView? _env;
    private string? _show;
    private string? _draft;         // the text the person was working on, when a step leads back to the editor
    private string? _sealed;        // the form's new values for .env, carried sealed with that text
    private StackLine? _head;
    private bool _unkeptEnv;
    private DockerApp.Stacks.ExceptionList? _exceptions;
    private IReadOnlyList<ImageGap> _gaps = [];
    private IReadOnlyList<StackException> _needs = [];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        // the head of the stack's page (its state and actions): from the last look at the machine, no call and no trip; a stack that is not shown has only its name
        _head = heads.Of(_name, null, null);
        var taken = await c.Run(take, new StackName(_name));            // the file and the settings of what runs (decision 213)
        _gaps = taken.Ok ? taken.Value!.Gaps : [];
        _needs = taken.Ok ? taken.Value!.Needs : [];
        if (c.Query("tab") == "env")
        {
            // the settings are read on their own: one read of the version, not two (the page's budget)
            _tab = "env";
            _show = c.Query("show");
            var env = await c.Run(readEnv, new StackEnvIn(_name, _show));
            // a live stack that is not kept has no settings of the app's yet (F32): the tab says so, the first save of the file takes it over
            if (!env.Ok && env.Error!.Code == "not_found" && _head is not null) { _tab = "env"; _unkeptEnv = true; return; }
            if (!env.Ok) { c.Fail(env.Error!); return; }
            _env = env.Value;
            return;
        }
        var result = await c.Run(read, new StackName(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _file = result.Value;
        _head = _file.Kept ? heads.Of(_name, _file.Kind, _file.Row.Version) : heads.Of(_name, null, null);
        var held = await c.Run(readExceptions, new StackName(_name));
        if (held.Ok) _exceptions = held.Value;
        _tab = _forceText || c.Query("tab") == "text" || _file.Why is not null ? "text" : "form";
    }

    private static List<string> Lines(string text) => [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    private static EnvEntry Entry(string line)
    {
        var eq = line.IndexOf('=');
        if (eq < 0) return new(line, null);
        var value = line[(eq + 1)..];
        return new(line[..eq].Trim(), value == Mask ? null : value);
    }

    private List<ServiceEdit> Edits(FormData form)
    {
        var edits = new List<ServiceEdit>();
        for (var i = 0; i < _file!.Services.Count; i++)
        {
            var s = _file.Services[i];
            var p = "s" + i + "_";
            edits.Add(new(s.Name, s.Image.Editable ? form.Get(p + "image") : null, s.Restart.Editable && Rules.Contains(s.Restart.Value) ? form.Get(p + "restart") : null,
                s.Ports.Editable ? Lines(form.Get(p + "ports")) : null, s.Environment.Editable ? [.. Lines(form.Get(p + "env")).Select(Entry)] : null, s.Volumes.Editable ? Lines(form.Get(p + "volumes")) : null));
        }
        return edits;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);                                     // a post is answered without a load: the file the form was made from is read again
        if (_file is null) return Failed(Error.NotFound());
        int? basis = int.TryParse(form.Get("base"), out var b) ? b : null;
        switch (form.Get("do"))
        {
            case "check_form":
            {
                var r = await c.Run(previewForm, new StackFormInput(_name, basis, Edits(form)));
                if (!r.Ok) return Failed(r.Error!);
                _preview = r.Value;
                return PageResult.Render();
            }
            case "check_text":
            {
                var held = form.Get("sealed");
                var r = held.Length > 0 ? await c.Run(previewSealed, new StackSealedInput(_name, form.Get("compose"), "", basis, held)) : await c.Run(previewText, new StackTextInput(_name, form.Get("compose"), basis));
                if (!r.Ok) return Failed(r.Error!);
                _preview = r.Value;
                return PageResult.Render();
            }
            case "back":
                _draft = form.Get("compose");
                _sealed = form.Get("sealed");
                _tab = "text";
                return PageResult.Render();
            case "save":
            {
                var held = form.Get("sealed");
                var r = held.Length > 0 ? await c.Run(saveSealed, new StackSealedInput(_name, form.Get("compose"), form.Get("note").Trim(), basis, held)) : await c.Run(save, new StackSaveInput(_name, form.Get("compose"), form.Get("note").Trim(), basis));
                if (!r.Ok) { _draft = form.Get("compose"); _sealed = held; _forceText = true; return Failed(r.Error!); }
                if (r.Value.DeployError is null) return PageResult.Redirect("/stacks/" + _name + "?tab=versions", EnvTab.Hint(r.Value));
                _saved = r.Value;
                return PageResult.Render();
            }
            default: return Failed(Error.Invalid("invalid", "That is not a step of the edit."));
        }
    }

    private IComponent ServiceCard(int i, ServiceModel s)
    {
        var p = "s" + i + "_";
        var body = new El(Tag.Div).Class("stack");
        IComponent Locked(string field) => new QuietLine("lock", new TWith("edit.text_only_field", "field", field));
        body.Add(s.Image.Editable ? new FormControl(p + "image", "edit.image", Form, maxLength: 255, start: s.Image.Value).Raw().Hint("edit.image_hint") : Locked("image"));
        var standard = Rules.Contains(s.Restart.Value);
        body.Add(s.Restart.Editable && standard
            ? new FormSelect(p + "restart", "edit.restart", Form, [.. Rules.Select(r => new Choice(r, "edit.restart." + (r.Length == 0 ? "none" : r)))], s.Restart.Value)
            : Locked("restart"));
        body.Add(s.Ports.Editable ? new FormControl(p + "ports", "edit.ports", Form, ControlKind.Multiline, 2000, string.Join('\n', s.Ports.Value)).Hint("edit.ports_hint") : Locked("ports"));
        body.Add(s.Environment.Editable
            ? new FormControl(p + "env", "edit.env", Form, ControlKind.Multiline, 8000, string.Join('\n', s.Environment.Value.Select(e => e.Value is null ? e.Name : e.Name + "=" + (ComposeModel.IsSecret(e.Name, e.Value) && e.Value.Length > 0 && !e.Value.StartsWith("${", StringComparison.Ordinal) ? Mask : ComposeModel.Shown(e.Value))))).Hint("edit.env_hint")
            : Locked("environment"));
        body.Add(s.Volumes.Editable ? new FormControl(p + "volumes", "edit.volumes", Form, ControlKind.Multiline, 2000, string.Join('\n', s.Volumes.Value)).Hint("edit.volumes_hint") : Locked("volumes"));
        return new Card(null, new BlockTitle(new TWith("edit.service", "name", s.Name)), body);
    }

    private IComponent Editor()
    {
        // Compose is one of the four tabs of the stack's page; its own two ways (the form, the text) are a small switch, and Env is a tab of the stack's page
        var tabs = new Tabs("edit.tabs", new NavLink("/stacks/" + _name + "/edit", "edit.tab_form", Current: _tab == "form"), new NavLink("/stacks/" + _name + "/edit?tab=text", "edit.tab_text", Current: _tab == "text")) { Small = true };
        var cancel = new LinkButton("/stacks/" + _name, "common.cancel", ButtonKind.Quiet) { IconName = "x" };
        if (_tab == "env")
        {
            if (_unkeptEnv) { _pill = [cancel]; return new El(Tag.Div, new EmptyState(Ic.Key, "env.unkept", "env.unkept.text")).Class("stack"); }
            _pill = _env is { Exists: true, Why: null } ? [cancel, new LinkButton("/stacks/" + _name + "/env/new", "env.new", ButtonKind.Primary) { IconName = "plus" }] : [cancel];
            return new El(Tag.Div, EnvTab.Body(_env!, _show)).Class("stack");
        }
        var f = _file!;
        var basis = new HiddenField("base", f.Kept ? f.Row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");   // a stack that is not kept has no version yet: the first save takes it over
        IComponent source = f.Kept ? new Text("") : new Notice("info", new T(f.Rebuilt ? "edit.unkept_rebuilt" : "edit.unkept_file"));
        if (_tab == "form")
        {
            var parts = new List<IComponent> { basis };
            for (var i = 0; i < f.Services.Count; i++) parts.Add(ServiceCard(i, f.Services[i]));
            _pill = [cancel, new Button("edit.check", ButtonKind.Primary) { FormId = "edit-form", IconName = "check", Name = "do", Value = "check_form" }];
            return new El(Tag.Div, tabs, source, new El(Tag.Div, new Form("/stacks/" + _name + "/edit", [.. parts]) { Id = "edit-form" }).Class("dk-edit"), Exceptions()).Class("stack");
        }
        var intro = f.Why is not null ? new Notice("info", new T("edit.text_only"), new Text(" "), new T("edit.why." + f.Why)) : (IComponent)new Text("");
        var carried = _sealed is { Length: > 0 } ? new HiddenField("sealed", _sealed) : (IComponent)new Text("");
        var box = new Card(null,
            new BlockTitle(f.Kept ? (IComponent)new TWith("edit.file_of", "version", f.Row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)) : new T("edit.file_running")),
            new El(Tag.Div,
                new Form("/stacks/" + _name + "/edit?tab=text", basis, carried, new FormControl("compose", "edit.text_label", Form, ControlKind.Multiline, NewVersion.MaxCompose, _draft ?? f.Compose).LabelHidden().Hint("edit.text_hint")) { Id = "edit-text" }).Class("dk-edit").Class("dk-text"));
        _pill = [cancel, new Button("edit.check", ButtonKind.Primary) { FormId = "edit-text", IconName = "check", Name = "do", Value = "check_text" }];
        return new El(Tag.Div, tabs, source, intro, box, Exceptions()).Class("stack");
    }

    /// <summary>What the stack may do beyond the rules (the old tab "Exceptions"): a part of Compose now.</summary>
    private IComponent Exceptions() => _exceptions is null ? new Text("") : new El(Tag.Div, DockerApp.Exceptions.ExceptionBodies.List(_exceptions, true)).Set(Attr.Id, "exceptions");

    private IComponent Review(EditPreview p)
    {
        var head = new BlockTitle(new Say("edit.diff_head", ("from", p.BaseVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("added", p.Added.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("removed", p.Removed.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        IComponent diff = p.Added + p.Removed == 0 ? new QuietLine("info", new T("edit.no_change")) : new DiffBox(p.Diff, "edit.diff_label");
        var main = new El(Tag.Div, new Card(null, head, diff) { Flush = p.Added + p.Removed > 0 }, VersionBodies.Check(p, _name, true)).Class("stack");
        var form = new List<IComponent> { new HiddenField("base", p.BaseVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)), new HiddenField("compose", p.Compose) };
        if (p.Sealed is { } values) form.Add(new HiddenField("sealed", values));
        // the buttons are the pill's and name the form: put it back (the edit again) and, when the check passed, save and roll out
        List<IComponent> pill = [new Button("edit.back", ButtonKind.Quiet) { FormId = "edit-review", IconName = "left", Name = "do", Value = "back" }];
        if (p.Ok)
        {
            form.Add(new FormControl("note", "adopt.note", Form, maxLength: 500).Hint("edit.note_hint"));
            pill.Add(new Button("edit.save_roll", ButtonKind.Primary) { FormId = "edit-review", IconName = "check", Name = "do", Value = "save" });
        }
        _pill = [.. pill];
        var side = new El(Tag.Div, VersionBodies.Effects(p),
            new Card("edit.decide", new El(Tag.Div, new Form("/stacks/" + _name + "/edit", [.. form]) { Id = "edit-review" }, new El(Tag.P, new T("edit.way_back")).Class("field-hint")).Class("stack"))).Class("stack");
        return new El(Tag.Div, main, side).Class("dk-grid");
    }

    public override void Define(PageBody page)
    {
        if (_preview is null) page.TitleOf(_name).WithoutHead(); else page.TitleOf(_name).Sub(_preview is null ? "edit.sub" : "edit.review_sub").Back(_preview is null ? "/stacks/" + _name : "/stacks/" + _name + "/edit");
        if (_preview is null) page.Add(new Raw((ref Html h) => StacksMarkup.Header(ref h, _name, _head, true, _tab == "env" ? "env" : "compose")));
        if (!MissingExceptions.Says(_needs, Form.Problem)) page.Add(new ProblemNotice(Form.Problem));
        foreach (var notice in MissingExceptions.Notices(_name, _needs)) page.Add(notice);
        // why the updates page leads here, and what to do (decision 261)
        if (_preview is null && updates.Current.Blocked(_name) is { } hold) page.Add(new Notice("warn", new T(hold.State == "side_file_missing" ? "edit.why.side" : "edit.why.file")));
        foreach (var gap in _needs.Count > 0 ? [] : _gaps) page.Add(new Notice("warn", new Say("edit.running_newer", ("service", gap.Service), ("stored", gap.Stored), ("runs", gap.Runs))));
        if (_saved is { } s) page.Add(new Notice("danger", new TWith("edit.saved_not_started", "n", s.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)), new Text(" "), new T("err." + s.DeployError)));
        page.Add(_preview is not null ? Review(_preview) : Editor());
        if (_pill is not null) page.Add(new ActionBar(null, null, _pill) { Pill = true });
    }

    private IComponent[]? _pill;
}
