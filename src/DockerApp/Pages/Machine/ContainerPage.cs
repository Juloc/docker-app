using Base.Core;
using Base.Ui;
using DockerApp.Actions;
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

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        _tab = ContainerIn.ParseTab(c.Query("tab"));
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

    public static string TabHref(string name, string tab) => tab == "overview" ? "/containers/" + name : "/containers/" + name + "?tab=" + tab;

    public override void Define(PageBody page)
    {
        var v = _view!;
        page.TitleOf(_name).Back("/containers");
        page.Sub(v.Stack == StackMath.Apps ? "container.sub_apps" : "container.sub");
        page.Add(new ProblemNotice(Form.Problem));
        if (_canWrite && v.CanAct)
        {
            if (v.Row.Running)
            {
                page.Action(new LinkButton("/containers/" + _name + "/confirm/restart", "act.restart", ButtonKind.Tonal) { IconName = "refresh" });
                page.Action(new LinkButton("/containers/" + _name + "/confirm/stop", "act.stop", ButtonKind.Tonal) { IconName = "power" });
            }
            else page.Action(new PostButton("/containers/" + _name, "act.start") { Kind = ButtonKind.Primary, Mini = false, IconName = "bolt", Fields = [("do", "start")] });
        }
        page.Add(new Tabs("container.tabs",
            new NavLink(TabHref(_name, "overview"), "container.tab_overview", Current: _tab == "overview"),
            new NavLink(TabHref(_name, "logs"), "container.tab_logs", Current: _tab == "logs"),
            new NavLink(TabHref(_name, "settings"), "container.tab_settings", Current: _tab == "settings"),
            new NavLink(TabHref(_name, "load"), "container.tab_load", Current: _tab == "load")) { Small = true });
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
        page.Add(new El(Tag.Div, new El(Tag.Div, main).Class("stack"), new El(Tag.Div, facts).Class("stack")).Class("dk-grid"));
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

/// <summary>The page that asks before a container is stopped or restarted (DECISIONS 52, 67: one click and one question, no step-up). The question and the post are this address; the answer starts the job and leads to its page.</summary>
[Page("/containers/{name}/confirm/{verb}", "docker.write", MaxBody = 4096)]
public sealed class ContainerConfirmPage(ReadContainer read, StartAction start) : Page
{
    private string _name = "", _verb = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _verb = c.Route("verb") ?? "";
        if (_verb is not ("stop" or "restart")) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new ContainerIn(_name, "load", null, false));
        if (!result.Ok) c.Fail(result.Error!);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var verb = c.Route("verb");
        if (verb is not ("stop" or "restart")) return Answers.Failed(Error.NotFound());
        var result = await c.Run(start, new StartActionInput("container", verb, c.Route("name") ?? ""));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("confirm." + _verb + ".title").AddDialog(new ConfirmDialog("confirm." + _verb + ".title", [new Muted(new TWith("confirm." + _verb + ".container", "name", _name))], "act." + _verb,
            "/containers/" + _name + "/confirm/" + _verb, "/containers/" + _name, danger: _verb == "stop", icon: _verb == "stop" ? "power" : Ic.Refresh));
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
