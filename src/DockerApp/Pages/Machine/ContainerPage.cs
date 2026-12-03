using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;

namespace DockerApp.Machine;

/// <summary>
/// One container: what it takes right now (processor, memory, network, disk) and the last ten minutes of its processor, its details, and its log followed live. The three actions are for this container only, each confirmed with a fresh
/// proof. The load and the log are live regions on their own streams (DECISIONS 36); the log may hold what a program printed, so the page is for those who may read this app at all.
/// </summary>
[Page("/containers/{name}", "docker.read", MaxBody = 4096, KeepOnStepUp = ["do"])]
public sealed class ContainerPage(ReadMachine read, ReadLoad readLoad, ReadLogs readLogs, StartAction start) : Page
{
    private MachineView _view = MachineView.NotRead;
    private LoadView _load = LoadView.NotRead;
    private LogsView _logs = LogsView.None;
    private ContainerRow? _row;
    private StackView? _stack;
    private bool _canWrite;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        var machine = await c.Run(read, default);
        if (!machine.Ok) { c.Fail(machine.Error!); return; }
        _view = machine.Value;
        if (StackMath.FindContainer(_view, _name) is not { } found) { c.Fail(Error.NotFound()); return; }
        (_stack, _row) = found;
        var load = await c.Run(readLoad, default);
        if (load.Ok) _load = load.Value;
        var logs = await c.Run(readLogs, new LogsIn(_name, _canWrite));
        if (logs.Ok) _logs = logs.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(start, new StartActionInput("container", form.Get("do"), c.Route("name") ?? ""));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.TitleOf(_name).Back("/stacks/" + _stack!.Name);
        if (_stack.Name == StackMath.Apps) page.Sub("container.sub_apps"); else page.Sub("container.sub");
        page.Add(new ProblemNotice(Form.Problem));
        if (_canWrite) page.Add(ActionButtons.Write("/containers/" + _name, "container.actions_note"));
        page.Add(new LiveRegion(LiveNames.RegionContainer, ContainerLoadPart.Address(_name), LiveNames.StreamMachine, MachineBodies.Container(_row!, _load, _view)));
        page.Add(new LiveRegion(LiveNames.RegionLogs, ContainerLogsPart.Address(_name), LiveNames.LogsStream(_name), MachineBodies.Logs(_logs)));
    }
}

/// <summary>The load and details of a container on their own address.</summary>
[Part("/parts/containers/{name}/load", "docker.read")]
public sealed class ContainerLoadPart(ReadMachine read, ReadLoad readLoad) : Part
{
    private MachineView _view = MachineView.NotRead;
    private LoadView _load = LoadView.NotRead;
    private ContainerRow? _row;

    public static string Address(string name) => "/parts/containers/" + name + "/load";

    public override async ValueTask Load(PageContext c)
    {
        var machine = await c.Run(read, default);
        if (!machine.Ok) { c.Fail(machine.Error!); return; }
        _view = machine.Value;
        if (StackMath.FindContainer(_view, c.Route("name") ?? "") is not { } found) { c.Fail(Error.NotFound()); return; }
        _row = found.Row;
        var load = await c.Run(readLoad, default);
        if (load.Ok) _load = load.Value;
    }

    public override IComponent Define() => MachineBodies.Container(_row!, _load, _view);
}

/// <summary>The log of a container on its own address.</summary>
[Part("/parts/containers/{name}/logs", "docker.read")]
public sealed class ContainerLogsPart(ReadLogs readLogs) : Part
{
    private LogsView _logs = LogsView.None;

    public static string Address(string name) => "/parts/containers/" + name + "/logs";

    public override async ValueTask Load(PageContext c)
    {
        var logs = await c.Run(readLogs, new LogsIn(c.Route("name") ?? "", c.Allows("docker.write")));
        if (!logs.Ok) { c.Fail(logs.Error!); return; }
        _logs = logs.Value;
    }

    public override IComponent Define() => MachineBodies.Logs(_logs);
}
