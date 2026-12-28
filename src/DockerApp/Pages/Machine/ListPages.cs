using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The containers of this machine: the one bar (search, state, stack) over base's explorer table (<see cref="ContainersTable"/>). Live by VALUES only: see <see cref="LiveCells"/>.</summary>
// a full page of 80 rows with the keys the server writes (rule 30) is about 250 kB (the shell of a list is 28 kB, a row 2 to 3 kB)
[Page("/containers", "docker.read")]
[Budget(Kb = 260)]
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
    private Guid? _open;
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
        if (Guid.TryParse(c.Query(TablePanel<ContainerLine>.Query), out var id)) _open = id;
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
        if (_canWrite) page.Add(RowKeys.Form(Here()));
        page.Add(ContainersTable.Build(_shown, _view.Host, _canWrite, new EmptyState(Ic.Search, "containers.none", "containers.none.text"), _host, Kid,
            Lists.Bar("containers.search", "/containers", _query, _filters, _sort), Lists.Foot(_count, _view.Lines.Count, _next is null ? null : Lists.Address("/containers", _sort, ("f", _state), ("stack", _stack), ("q", _query), ("after", _next)), new EngineLine(_view.At, _view.Catalog)),
            new TableSort(_sort.Key, _sort.Descending, Lists.Address("/containers", ("name", false), ("f", _state), ("stack", _stack), ("q", _query))), page: Here(), open: _open));
        page.Add(new LiveRows(LiveNames.StreamContainerCells, _view.Counts.All, Here()));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/updates", "stacks.updates_all", ButtonKind.Quiet) { IconName = Signs.Update }, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = Signs.CleanUp }) { Pill = true });
    }
}

/// <summary>The images of this machine as the approved draft has them: search, origin, state and stack in one bar; image, origin, state, size, used by, date and source in the table; a row folds open to its facts. The images are counted every five minutes, and the foot says when.</summary>
[Page("/images", "docker.read")]
[Budget(Kb = 230)]
public sealed class ImagesPage(ReadImages read, TextCatalog texts) : Page
{
    private ImagesView _view = ImagesView.NotRead;
    private IReadOnlyList<ImageLine> _shown = [];
    private string _origin = "", _state = "", _stack = "";
    private string? _query;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private Guid? _open;
    private FilterItem[] _filters = [];
    private string? _after, _next;
    private int _count;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _after = Lists.After(c);
        _origin = Lists.Pick(c.Query("o"), "own", "pulled");
        _state = Lists.Pick(c.Query("f"), "used", "unused");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, ImagesTable.SortKeys, "name");
        if (Guid.TryParse(c.Query(TablePanel<ImageLine>.Query), out var id)) _open = id;
        var result = await c.Run(read, new ImageFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var stacks = _view.Lines.SelectMany(l => ImagesTable.Stacks(l)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        _stack = Lists.Pick(c.Query("stack"), [.. stacks]);
        _shown = Explorer.Sorted([.. _view.Lines.Where(l => (_origin.Length == 0 || ImagesTable.Own(l) == (_origin == "own")) && (_state.Length == 0 || (l.UsedBy.Count > 0) == (_state == "used"))
            && (_stack.Length == 0 || ImagesTable.Stacks(l).Contains(_stack)))], _sort.Key, _sort.Descending, ImagesTable.Sorts);
        _count = _shown.Count;
        (_shown, _next) = Lists.Cut(_shown, _after, l => Explorer.Hex(l.Image.Id));
        var words = new Lists.Words(texts, c);
        _filters =
        [
            FilterItem.Select("o", "col.origin", [words.Plain("", "chip.all"), words.Counted("own", "images.origin.own", _view.Lines.Count(ImagesTable.Own)), words.Counted("pulled", "images.origin.pulled", _view.Lines.Count(l => !ImagesTable.Own(l)))], _origin),
            FilterItem.Select("f", "col.stand", [words.Plain("", "chip.all"), words.Counted("used", "store.in_use", _view.Lines.Count(l => l.UsedBy.Count > 0)), words.Counted("unused", "store.unused", _view.Lines.Count(l => l.UsedBy.Count == 0))], _state),
            FilterItem.Select("stack", "col.stack", [words.Plain("", "chip.all"), .. stacks.Select(n => new Choice(n, "", Text: (n == StackMath.Apps ? words["stack.apps"] : n) + " (" + _view.Lines.Count(l => ImagesTable.Stacks(l).Contains(n)).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")"))], _stack),
        ];
    }

    private (string, string?)[] Words() => [("o", _origin), ("f", _state), ("stack", _stack), ("q", _query)];

    public override void Define(PageBody page)
    {
        page.Title("images.title").HeadUnseen().SearchInPage();
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, CatalogState.Ok)) page.Add(p);
        var here = Lists.Address("/images", _sort, [.. Words(), ("after", _after)]);
        if (_canWrite) page.Add(RowKeys.Form(here));
        var selection = _canWrite ? ImagesTable.Selection() : null;
        page.Add(ImagesTable.Build(_shown, _canWrite, here, _open, new EmptyState(Ic.Search, "images.none", "images.none.text"), Lists.Bar("images.search", "/images", _query, _filters, _sort),
            Lists.Foot(_count, _view.Lines.Count, _next is null ? null : Lists.Address("/images", _sort, [.. Words(), ("after", _next)]), new EngineLine(_view.CountedAt)), new TableSort(_sort.Key, _sort.Descending, Lists.Address("/images", ("name", false), Words())), selection));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = Signs.CleanUp }) { Pill = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
    }
}

/// <summary>The volumes: search, state and stack in one bar; name, state, size, stack, who uses it and the newest copy in the table; a row folds open to its facts. A warning shows when the backup folder is 80 per cent full.</summary>
[Page("/volumes", "docker.read")]
[Budget(Kb = 150)]
public sealed class VolumesPage(ReadVolumes read, TextCatalog texts) : Page
{
    private VolumesView _view = VolumesView.NotRead;
    private IReadOnlyList<VolumeLine> _shown = [];
    private string _state = "", _stack = "";
    private string? _query, _after, _next;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private Guid? _open;
    private int _count;
    private FilterItem[] _filters = [];

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _state = Lists.Pick(c.Query("f"), "used", "unused");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _after = Lists.After(c);
        _sort = Explorer.ParseSort(c, VolumesTable.SortKeys, "name");
        if (Guid.TryParse(c.Query(TablePanel<VolumeLine>.Query), out var id)) _open = id;
        var result = await c.Run(read, new VolumeFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var stacks = _view.Lines.Select(l => l.Stack).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        _stack = Lists.Pick(c.Query("stack"), [.. stacks]);
        var lines = Explorer.Sorted([.. _view.Lines.Where(l => (_state.Length == 0 || (l.UsedBy.Count > 0) == (_state == "used")) && (_stack.Length == 0 || l.Stack == _stack))], _sort.Key, _sort.Descending, VolumesTable.Sorts);
        _count = lines.Count;
        (_shown, _next) = Lists.Cut(lines, _after, l => l.Volume.Name);
        var words = new Lists.Words(texts, c);
        _filters =
        [
            FilterItem.Select("f", "col.stand", [words.Plain("", "chip.all"), words.Counted("used", "store.in_use", _view.Lines.Count(l => l.UsedBy.Count > 0)), words.Counted("unused", "store.unused", _view.Lines.Count(l => l.UsedBy.Count == 0))], _state),
            FilterItem.Select("stack", "col.stack", [words.Plain("", "chip.all"), .. stacks.Select(n => new Choice(n, "", Text: (n == StackMath.Apps ? words["stack.apps"] : n) + " (" + _view.Lines.Count(l => l.Stack == n).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")"))], _stack),
        ];
    }

    private (string, string?)[] Words(string? after = null) => [("f", _state), ("stack", _stack), ("q", _query), ("after", after)];

    public override void Define(PageBody page)
    {
        page.Title("volumes.title").HeadUnseen().SearchInPage();
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, CatalogState.Ok)) page.Add(p);
        if (_view.Space is { Warn: true } space) page.Add(new Notice("warn", new Say("copies.warn", ("percent", space.UsedPercent.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        var here = Lists.Address("/volumes", _sort, Words(_after));
        var selection = _canWrite ? VolumesTable.Selection() : null;
        if (_canWrite) page.Add(RowKeys.Form(here));
        page.Add(VolumesTable.Build(_shown, _canWrite, here, _open, new EmptyState(Ic.Search, "volumes.none", "volumes.none.text"), Lists.Bar("volumes.search", "/volumes", _query, _filters, _sort),
            Lists.Foot(_count, _view.Lines.Count, _next is null ? null : Lists.Address("/volumes", _sort, Words(_next)), new EngineLine(_view.CountedAt)), new TableSort(_sort.Key, _sort.Descending, Lists.Address("/volumes", ("name", false), Words())), selection));
        if (_canWrite && _view.Space is { Configured: false }) page.Add(new Muted("copies.no_dir"));
        // the pill has its key from the first picture, so nothing comes after the load (rule 30)
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = Signs.CleanUp }) { Pill = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
    }
}
