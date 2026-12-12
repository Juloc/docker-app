using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Databases;

namespace DockerApp.Machine;

/// <summary>
/// One container, in tabs that are real links (<c>?tab=</c>, so it works without script): Overview (ports, networks, mounts, the labels of Compose), Logs (the last 200 lines, the newest on top, followed live, a word to look for in the
/// address), Settings (what it was started with; every value of the environment is dots) and Load (the numbers of the moment and ten minutes of processor). The facts at the side are a live region and the log follows its own stream (DECISIONS 36). Start is one click;
/// a stop, a pause and a restart are asked once on the page of their own (<see cref="ContainerConfirmPage"/>, DECISIONS 67). One service reads the page.
/// </summary>
[Page("/containers/{name}", "docker.read", MaxBody = 4096)]
public sealed class ContainerPage(ReadContainer read, StartAction start) : Page
{
    private ContainerPageView? _view;
    private bool _canWrite;
    private string _name = "", _tab = "overview";
    private bool _fromStack;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        _tab = ContainerIn.ParseTab(c.Query("tab"));
        _fromStack = c.Query("from") == "stack";
        var result = await c.Run(read, new ContainerIn(_name, _tab, null, _canWrite));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    /// <summary>The button is the confirmation (base decisions 465, 466): start, stop, restart, pause and resume are posted from here and start the action. Only the guard's question for a core container's stop leads to the question page.</summary>
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        var verb = form.Get("do");
        if (verb is not ("start" or "stop" or "restart" or "pause" or "unpause")) return Answers.Failed(Error.NotFound());
        var result = await c.Run(start, new StartActionInput("container", verb, name));
        if (!result.Ok && result.Error!.Code == "confirm_core") return PageResult.Redirect("/containers/" + Uri.EscapeDataString(name) + "/confirm/" + verb);
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    /// <summary>A button of the pill that does it at once (the button is the confirmation, base decisions 465, 466).</summary>
    private PostButton Post(string verb, string label, string icon, ButtonKind kind) => new("/containers/" + _name, label) { Kind = kind, Mini = false, IconName = icon, Fields = [("do", verb)] };

    private string TabHref(string name, string tab) => "/containers/" + name + (tab == "overview" ? (_fromStack ? ContainerBodies.FromStack : "") : "?tab=" + tab + (_fromStack ? "&from=stack" : ""));

    public override void Define(PageBody page)
    {
        var v = _view!;
        page.TitleOf(_name).Back(_fromStack ? "/stacks?open=" + Uri.EscapeDataString(v.Stack) : "/containers");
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
        if (_canWrite && v.CanAct && v.Row.State == "running") tabs.Add(new("/containers/" + _name + "/terminal", "container.tab_terminal"));
        page.Add(new Tabs("container.tabs", [.. tabs]) { Small = true });
        var facts = new LiveRegion(LiveNames.RegionContainer, ContainerFactsPart.Address(_name), LiveNames.StreamMachine, ContainerBodies.Facts(v));
        IComponent main = _tab switch
        {
            "logs" => LogBodies.Box(_name, v.Logs ?? LogsView.None, _canWrite),
            "settings" => ContainerBodies.SettingsTab(v),
            "load" => new LiveRegion(LiveNames.RegionContainerLoad, ContainerFactsPart.Address(_name, main: true), LiveNames.StreamMachine, ContainerBodies.LoadTab(v)),
            _ => ContainerBodies.OverviewTab(v),
        };
        // the facts come first on a phone and stand at the right on a computer (dk-first)
        page.Add(new El(Tag.Div, new El(Tag.Div, main).Class("stack"), new El(Tag.Div, facts).Class("stack").Class("dk-first")).Class("dk-grid"));
        // the actions are the pill (UI-25), the one that fits what the container does now first: a running one is restarted or stopped, a stopped one is started or removed
        if (_canWrite && v.CanAct)
            page.Add(new ActionBar(null, null, v.Row.State == "paused"
                ? [new PostButton("/containers/" + _name, "act.unpause") { Kind = ButtonKind.Primary, Mini = false, IconName = "play", Fields = [("do", "unpause")] }, Post("stop", "act.stop", "power", ButtonKind.Quiet)]
                : v.Row.Running
                ? [Post("restart", "act.restart", "refresh", ButtonKind.Primary), Post("pause", "act.pause", "pause", ButtonKind.Quiet), Post("stop", "act.stop", "power", ButtonKind.Quiet)]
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
        if (_verb is not ("stop" or "restart" or "pause" or "remove")) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new ContainerIn(_name, "load", null, false));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var verb = c.Route("verb");
        if (verb is not ("stop" or "restart" or "pause" or "remove")) return Answers.Failed(Error.NotFound());
        var name = c.Route("name") ?? "";
        var result = verb == "remove" ? await c.Run(remove, new DockerApp.Deploy.ContainerInput(name)) : await c.Run(start, new StartActionInput("container", verb, name, Confirmed: true));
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
            action, back, danger: _verb == "stop", icon: _verb == "stop" ? "power" : _verb == "pause" ? "pause" : Ic.Refresh));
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
