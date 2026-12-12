using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Exceptions;
using static DockerApp.Databases.Answers;

namespace DockerApp.Install;

/// <summary>
/// The one question before a running, hand-installed stack is taken into the store (decision 117, works without script): the volumes that stay, the containers that are replaced, the downtime, the way back, the exceptions this yes also
/// allows (a named network with whose it is, decision 118) and an optional address. When something refuses it (the plan's refusal) the page says what and offers no button. The post is the person's yes: it starts the job and leads to its
/// page. The button is the confirmation; there is no second question.
/// </summary>
[Page("/stacks/{name}/take-over", "docker.write", MaxBody = 4096)]
public sealed class TakeOverPage(ReadTakeInPlan read, TakeIntoStore take) : Page
{
    private string _name = "";
    private TakeInPlan? _plan;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var result = await c.Run(read, new AppName(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _plan = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(take, new TakeInInput(c.Route("name") ?? "", Confirmed: true, form.Get("host").Trim().ToLowerInvariant()));
        return result.Ok ? PageResult.Redirect("/installs/" + result.Value.Id, "takein.started") : Failed(result.Error!);
    }

    private static IComponent Label(string key) => new El(Tag.P, new El(Tag.B, new T(key)));

    private static string Names(IEnumerable<string> names) => string.Join(", ", names);

    public override void Define(PageBody page)
    {
        var p = _plan!;
        var back = "/stacks/" + Uri.EscapeDataString(_name);
        page.Title("sk.act.take_in").Sub("takein.sub").Back(back).Layout("narrow stack");
        page.Add(new ProblemNotice(Form.Problem));
        if (p.Refusal is { } refusal)
        {
            page.Add(new Notice("warn", new T("takein.refused"), new El(Tag.P, new T(InstallRules.ErrKey(refusal)))));
            if (p.MissingVolumes.Count > 0) page.Add(new Notice("info", new Say("takein.missing_volumes", ("names", Names(p.MissingVolumes)))));
            if (p.MissingEnv.Count > 0) page.Add(new Notice("info", new Say("takein.missing_env", ("names", Names(p.MissingEnv)))));
            page.Add(new ActionBar(null, null, new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = "x" }) { Pill = true });
            return;
        }

        List<IComponent> body =
        [
            new El(Tag.P, new Say("takein.what_text", ("app", p.Label.Length > 0 ? p.Label : _name), ("version", p.Version ?? ""))),
            Label("takein.volumes"),
        ];
        body.Add(p.Volumes.Count == 0
            ? new El(Tag.P, new T("takein.volumes_none")).Class("quiet")
            : new El(Tag.Ul, [.. p.Volumes.Select(v => (IComponent)new El(Tag.Li, new Text(v)).Class("mono"))]).Class("mini-list"));
        body.Add(Label("takein.containers"));
        body.Add(new El(Tag.Ul, [.. p.Containers.Select(v => (IComponent)new El(Tag.Li, new Text(v)).Class("mono"))]).Class("mini-list"));
        body.Add(new El(Tag.P, new T("takein.downtime")));
        body.Add(new El(Tag.P, new T("takein.way_back")).Class("quiet"));
        if (p.Core) body.Add(new Notice("warn", new Say("takein.core", ("app", _name))));
        if (p.Grant.Count > 0)
        {
            body.Add(Label("takein.exceptions"));
            body.Add(new El(Tag.Ul, [.. p.Grant.Select(e => (IComponent)new El(Tag.Li, Line(e, p)))]).Class("mini-list"));
        }
        body.Add(new Form("/stacks/" + Uri.EscapeDataString(_name) + "/take-over",
            new FormControl("host", "takein.host_field", Form, maxLength: 253).Hints("off").Raw(),
            new El(Tag.P, new T("takein.host_hint")).Class("quiet")) { Id = "take-over" });
        page.Add(new Card("takein.what", [.. body]));
        page.Add(new ActionBar(null, null, new LinkButton(back, "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("takein.go", ButtonKind.Primary) { FormId = "take-over", IconName = "download" }) { Pill = true });
    }

    /// <summary>One exception this yes allows: a network says whose it is (a core stack's, or a plain one), every other kind has its one sentence.</summary>
    private static IComponent Line(DockerApp.Stacks.StackException e, TakeInPlan p)
    {
        if (e.Kind != "network") return ExceptionBodies.Sentence(e);
        var owner = p.Networks.FirstOrDefault(n => n.Name == e.Value)?.Stack;
        return owner is null ? new Say("takein.network_plain", ("name", e.Value)) : new Say("takein.network_core", ("name", e.Value), ("stack", owner));
    }
}
