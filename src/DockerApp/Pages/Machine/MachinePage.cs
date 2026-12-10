using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The first page (the overview of the agreed look): the strip of the machine's numbers, the stacks with their state and load, what needs a look and the day of the load. One service reads all of it from memory and from the app's own table of
/// stacks; the live region redraws the body when the numbers or states change (DECISIONS 36). The buttons of a row start the actions that exist (restart, start, stop), each confirmed with a fresh proof on the page it leads to.
/// </summary>
[Page("/", "docker.read")]
public sealed class MachinePage(ReadOverview read) : Page
{
    private OverviewView _view = OverviewView.NotRead;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new StackFilter(Needs: true));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("overview.title").Sub("overview.sub");
        page.Add(new LiveRegion(LiveNames.RegionMachine, MachinePart.Address, LiveNames.StreamMachine, OverviewBodies.Overview(_view, _canWrite)));
        if (_view.Stacks.Count > 0) page.Add(new Deferred(RecentPart.Address, 280));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Primary) { IconName = "trash" }) { Pill = true });
    }
}

/// <summary>The body of the first page on its own address: what the live region asks for again, and what a person without script opens.</summary>
[Part("/parts/machine", "docker.read")]
public sealed class MachinePart(ReadOverview read) : Part
{
    private OverviewView _view = OverviewView.NotRead;
    private bool _canWrite;

    public const string Address = "/parts/machine";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new StackFilter(Needs: true));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override IComponent Define() => OverviewBodies.Overview(_view, _canWrite);
}
