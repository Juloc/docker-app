using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Databases;

namespace DockerApp.Machine;

/// <summary>
/// One container, in tabs that are real links (<c>?tab=</c>, so it works without script): Overview (ports, networks, mounts, the labels of Compose), Logs (the last 200 lines, the newest on top, followed live, a word to look for in the
/// address), Settings (what it was started with; every value of the environment is dots) and Load (the numbers of the moment and ten minutes of processor). The facts at the side and the log are live regions (DECISIONS 36). Start is one click;
/// a stop and a restart are asked once on the page of their own (<see cref="ContainerConfirmPage"/>, DECISIONS 67). One service reads the page.
/// </summary>
[Page("/containers/{name}", "docker.read", MaxBody = 4096)]
public sealed class ContainerPage(ReadContainer read, StartAction start) : Page
{
    private ContainerPageView? _view;
    private bool _canWrite;
    private string _name = "", _tab = "overview";
    private string? _query;
    private bool _fromStack;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        _tab = ContainerIn.ParseTab(c.Query("tab"));
        _fromStack = c.Query("from") == "stack";
        _query = _tab == "logs" && c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        var result = await c.Run(read, new ContainerIn(_name, _tab, _query, _canWrite));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    /// <summary>Start is posted from here; a stop or a restart is not (it is asked on its own page first), so a post of one leads there.</summary>
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        if (form.Get("do") is "stop" or "restart") return PageResult.Redirect("/containers/" + name + "/confirm/" + form.Get("do"));
        var result = await c.Run(start, new StartActionInput("container", form.Get("do"), name));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    private string TabHref(string name, string tab) => "/containers/" + name + (tab == "overview" ? (_fromStack ? ContainerBodies.FromStack : "") : "?tab=" + tab + (_fromStack ? "&from=stack" : ""));

    public override void Define(PageBody page)
    {
        var v = _view!;
        page.TitleOf(_name).Back(_fromStack ? "/stacks/" + Uri.EscapeDataString(v.Stack) : "/containers");
        page.Sub(v.Stack == StackMath.Apps ? "container.sub_apps" : "container.sub");
        page.Add(new ProblemNotice(Form.Problem));
        var tabs = new List<NavLink>
        {
            new(TabHref(_name, "overview"), "container.tab_overview", Current: _tab == "overview"),
            new(TabHref(_name, "logs"), "container.tab_logs", Current: _tab == "logs"),
            new(TabHref(_name, "settings"), "container.tab_settings", Current: _tab == "settings"),
            new(TabHref(_name, "load"), "container.tab_load", Current: _tab == "load"),
        };
        // the terminal is a workspace page of its own (decision 77): the tab leads there; it is offered for a running container that may be acted on, to a person who may write
        if (_canWrite && v.CanAct && v.Row.Running) tabs.Add(new("/containers/" + _name + "/terminal", "container.tab_terminal"));
        page.Add(new Tabs("container.tabs", [.. tabs]) { Small = true });
        var facts = new LiveRegion(LiveNames.RegionContainer, ContainerFactsPart.Address(_name), LiveNames.StreamMachine, ContainerBodies.Facts(v));
        IComponent main = _tab switch
        {
            "logs" => new El(Tag.Section,
                new ListBar("/containers/" + _name, _query, "container.logs_search", [("tab", "logs")], null),
                new LiveRegion(LiveNames.RegionLogs, ContainerLogsPart.Address(_name, _query), LiveNames.LogsStream(_name), ContainerBodies.Log(_name, v.Logs ?? LogsView.None, _query))).Class("panel").Class("table-panel"),
            "settings" => ContainerBodies.SettingsTab(v),
            "load" => new LiveRegion(LiveNames.RegionContainerLoad, ContainerFactsPart.Address(_name, main: true), LiveNames.StreamMachine, ContainerBodies.LoadTab(v)),
            _ => ContainerBodies.OverviewTab(v),
        };
        // the facts come first on a phone and stand at the right on a computer (dk-first)
        page.Add(new El(Tag.Div, new El(Tag.Div, main).Class("stack"), new El(Tag.Div, facts).Class("stack").Class("dk-first")).Class("dk-grid"));
        // the actions are the pill (UI-25), the one that fits what the container does now first: a running one is restarted or stopped, a stopped one is started or removed
        if (_canWrite && v.CanAct)
            page.Add(new ActionBar(null, null, v.Row.Running
                ? [new LinkButton("/containers/" + _name + "/confirm/restart", "act.restart", ButtonKind.Primary) { IconName = "refresh" }, new LinkButton("/containers/" + _name + "/confirm/stop", "act.stop", ButtonKind.Quiet) { IconName = "power" }]
                : [new PostButton("/containers/" + _name, "act.start") { Kind = ButtonKind.Primary, Mini = false, IconName = "bolt", Fields = [("do", "start")] }, new LinkButton("/containers/" + _name + "/confirm/remove", "act.remove", ButtonKind.QuietDanger) { IconName = "trash" }]) { Pill = true });
    }
}

/// <summary>The facts of a container (and, with <c>view=load</c>, the tab Load) on their own address.</summary>
[Part("/parts/containers/{name}/load", "docker.read")]
public sealed class ContainerFactsPart(ReadContainer read) : Part
{
    private ContainerPageView? _view;
    private bool _main;

    public static string Address(string name, bool main = false) => "/parts/containers/" + name + "/load" + (main ? "?view=load" : "");

    public override async ValueTask Load(PageContext c)
    {
        _main = c.Query("view") == "load";
        var result = await c.Run(read, new ContainerIn(c.Route("name") ?? "", "load", null, false));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override IComponent Define() => _main ? ContainerBodies.LoadTab(_view!) : ContainerBodies.Facts(_view!);
}

/// <summary>The log of a container on its own address; <c>q</c> keeps the lines with that word.</summary>
[Part("/parts/containers/{name}/logs", "docker.read")]
public sealed class ContainerLogsPart(ReadLogs readLogs) : Part
{
    private LogsView _logs = LogsView.None;
    private string _name = "";
    private string? _query;

    public static string Address(string name, string? query = null) => "/parts/containers/" + name + "/logs" + (string.IsNullOrWhiteSpace(query) ? "" : "?q=" + Uri.EscapeDataString(query));

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        var logs = await c.Run(readLogs, new LogsIn(_name, c.Allows("docker.write")));
        if (!logs.Ok) { c.Fail(logs.Error!); return; }
        _logs = ReadContainer.Filter(logs.Value, _query);
    }

    public override IComponent Define() => ContainerBodies.Log(_name, _logs, _query);
}

/// <summary>
/// The page that asks before a container is stopped, restarted or removed (DECISIONS 52, 67, 69: one click and one question, no step-up). The question and the post are this address; the answer starts the job and leads to its page. Removing says what is lost:
/// a container of a stack is made again from the stack's file, a loose one is gone for good; a container that runs is not removed (the page says to stop it first and has no button).
/// </summary>
[Page("/containers/{name}/confirm/{verb}", "docker.write", MaxBody = 4096)]
public sealed class ContainerConfirmPage(ReadContainer read, StartAction start, RemoveContainer remove) : Page
{
    private string _name = "", _verb = "";
    private ContainerPageView? _view;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _verb = c.Route("verb") ?? "";
        if (_verb is not ("stop" or "restart" or "remove")) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new ContainerIn(_name, "load", null, false));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var verb = c.Route("verb");
        if (verb is not ("stop" or "restart" or "remove")) return Answers.Failed(Error.NotFound());
        var name = c.Route("name") ?? "";
        var result = verb == "remove" ? await c.Run(remove, new DockerApp.Deploy.ContainerInput(name)) : await c.Run(start, new StartActionInput("container", verb, name));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var action = "/containers/" + _name + "/confirm/" + _verb;
        var back = "/containers/" + _name;
        if (_verb == "remove")
        {
            var v = _view!;
            var loose = v.Stack == StackMath.Apps;
            if (v.Row.Running)
            {
                page.Title("confirm.remove.title").AddDialog(new DialogCard("confirm.remove.title", back, [new Muted(new TWith("confirm.remove.container", "name", _name)), new Notice("warn", new T("confirm.remove.running"))], [],
                    [new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's'));
                return;
            }
            page.Title("confirm.remove.title").AddDialog(new ConfirmDialog("confirm.remove.title",
                [new Muted(new TWith("confirm.remove.container", "name", _name)), loose ? new Notice("danger", new T("confirm.remove.loose")) : new Muted(new TWith("confirm.remove.stack", "stack", v.Stack)), new Muted("confirm.remove.volumes")],
                "act.remove", action, back, danger: true, icon: Ic.Trash));
            return;
        }
        page.Title("confirm." + _verb + ".title").AddDialog(new ConfirmDialog("confirm." + _verb + ".title", [new Muted(new TWith("confirm." + _verb + ".container", "name", _name))], "act." + _verb,
            action, back, danger: _verb == "stop", icon: _verb == "stop" ? "power" : Ic.Refresh));
    }
}

/// <summary>The old address of a container's page, kept so a link or a bookmark of V0 still lands on the page.</summary>
[Page("/container/{name}", "docker.read")]
public sealed class ContainerOldAddressPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect("/containers/" + Uri.EscapeDataString(c.Route("name") ?? ""));
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}
