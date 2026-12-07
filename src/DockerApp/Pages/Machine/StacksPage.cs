using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The list of the stacks: a search and the chips of the kinds (Family, Foreign, Core) in the address, so it works without script, and the dense table. The table is a live region (DECISIONS 36); the bar is not, so what is typed stays.
/// </summary>
[Page("/stacks", "docker.read")]
public sealed class StacksPage(ReadOverview read) : Page
{
    private OverviewView _view = OverviewView.NotRead, _all = OverviewView.NotRead;
    private string? _kind, _query;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _kind = OverviewBuild.ParseKind(c.Query("f"));
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        // the chips count the stacks of the word searched, whatever the kind; so the list is the counted ones cut to the kind here, and one read serves both
        var result = await c.Run(read, new StackFilter(null, _query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _all = result.Value;
        _view = _kind is null ? _all : _all with { Stacks = [.. _all.Stacks.Where(s => s.Kind == _kind)] };
    }

    public override void Define(PageBody page)
    {
        page.Title("stacks.title").Sub("stacks.sub");
        if (_canWrite) page.Add(new El(Tag.Div, new LinkButton("/install", "stacks.install", ButtonKind.Primary) { IconName = "download" }, new LinkButton("/foreign/add", "install.foreign", ButtonKind.Tonal) { IconName = "plus" }).Class("form-actions"));
        var region = new LiveRegion(LiveNames.RegionStacks, StacksPart.Address(_kind, _query), LiveNames.StreamMachine, OverviewBodies.StackList(_view, _canWrite));
        page.Add(new El(Tag.Section, new ListBar("/stacks", _query, "stacks.search", _kind is null ? [] : [("f", _kind)], OverviewBodies.KindChips(_all, _view.Stacks, _kind, _query)), _canWrite ? BulkBar.For("stacks") : new Text(""), region).Class("panel").Class("table-panel").Class("dk-bulk"));
        page.Add(new EngineLine(_view.At, _view.Catalog));
    }
}

/// <summary>The table of the list on its own address.</summary>
[Part("/parts/stacks", "docker.read")]
public sealed class StacksPart(ReadOverview read) : Part
{
    private OverviewView _view = OverviewView.NotRead;
    private bool _canWrite;

    public static string Address(string? kind, string? query)
    {
        var pairs = new List<string>();
        if (kind is not null) pairs.Add("f=" + kind);
        if (!string.IsNullOrWhiteSpace(query)) pairs.Add("q=" + Uri.EscapeDataString(query));
        return pairs.Count == 0 ? "/parts/stacks" : "/parts/stacks?" + string.Join('&', pairs);
    }

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var kind = OverviewBuild.ParseKind(c.Query("f"));
        var result = await c.Run(read, new StackFilter(kind, c.Query("q") is { Length: > 0 and <= 80 } q ? q : null));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override IComponent Define() => OverviewBodies.StackList(_view, _canWrite);
}
