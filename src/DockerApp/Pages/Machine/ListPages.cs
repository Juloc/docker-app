using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The list of all containers: a search and the chips All, Running, Stopped and Needs a look in the address (so it works without script), and the dense table. The table is a live region (DECISIONS 36); the bar is not, so what is typed stays.
/// One service reads it from memory. A start is one click in a row; a stop and a restart lead to the page that asks first.
/// </summary>
[Page("/containers", "docker.read")]
public sealed class ContainersPage(ReadContainers read) : Page
{
    private ContainersView _view = ContainersView.NotRead;
    private string? _state, _query;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _state = ListBuild.ParseState(c.Query("f"));
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        var result = await c.Run(read, new ContainerFilter(_state, _query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("containers.title").Sub("containers.sub");
        var region = new LiveRegion(LiveNames.RegionContainers, ContainersPart.Address(_state, _query), LiveNames.StreamMachine, ContainerBodies.List(_view, _canWrite));
        page.Add(new El(Tag.Section, new ListBar("/containers", _query, "containers.search", _state is null ? [] : [("f", _state)], ContainerBodies.StateChips(_view, _state, _query)), _canWrite ? BulkBar.For("containers") : new Text(""), region).Class("panel").Class("table-panel").Class("dk-bulk"));
        page.Add(new EngineLine(_view.At, _view.Catalog));
    }
}

/// <summary>The table of the container list on its own address.</summary>
[Part("/parts/containers", "docker.read")]
public sealed class ContainersPart(ReadContainers read) : Part
{
    private ContainersView _view = ContainersView.NotRead;
    private bool _canWrite;

    public static string Address(string? state, string? query)
    {
        var pairs = new List<string>();
        if (state is not null) pairs.Add("f=" + state);
        if (!string.IsNullOrWhiteSpace(query)) pairs.Add("q=" + Uri.EscapeDataString(query));
        return pairs.Count == 0 ? "/parts/containers" : "/parts/containers?" + string.Join('&', pairs);
    }

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new ContainerFilter(ListBuild.ParseState(c.Query("f")), c.Query("q") is { Length: > 0 and <= 80 } q ? q : null));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override IComponent Define() => ContainerBodies.List(_view, _canWrite);
}

/// <summary>The list of the images: a search and the dense table, with a button to fetch an image again, one to remove it and a link to the clean-up (slice 3b). The images are counted every five minutes, and the page says when.</summary>
[Page("/images", "docker.read")]
public sealed class ImagesPage(ReadImages read) : Page
{
    private ImagesView _view = ImagesView.NotRead;
    private string? _query;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        var result = await c.Run(read, new ImageFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("images.title").Sub("images.sub");
        if (_canWrite) page.Action(new LinkButton("/cleanup", "cleanup.link", ButtonKind.Tonal) { IconName = "trash" });
        page.Add(new El(Tag.Section, new ListBar("/images", _query, "images.search", [], null), _canWrite ? BulkBar.For("images") : new Text(""), StoreBodies.Images(_view, _canWrite)).Class("panel").Class("table-panel").Class("dk-bulk"));
    }
}

/// <summary>The list of the volumes: a search and the dense table with the size, the stack, who uses each and its newest copy. A volume that nothing uses can be deleted, with its copy first (<c>/volumes/&lt;name&gt;/confirm/delete</c>, slice 3a); a warning shows when the backup folder is 80 per cent full.</summary>
[Page("/volumes", "docker.read")]
public sealed class VolumesPage(ReadVolumes read) : Page
{
    private VolumesView _view = VolumesView.NotRead;
    private string? _query, _after;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _after = c.Query("after") is { Length: > 0 and <= 200 } a ? a : null;
        var result = await c.Run(read, new VolumeFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("volumes.title").Sub("volumes.sub");
        page.Add(new El(Tag.Section, new ListBar("/volumes", _query, "volumes.search", [], null), _canWrite ? BulkBar.For("volumes") : new Text(""), StoreBodies.Volumes(_view, _canWrite, _after, _query)).Class("panel").Class("table-panel").Class("dk-bulk"));
    }
}
