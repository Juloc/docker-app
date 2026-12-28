using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The containers of this machine: the one bar (search, state, stack) over base's explorer table (<see cref="ContainersTable"/>). Live by VALUES only: see <see cref="LiveCells"/>.</summary>
// every row carries its keys as small forms of base (about 2 kB), so a page of 80 rows is heavier than the usual 100 kB
[Page("/containers", "docker.read")]
[Budget(Kb = 220)]
public sealed class ContainersPage(ReadContainers read, StackHeads heads, TextCatalog texts) : Page
{
    private ContainersView _view = ContainersView.NotRead;
    private IReadOnlyList<ContainerLine> _shown = [];
    private string _state = "", _stack = "";
    private string? _query;
    private string _host = "localhost";
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private FilterItem[] _filters = [];
    private readonly Dictionary<string, StackLine?> _stacks = [];
    private string? _next;
    private int _count;

    /// <summary>The stack line and the container line of a row, for its keys (one look at the machine per stack, no call).</summary>
    private (StackLine Line, StackKid Kid)? Kid(ContainerLine l)
    {
        if (!_stacks.TryGetValue(l.Stack, out var stack)) _stacks[l.Stack] = stack = heads.Of(l.Stack, null, null);
        return stack?.Kids?.FirstOrDefault(k => k.Row.Name == l.Row.Name) is { } kid ? (stack, kid) : null;
    }

    private static bool InState(ContainerLine l, string state) => state switch
    {
        "running" => l.Row.Running, "stopped" => !l.Row.Running && !l.Row.Finished, "look" => !l.Row.Fine, _ => true,
    };

    public override async ValueTask Load(PageContext c)
    {
        // the old address of a container's sheet leads to the container's page (C12)
        if (StacksPage.OldSheetTarget(c.Query("sheet")) is { } target) { c.Redirect(target); return; }
        _canWrite = c.Allows("docker.write");
        _state = Lists.Pick(c.Query("f"), "running", "stopped", "look");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, ContainersTable.SortKeys, "name");
        if (Uri.TryCreate(c.Origin, UriKind.Absolute, out var origin)) _host = origin.Host;
        var result = await c.Run(read, new ContainerFilter(null, _query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var names = _view.Lines.Select(l => l.Stack).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        _stack = Lists.Pick(c.Query("stack"), [.. names]);
        var lines = Explorer.Sorted([.. _view.Lines.Where(l => InState(l, _state) && (_stack.Length == 0 || l.Stack == _stack))], _sort.Key, _sort.Descending, ContainersTable.Sorts);
        _count = lines.Count;
        (_shown, _next) = Lists.Cut(lines, Lists.After(c), l => l.Row.Name);
        var words = new Lists.Words(texts, c);
        _filters =
        [
            FilterItem.Select("f", "filter.state", [words.Plain("", "chip.all"), words.Counted("running", "chip.running", _view.Counts.Running), words.Counted("stopped", "stk.state.off", _view.Counts.Stopped), words.Counted("look", "chip.look", _view.Counts.Look)], _state),
            FilterItem.Select("stack", "filter.stack", [words.Plain("", "chip.all"), .. names.Select(n => new Choice(n, "", Text: (n == StackMath.Apps ? words["stack.apps"] : n) + " (" + _view.Lines.Count(l => l.Stack == n).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")"))], _stack),
        ];
    }

    private string Here() => Lists.Address("/containers", _sort, ("f", _state), ("stack", _stack), ("q", _query));

    public override void Define(PageBody page)
    {
        page.Title("containers.title").HeadUnseen().SearchInPage();
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, _view.Catalog)) page.Add(p);
        page.Add(ContainersTable.Build(_shown, _view.Host, _canWrite, new EmptyState(Ic.Search, "containers.none", "containers.none.text"), _host, Here(), Kid,
            Lists.Bar("containers.search", "/containers", _query, _filters, _sort), Lists.Foot(_count, _view.Lines.Count, _next is null ? null : Lists.Address("/containers", _sort, ("f", _state), ("stack", _stack), ("q", _query), ("after", _next)), new EngineLine(_view.At, _view.Catalog)),
            new TableSort(_sort.Key, _sort.Descending, Lists.Address("/containers", ("name", false), ("f", _state), ("stack", _stack), ("q", _query)))));
        page.Add(new LiveRows(LiveNames.StreamContainerCells, _view.Counts.All, Here()));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/updates", "stacks.updates_all", ButtonKind.Quiet) { IconName = Signs.Update }, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = Signs.CleanUp }) { Pill = true });
    }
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
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Primary) { IconName = "trash" }) { Pill = true, InHeadWide = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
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
        if (_canWrite && _view.Space is { Configured: false }) page.Add(new Muted("copies.no_dir"));
        if (_canWrite) page.Add(new ActionBar(null, null, new Text("")) { Pill = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
    }
}
