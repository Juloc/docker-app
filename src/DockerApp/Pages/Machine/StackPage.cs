using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;

namespace DockerApp.Machine;

/// <summary>
/// One stack: its state, its containers with their load and their buttons, its volumes, and at the side its address, its database and its version; the last lines of a log arrive after the page as a deferred part. The three actions for the
/// whole stack (restart, start, stop) are each confirmed with a fresh proof (the step-up of the service); a post starts the action as a background job and leads to its page. Only the tab "Overview" exists yet (the others come with editing and
/// versions, docs/V1-BUILD.md), so it is the only one shown.
/// </summary>
[Page("/stacks/{name}", "docker.read", MaxBody = 4096, KeepOnStepUp = ["do"])]
public sealed class StackPage(ReadStackDetail read, StartAction start) : Page
{
    private StackDetail? _detail;
    private bool _canWrite;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new StackName(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _detail = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(start, new StartActionInput("project", form.Get("do"), c.Route("name") ?? ""));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var apps = _name == StackMath.Apps;
        if (apps) page.Title("stack.apps"); else page.TitleOf(_name);
        page.Sub(apps ? "stack.sub_apps" : "stack.sub").Back("/stacks");
        page.Add(new ProblemNotice(Form.Problem));
        if (_canWrite && _detail!.Line.CanAct) page.Add(ActionButtons.Write("/stacks/" + _name, "stack.actions_note"));
        page.Add(new Tabs("stack.tabs", new NavLink("/stacks/" + _name, "stack.tab_overview", Current: true)) { Small = true });
        page.Add(new LiveRegion(LiveNames.RegionStack, StackPart.Address(_name), LiveNames.StreamMachine, OverviewBodies.StackBody(_detail!, _canWrite)));
        if (_detail!.Stack.Containers.Count > 0) page.Add(new Deferred(StackLogsPart.Address(_name), 320));
    }
}

/// <summary>The three actions of a stack or a container as one row of buttons, and the line that says what they do and that each is confirmed. Every button posts to the page it stands on.</summary>
public static class ActionButtons
{
    public static IComponent Write(string action, string noteKey) =>
        new El(Tag.Div,
            new El(Tag.Div,
                new PostButton(action, "act.restart") { Kind = ButtonKind.Primary, Mini = false, IconName = "refresh", Fields = [("do", "restart")] },
                new PostButton(action, "act.start") { Kind = ButtonKind.Tonal, Mini = false, IconName = "bolt", Fields = [("do", "start")] },
                new PostButton(action, "act.stop") { Kind = ButtonKind.Danger, Mini = false, IconName = "power", Fields = [("do", "stop")] }).Class("chips"),
            KitParts.Quiet(Ic.Lock, new T(noteKey))).Class("stack");
}

/// <summary>The body of a stack's page on its own address.</summary>
[Part("/parts/stacks/{name}", "docker.read")]
public sealed class StackPart(ReadStackDetail read) : Part
{
    private StackDetail? _detail;
    private bool _canWrite;

    public static string Address(string name) => "/parts/stacks/" + name;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new StackName(c.Route("name") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _detail = result.Value;
    }

    public override IComponent Define() => OverviewBodies.StackBody(_detail!, _canWrite);
}

/// <summary>
/// The last lines of the log of the stack's container that most needs a look (else its first): a part that arrives after the page, in a box of a fixed height (SHELL-02). A protected stack's log is for those who may write, as everywhere.
/// </summary>
[Part("/parts/stacks/{name}/logs", "docker.read")]
public sealed class StackLogsPart(ReadStackDetail read, ReadLogs readLogs) : Part
{
    private string _container = "";
    private LogsView _logs = LogsView.None;

    public static string Address(string name) => "/parts/stacks/" + name + "/logs";

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new StackName(c.Route("name") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        var containers = result.Value.Stack.Containers;
        var worst = containers.Where(x => !x.Fine).OrderBy(x => x.Name, StringComparer.Ordinal).FirstOrDefault() ?? containers.FirstOrDefault(x => x.Running) ?? containers.FirstOrDefault();
        if (worst is null) { c.Fail(Error.NotFound()); return; }
        _container = worst.Name;
        var logs = await c.Run(readLogs, new LogsIn(_container, c.Allows("docker.write")));
        if (logs.Ok) _logs = logs.Value;
    }

    public override IComponent Define() => OverviewBodies.LogBox(_container, _logs);
}
