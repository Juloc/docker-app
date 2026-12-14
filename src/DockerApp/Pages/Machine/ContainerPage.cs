using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Databases;

namespace DockerApp.Machine;

/// <summary>
/// One container (owner's C3): Settings is the page (the load of the moment, ports, networks, mounts, the labels of Compose, what it was started with; every value of the environment is dots); Logs leads to the one logs view (<see cref="LogsPage"/>)
/// and Terminal to the terminal. The old tabs <c>overview</c> and <c>load</c> are Settings and <c>logs</c> leads to the logs view. The facts at the side are a live region (DECISIONS 36). Start is one click;
/// a stop, a pause and a restart are asked once on the page of their own (<see cref="ContainerConfirmPage"/>, DECISIONS 67). One service reads the page.
/// </summary>
[Page("/containers/{name}", "docker.read", MaxBody = 4096)]
public sealed class ContainerPage(ReadContainer read, StartAction start, StackHeads heads) : Page
{
    private ContainerPageView? _view;
    private bool _canWrite;
    private string _name = "";
    private bool _fromStack;
    private IReadOnlyList<ActionSlot> _acts = [];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        // the logs are one view for every container: the old tab leads there with this container chosen
        if (c.Query("tab") == "logs") { c.Redirect("/logs?c=" + Uri.EscapeDataString(_name)); return; }
        _fromStack = c.Query("from") == "stack";
        var result = await c.Run(read, new ContainerIn(_name, "settings", null, _canWrite));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        // the actions are the one rule of the stacks list (MUI-3): the kid comes from the stack's line, as in the lists
        if (heads.Of(_view.Stack, null, null) is { } stack && stack.Kids?.FirstOrDefault(k => k.Row.Name == _name) is { } kid) _acts = StackRules.KidActions(stack, kid, _canWrite);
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

    private ActionSlot? Slot(RowAct act) => _acts.FirstOrDefault(a => a.Act == act);

    /// <summary>The button of an action the rule offers: the post that does it, the link to the question for a core container's stop, or the greyed one with its reason; nothing when the rule does not offer it.</summary>
    private void Add(List<IComponent> pill, RowAct act, string verb, string label, string icon, ButtonKind kind)
    {
        if (Slot(act) is not { } slot) return;
        if (slot.Mode == ActMode.Disabled) pill.Add(new Raw((ref Html h) => StacksMarkup.Off(ref h, slot, false)));
        else if (slot.Mode == ActMode.Question) pill.Add(new LinkButton("/containers/" + _name + "/confirm/" + verb, label, ButtonKind.Quiet) { IconName = icon, Dialog = true });
        else pill.Add(new PostButton("/containers/" + _name, label) { Kind = kind, Mini = false, IconName = icon, Fields = [("do", verb)] });
    }

    /// <summary>A button of the pill that does it at once (the button is the confirmation, base decisions 465, 466).</summary>
    private PostButton Post(string verb, string label, string icon, ButtonKind kind) => new("/containers/" + _name, label) { Kind = kind, Mini = false, IconName = icon, Fields = [("do", verb)] };


    public override void Define(PageBody page)
    {
        var v = _view!;
        page.TitleOf(_name).Back(_fromStack ? "/stacks?open=" + Uri.EscapeDataString(v.Stack) : "/containers");
        page.Sub(v.Stack == StackMath.Apps ? "container.sub_apps" : "container.sub");
        page.Add(new ProblemNotice(Form.Problem));
        // Logs and Terminal lead to their own views; Settings is this page (owner's C3)
        var tabs = new List<NavLink>
        {
            new("/logs?c=" + Uri.EscapeDataString(_name), "container.tab_logs"),
            new("/containers/" + _name + (_fromStack ? ContainerBodies.FromStack : ""), "container.tab_settings", Current: true),
        };
        // the terminal is a workspace page of its own (decision 77): offered for a running container that may be acted on, to a person who may write
        if (Slot(RowAct.Terminal) is not null) tabs.Insert(1, new("/containers/" + _name + "/terminal", "container.tab_terminal"));
        page.Add(new Tabs("container.tabs", [.. tabs]) { Small = true });
        var facts = new LiveRegion(LiveNames.RegionContainer, ContainerFactsPart.Address(_name), LiveNames.StreamMachine, ContainerBodies.Facts(v));
        var load = new LiveRegion(LiveNames.RegionContainerLoad, ContainerFactsPart.Address(_name, main: true), LiveNames.StreamMachine, ContainerBodies.LoadTab(v));
        IComponent main = new El(Tag.Div, load, ContainerBodies.OverviewTab(v), ContainerBodies.SettingsTab(v)).Class("stack");
        // the facts come first on a phone and stand at the right on a computer (dk-first)
        page.Add(new El(Tag.Div, main, new El(Tag.Div, facts).Class("stack").Class("dk-first")).Class("dk-grid"));
        // the actions are the pill (UI-25), the one that fits what the container does now first: a running one is restarted or stopped, a stopped one is started or removed
        var pill = new List<IComponent>();
        if (v.Row.State == "paused") { Add(pill, RowAct.Resume, "unpause", "act.unpause", "play", ButtonKind.Primary); Add(pill, RowAct.Stop, "stop", "act.stop", "power", ButtonKind.Quiet); }
        else if (v.Row.Running) { Add(pill, RowAct.Restart, "restart", "act.restart", "refresh", ButtonKind.Primary); Add(pill, RowAct.Pause, "pause", "act.pause", "pause", ButtonKind.Quiet); Add(pill, RowAct.Stop, "stop", "act.stop", "power", ButtonKind.Quiet); }
        else
        {
            Add(pill, RowAct.Start, "start", "act.start", "bolt", ButtonKind.Primary);
            if (_canWrite && v.CanAct) pill.Add(new LinkButton("/containers/" + _name + "/confirm/remove", "act.remove", ButtonKind.QuietDanger) { IconName = "trash", Dialog = true });       // removing is not part of the stacks list's rule: it keeps its own gate
        }
        if (pill.Count > 0) page.Add(new ActionBar(null, null, [.. pill]) { Pill = true, InHeadWide = true });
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
                page.TitleOf(_name).AddDialog(RefusedDialog.Card("confirm.remove.title", _name, [new Muted(new TWith("confirm.remove.container", "name", _name)), new Notice("warn", new T("confirm.remove.running"))], back));
                return;
            }
            page.TitleOf(_name).AddDialog(new ConfirmDialog("confirm.remove.title", [new Muted(new TWith("confirm.remove.container", "name", _name)), loose ? new Notice("danger", new T("confirm.remove.loose")) : new Muted(new TWith("confirm.remove.stack", "stack", v.Stack)), new Muted("confirm.remove.volumes")], "act.remove", action, back, danger: true, icon: Ic.Trash) { TitleValues = [("name", _name)] });
            return;
        }
        page.TitleOf(_name).AddDialog(new ConfirmDialog("confirm." + _verb + ".title", [new Muted(new TWith("confirm." + _verb + ".container", "name", _name))], "act." + _verb, action, back, danger: _verb == "stop", icon: _verb == "stop" ? "power" : _verb == "pause" ? "pause" : Ic.Refresh) { TitleValues = [("name", _name)] });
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
