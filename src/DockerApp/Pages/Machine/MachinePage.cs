using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// What runs on this machine (the first page of the UI Designer's design): the number of containers and how many need a look, the chips, every stack with its state and load, the load of the machine, and what needs a look. Reads two services
/// from memory; the live region redraws the body when the numbers or states change (DECISIONS 36). Nothing on the page changes anything; a stack's page does.
/// </summary>
[Page("/", "docker.read")]
public sealed class MachinePage(ReadMachine read, ReadLoad readLoad) : Page
{
    private MachineView _view = MachineView.NotRead;
    private LoadView _load = LoadView.NotRead;
    private Show _show;

    public override async ValueTask Load(PageContext c)
    {
        _show = StackMath.ParseShow(c.Query("f"));
        var machine = await c.Run(read, default);
        if (!machine.Ok) { c.Fail(machine.Error!); return; }
        _view = machine.Value;
        var load = await c.Run(readLoad, default);
        if (load.Ok) _load = load.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("machine.title").Sub("machine.sub");
        page.Add(new LiveRegion(LiveNames.RegionMachine, MachinePart.Address(_show), LiveNames.StreamMachine, MachineBodies.Overview(_view, _load, _show)));
        page.Add(new EngineLine(_view));
    }
}

/// <summary>The body of the first page on its own address: what the live region asks for again, and what a person without script opens.</summary>
[Part("/parts/machine", "docker.read")]
public sealed class MachinePart(ReadMachine read, ReadLoad readLoad) : Part
{
    private MachineView _view = MachineView.NotRead;
    private LoadView _load = LoadView.NotRead;
    private Show _show;

    public static string Address(Show show) => show == Show.All ? "/parts/machine" : "/parts/machine?f=" + StackMath.Word(show);

    public override async ValueTask Load(PageContext c)
    {
        _show = StackMath.ParseShow(c.Query("f"));
        var machine = await c.Run(read, default);
        if (!machine.Ok) { c.Fail(machine.Error!); return; }
        _view = machine.Value;
        var load = await c.Run(readLoad, default);
        if (load.Ok) _load = load.Value;
    }

    public override IComponent Define() => MachineBodies.Overview(_view, _load, _show);
}
