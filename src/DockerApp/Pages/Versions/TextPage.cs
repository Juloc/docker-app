using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Versions;

/// <summary>
/// The file of a stack as text, with base's code field and one key (decision 264): "Save and roll out" runs the check inside. Problems stand with their line, the difference shows only when something would be lost. A secret is dots and stays when
/// untouched.
/// </summary>
// the file is up to 700 lines, in the box and again in the difference; it is sent back whole (MaxBody)
[Page("/stacks/{name}/text", "docker.write", MaxBody = 700_000), Budget(Kb = 300, Trips = 4)]
public sealed class StackTextPage(ReadStackFile read, PreviewStackText preview, SaveStackVersion save, TakeRunningForEdit take) : Page
{
    private string _name = "";
    private StackFile? _file;
    private IReadOnlyList<StackException> _needs = [];
    private IReadOnlyList<ImageGap> _gaps = [];
    private EditPreview? _answer;
    private bool _older;
    private int _dots;
    private SaveResult? _saved;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var taken = await c.Run(take, new StackName(_name));
        _needs = taken.Ok ? taken.Value!.Needs : [];
        _gaps = taken.Ok ? taken.Value!.Gaps : [];
        var result = await c.Run(read, new StackName(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _file = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (_file is null) return Failed(Error.NotFound());
        int? basis = int.TryParse(form.Get("base"), out var b) ? b : null;
        if (_file.Kept && basis != _file.Row.Version) return Failed(Error.Conflict("stale_base", "The stack has changed since this edit started."));
        var (text, line) = TextDots.Restore(_file.Compose, form.Get("compose"));
        if (text is null) { _dots = line; return PageResult.Again(Error.Invalid("invalid", "Some dots belong to no value.")); }
        var look = await c.Run(preview, new StackTextInput(_name, text, basis));
        if (!look.Ok) return Failed(look.Error!);
        _older = look.Value.Changes.Any(i => StackChanger.Older(i.Old, i.New));
        var loses = look.Value.Warnings.Any(w => w.Rule == "takes_away");
        if (!look.Value.Ok || (loses || _older) && form.Get("sure") != "1") { _answer = look.Value; return PageResult.Again(Error.Conflict(look.Value.Ok ? "set_question" : "unsafe_compose", "Nothing was saved yet.")); }
        var r = await c.Run(save, new StackSaveInput(_name, text, "", basis));
        if (!r.Ok) return Failed(r.Error!);
        if (r.Value.DeployError is null) return PageResult.Redirect(SettingsAddress.Of(_name), Saved.Hint(r.Value));
        _saved = r.Value;
        return PageResult.Again(Error.Conflict("set_question", "The new version did not start."));
    }

    public override void Define(PageBody page)
    {
        var f = _file!;
        page.TitleOf(_name).Sub("set.text.sub").Back(SettingsAddress.Of(_name));
        var problem = Form.Problem;
        if (_answer is null && _dots == 0 && _saved is null && !MissingExceptions.Says(_needs, problem)) page.Add(new ProblemNotice(problem));
        foreach (var notice in MissingExceptions.Notices(_name, _needs)) page.Add(notice);
        foreach (var gap in _needs.Count > 0 ? [] : _gaps) page.Add(new Notice("warn", new Say("edit.running_newer", ("service", gap.Service), ("stored", gap.Stored), ("runs", gap.Runs))));
        if (!f.Kept) page.Add(new Notice("info", new T(f.Rebuilt ? "edit.unkept_rebuilt" : "edit.unkept_file")));
        if (_dots > 0) page.Add(new Notice("danger", new TWith("set.text.dots", "line", _dots.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        if (_saved is { } s) page.Add(new Notice("danger", new TWith("edit.saved_not_started", "n", s.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)), new Text(" "), new T("err." + s.DeployError)));
        var sure = false;
        if (_answer is { } a)
        {
            if (!a.Ok)
            {
                var model = ComposeModel.Parse(a.Compose).Model;
                var lines = a.Compose.ReplaceLineEndings("\n").Split('\n');
                foreach (var refusal in a.Refusals)
                {
                    var line = LineOf(refusal, model, lines);
                    foreach (var notice in Findings.Refused(_name, [refusal], line == 0 ? null : new TWith("set.text.line", "line", line.ToString(System.Globalization.CultureInfo.InvariantCulture)))) page.Add(notice);
                }
            }
            else
            {
                sure = true;
                if (_older) page.Add(Notice.Warn("set.older"));
                page.Add(Findings.Taken([.. a.Warnings.Where(w => w.Rule == "takes_away").Select(w => w.Where)]));
                var diff = LineDiff.Compute(TextDots.Hide(f.Compose), TextDots.Hide(a.Compose));
                page.Add(new Card(null, new DiffBox(LineDiff.Hunks(diff), "edit.diff_label")) { Flush = true });
            }
        }
        // what was typed stays; a first look shows the file with its secrets as dots
        var shown = Form.Value("compose", TextDots.Hide(f.Compose));
        var fields = new List<IComponent>
        {
            new HiddenField("base", f.Kept ? f.Row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""),
            new FormControl("compose", "edit.text_label", Form, ControlKind.Code, NewVersion.MaxCompose, shown).LabelHidden().Hint("set.text.hint"),
        };
        if (sure) fields.Add(new HiddenField("sure", "1"));
        page.Add(new El(Tag.Div, new Form(SettingsAddress.Text(_name), [.. fields]) { Id = "edit-text" }).Class("dk-edit").Class("dk-text"));
        page.Add(new ActionBar(null, null, new LinkButton(SettingsAddress.Of(_name), "common.cancel", ButtonKind.Quiet) { IconName = Ic.X },
            new Button(sure ? "set.save_anyway" : "set.save_roll", ButtonKind.Primary) { FormId = "edit-text", IconName = Ic.Check }) { Pill = true });
    }

    private static int LineOf(Finding r, ComposeModel? model, string[] lines)
    {
        if (model is null) return 0;
        var service = r.Where.Split(':')[0];
        var from = model.LineOf(service);
        if (r.Needs?.Value is { Length: > 0 } value)
            for (var i = Math.Max(0, from - 1); i < lines.Length; i++)
                if (lines[i].Contains(value, StringComparison.Ordinal)) return i + 1;
        return from;
    }
}
