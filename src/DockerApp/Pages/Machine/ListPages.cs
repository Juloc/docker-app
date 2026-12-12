using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The list of all containers as ONE explorer table (<see cref="ContainersTable"/>; the owner's decisions of 9 Dec 2026): one bar with the search, the chips All, Running, Stopped and Needs a look (in the address, so it works without script) and the buttons
/// of the updates and the clean-up at the right; sortable heads; fixed places for nine row actions; a click on the name opens the whole page of the container. One service reads it from memory. Live by values only (decision 85): see <see cref="LiveCells"/>.
/// </summary>
[Page("/containers", "docker.read")]
public sealed class ContainersPage(ReadContainers read, StackHeads heads) : Page
{
    private ContainersView _view = ContainersView.NotRead;
    private string? _state, _query, _host;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private ListCtx _ctx = null!;
    private (StackLine Line, StackKid? Kid)? _sheet;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _state = ListBuild.ParseState(c.Query("f"));
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, ContainersTable.SortKeys, "name");
        _host = Uri.TryCreate(c.Origin, UriKind.Absolute, out var origin) ? origin.Host : null;
        var result = await c.Run(read, new ContainerFilter(_state, _query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value with { Lines = Explorer.Sorted(result.Value.Lines, _sort.Key, _sort.Descending, ContainersTable.Sorts) };
        _ctx = StacksPage.Ctx(c, Here(), new HashSet<string>());
        // the sheet of a row ("c:name"): the same sheet as in the stacks list, made from the last look at the machine (no call)
        if (c.Query("sheet") is { Length: > 2 } key && key.StartsWith("c:", StringComparison.Ordinal) && _view.Lines.FirstOrDefault(l => l.Row.Name == key[2..]) is { } line && heads.Of(line.Stack, null, null) is { } stack)
            _sheet = StacksPage.FindSheet([stack], key);
    }

    private string Here(bool withSort = true) => Explorer.Address("/containers", ("f", _state), ("q", _query), ("sort", withSort && _sort != ("name", false) ? _sort.Key : null), ("dir", withSort && _sort != ("name", false) ? (_sort.Descending ? "desc" : "asc") : null));

    public override void Define(PageBody page)
    {
        page.Title("containers.title").Sub("containers.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, _view.Catalog)) page.Add(p);
        List<(string, string)> keep = [];
        if (_state is not null) keep.Add(("f", _state));
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        var head = Explorer.Head("containers.search", "/containers", _query, "containers.search", keep, ContainerBodies.StateChips(_view, _state, _query), _canWrite ? new El(Tag.Div, ButtonList()).Class("cluster").Class("stk-buttons") : null);
        page.Add(ContainersTable.Build(_view, _canWrite, new EmptyState(Ic.Search, "containers.none", "containers.none.text"), _host ?? "localhost", head, Explorer.Foot(_view.Lines.Count, null, new EngineLine(_view.At, _view.Catalog)), new TableSort(_sort.Key, _sort.Descending, Here(false)), Here()));
        page.Add(new LiveRows(LiveNames.StreamContainerCells, _view.Counts.All, Here()));
        page.Add(new Raw((ref Html h) => h.Use("p/StacksList.js")));
        if (_sheet is { } found) page.Add(new SheetView(found.Line, found.Kid, _ctx, Here()));
        if (_canWrite) page.Add(new ActionBar(null, null, ButtonList()));
    }

    /// <summary>The buttons of the page: only pages that exist. On a wide screen they stand at the right of the bar; on a phone the page's bar hands them to the pill.</summary>
    private static IComponent[] ButtonList() =>
    [
        new LinkButton("/updates", "stacks.updates_check", ButtonKind.Quiet) { IconName = Ic.Refresh },
        new LinkButton("/updates/run", "stacks.updates_all", ButtonKind.Quiet) { IconName = "up" },
        new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = "trash" },
    ];
}

/// <summary>The list of the images as the base's explorer table: a search, sortable headers, the state in words, "⋯" with fetch again and remove, a panel on a click, and the pill with "Clean up" and the actions of the ticked images. The images are counted every five minutes, and the foot says when.</summary>
[Page("/images", "docker.read")]
public sealed class ImagesPage(ReadImages read) : Page
{
    private ImagesView _view = ImagesView.NotRead;
    private string? _query;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private Guid? _open;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, StoreBodies.ImageSortKeys, "name");
        var result = await c.Run(read, new ImageFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value with { Lines = Explorer.Sorted(result.Value.Lines, _sort.Key, _sort.Descending, StoreBodies.ImageSorts) };
        if (Guid.TryParse(c.Query(TablePanel<ImageLine>.Query), out var id)) _open = id;
    }

    private string Here(bool withSort = true) => Explorer.Address("/images", ("q", _query), ("sort", withSort && _sort != ("name", false) ? _sort.Key : null), ("dir", withSort && _sort != ("name", false) ? (_sort.Descending ? "desc" : "asc") : null));

    public override void Define(PageBody page)
    {
        page.Title("images.title").Sub("images.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, CatalogState.Ok)) page.Add(p);
        List<(string, string)> keep = [];
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        var head = Explorer.Head("images.search", "/images", _query, "images.search", keep, null);
        var selection = _canWrite ? StoreBodies.ImageSelection() : null;
        page.Add(StoreBodies.ImageExplorer(_view.Lines, _canWrite, new EmptyState(Ic.Search, "images.none", "images.none.text"), _open, head, Explorer.Foot(_view.Lines.Count, null, StoreBodies.Counted(_view.CountedAt)), new TableSort(_sort.Key, _sort.Descending, Here(false)), selection));
        if (_open is { } open && _view.Lines.FirstOrDefault(l => RowIds.Of(ListPanels.ImagePath(Explorer.Hex(l.Image.Id))) == open) is { } line) page.Add(ListPanels.Image(line, _canWrite, Here()));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Primary) { IconName = "trash" }) { Pill = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
    }
}

/// <summary>The list of the volumes as the base's explorer table: a search, sortable headers, the state in words, "⋯" with copy and delete (a volume that nothing uses can be deleted, with its copy first), a panel on a click and the ticked volumes copied from the pill. A warning shows when the backup folder is 80 per cent full.</summary>
[Page("/volumes", "docker.read")]
public sealed class VolumesPage(ReadVolumes read) : Page
{
    private VolumesView _view = VolumesView.NotRead;
    private string? _query, _after, _next;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private Guid? _open;
    private IReadOnlyList<VolumeLine> _shown = [];

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _after = c.Query("after") is { Length: > 0 and <= 200 } a ? a : null;
        _sort = Explorer.ParseSort(c, StoreBodies.VolumeSortKeys, "name");
        var result = await c.Run(read, new VolumeFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var lines = Explorer.Sorted(_view.Lines, _sort.Key, _sort.Descending, StoreBodies.VolumeSorts);
        // a long list is cut by a cursor: the name of the last row shown
        if (_after is not null && lines.ToList().FindIndex(l => l.Volume.Name == _after) is >= 0 and var at) lines = [.. lines.Skip(at + 1)];
        if (lines.Count > StoreBodies.VolumePage) { lines = [.. lines.Take(StoreBodies.VolumePage)]; _next = lines[^1].Volume.Name; }
        _shown = lines;
        if (Guid.TryParse(c.Query(TablePanel<VolumeLine>.Query), out var id)) _open = id;
    }

    private string Here(bool withSort = true, string? after = null) => Explorer.Address("/volumes", ("q", _query), ("sort", withSort && _sort != ("name", false) ? _sort.Key : null), ("dir", withSort && _sort != ("name", false) ? (_sort.Descending ? "desc" : "asc") : null), ("after", after));

    public override void Define(PageBody page)
    {
        page.Title("volumes.title").Sub("volumes.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, CatalogState.Ok)) page.Add(p);
        if (_view.Space is { Warn: true } space) page.Add(new Notice("warn", new Say("copies.warn", ("percent", space.UsedPercent.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        List<(string, string)> keep = [];
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        var head = Explorer.Head("volumes.search", "/volumes", _query, "volumes.search", keep, null);
        var selection = _canWrite ? StoreBodies.VolumeSelection() : null;
        page.Add(StoreBodies.VolumeExplorer(_shown, _canWrite, new EmptyState(Ic.Search, "volumes.none", "volumes.none.text"), _open, head, Explorer.Foot(_shown.Count, _next is null ? null : Here(true, _next), StoreBodies.Counted(_view.CountedAt)), new TableSort(_sort.Key, _sort.Descending, Here(false)), selection));
        if (_open is { } open && _view.Lines.FirstOrDefault(l => RowIds.Of(ListPanels.VolumePath(l.Volume.Name)) == open) is { } line) page.Add(ListPanels.Volume(line, _canWrite, Here()));
        if (_canWrite && _view.Space is { Configured: false }) page.Add(new El(Tag.P, new T("copies.no_dir")).Class("muted"));
        if (_canWrite) page.Add(new ActionBar(null, null, new Text("")) { Pill = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
    }
}
