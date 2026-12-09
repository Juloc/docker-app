using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.Versions;
using static DockerApp.Databases.Answers;

namespace DockerApp.Install;

/// <summary>
/// "Add a foreign program" (slice 5, decision 73): a name, a Compose file and, if the program needs them, its settings (NAME=value, sealed and never shown again). "Check" runs the check of the file and asks the AI for a short look at it (the AI sees the file with every value
/// of the environment hidden and the names of the settings, never the values; without an AI connected the page says so and goes on). "Install" saves the file as version 1 of a new stack and rolls it out like any stack; it is offered once the check has no refusal, and the
/// job checks again. Only a person does this. Works without script.
/// </summary>
[Page("/foreign/add", "docker.write", MaxBody = 700_000), Budget(Kb = 200)]
public sealed class ForeignAddPage(ReviewForeign review, StartForeign start) : Page
{
    private ForeignReview? _review;

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    private static ForeignInput Input(FormData form, bool withAi) => new(form.Get("name").Trim().ToLowerInvariant(), form.Get("compose"), form.Get("env"), withAi);

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (form.Get("do") == "install")
        {
            var started = await c.Run(start, Input(form, false));
            return started.Ok ? PageResult.Redirect("/installs/" + started.Value.Id, "install.started") : Failed(started.Error!);
        }
        var result = await c.Run(review, Input(form, true));
        if (!result.Ok) return Failed(result.Error!);
        _review = result.Value;
        return PageResult.Render();
    }

    private IComponent Result(ForeignReview r)
    {
        var shown = new EditPreview(r.Compose, 0, r.Refusals, r.Warnings, [], [], [], 0, 0, false, false);
        var panel = new Sequence().Add(VersionBodies.Check(shown, r.Name, false));
        panel.Add(new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("foreign.runs"))).Class("dk-dpanel-h"),
            new El(Tag.Div, r.Services.Count == 0 ? KitParts.Quiet("info", new T("foreign.no_services")) : new El(Tag.Ul, [.. r.Services.Zip(r.Images, (s, i) => (IComponent)new El(Tag.Li, new El(Tag.B, new Text(s)), new Text(" "), new El(Tag.Span, new Text(i)).Class("mono").Class("quiet")))]).Class("mini-list")).Class("dk-pad")).Class("panel"));
        var ai = new El(Tag.Div).Class("dk-pad");
        if (r.Ai is { } text) { ai.Add(new El(Tag.P, new Text(text)).Class("foreign-ai")); ai.Add(KitParts.Quiet("info", new T("foreign.ai_note"))); }
        else ai.Add(KitParts.Quiet("info", new Sequence().Add(new T("foreign.ai_none")).Add(new Text(" ")).Add(r.AiCode is { } code ? new T(InstallRules.ErrKey(code)) : new Text(""))));
        panel.Add(new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("foreign.ai"))).Class("dk-dpanel-h"), ai).Class("panel"));
        return new El(Tag.Div, panel).Class("stack");
    }

    public override void Define(PageBody page)
    {
        page.Title("foreign.title").Sub("foreign.sub").Back("/install");
        page.Add(new ProblemNotice(Form.Problem));
        // the main action is the pill's: the check first, and (when the check found nothing to refuse) the install; the buttons name the form
        List<IComponent> pill = [new LinkButton("/install", "common.cancel", ButtonKind.Quiet) { IconName = "x" }];
        if (_review is { Refusals.Count: 0 }) pill.Add(new Button("foreign.install", ButtonKind.Primary) { FormId = "foreign-add", IconName = "download", Name = "do", Value = "install" });
        pill.Add(new Button("foreign.check", _review is { Refusals.Count: 0 } ? ButtonKind.Quiet : ButtonKind.Primary) { FormId = "foreign-add", IconName = "check", Name = "do", Value = "review" });
        var form = new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("foreign.file"))).Class("dk-dpanel-h"),
            new El(Tag.Div, new Form("/foreign/add",
                new FormControl("name", "foreign.name", Form, maxLength: 63, start: "").Required().Hint("foreign.name_hint").Hints("off").Raw(),
                new FormControl("compose", "foreign.compose", Form, ControlKind.Multiline, NewVersion.MaxCompose, "").Required().Hint("foreign.compose_hint"),
                new FormControl("env", "foreign.env", Form, ControlKind.Multiline, NewVersion.MaxEnv, "").Hint("foreign.env_hint")) { Id = "foreign-add" }).Class("dk-pad").Class("dk-edit").Class("dk-text")).Class("panel");
        page.Add(_review is { } r ? new El(Tag.Div, form, Result(r)).Class("stack") : form);
        page.Add(new ActionBar(null, null, [.. pill]) { Pill = true });
    }
}
