using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The list of the stacks as the base's explorer table (decision 424): one bar with the search and the chips of the kinds (in the address, so it works without script), sortable headers, the row's actions in the one "⋯", a click on a row opens its panel
/// (<c>?panel=&lt;id&gt;</c>), the ticked rows are acted on from the pill, and the pill holds "Install an app" and "Add a foreign program". Drawn once with the page: the table is not a live region any more, because a redraw would lose a ticked row
/// and the typed search (the base has no live explorer table yet, noted in docs/DECISIONS.md).
/// </summary>
[Page("/stacks", "docker.read")]
public sealed class StacksPage(ReadOverview read) : Page
{
    private OverviewView _view = OverviewView.NotRead, _all = OverviewView.NotRead;
    private string? _kind, _query;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private Guid? _open;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _kind = OverviewBuild.ParseKind(c.Query("f"));
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, OverviewBodies.StackSortKeys, "name");
        // the chips count the stacks of the word searched, whatever the kind; so the list is the counted ones cut to the kind here, and one read serves both
        var result = await c.Run(read, new StackFilter(null, _query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _all = result.Value;
        var rows = _kind is null ? _all.Stacks : [.. _all.Stacks.Where(s => s.Kind == _kind)];
        _view = _all with { Stacks = Explorer.Sorted(rows, _sort.Key, _sort.Descending, OverviewBodies.StackSorts) };
        if (Guid.TryParse(c.Query(TablePanel<StackLine>.Query), out var id)) _open = id;
    }

    private string Here(bool withSort = true) => Explorer.Address("/stacks", ("f", _kind), ("q", _query), ("sort", withSort && _sort != ("name", false) ? _sort.Key : null), ("dir", withSort && _sort != ("name", false) ? (_sort.Descending ? "desc" : "asc") : null));

    public override void Define(PageBody page)
    {
        page.Title("stacks.title").Sub("stacks.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Stacks.Count > 0, _view.Catalog)) page.Add(p);
        List<(string, string)> keep = [];
        if (_kind is not null) keep.Add(("f", _kind));
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        var head = Explorer.Head("stacks.search", "/stacks", _query, "stacks.search", keep, OverviewBodies.KindChips(_all, _view.Stacks, _kind, _query));
        var empty = new EmptyState(Ic.Search, "stacks.none", "stacks.none.text");
        var selection = _canWrite ? OverviewBodies.StackSelection() : null;
        page.Add(OverviewBodies.StackExplorer(_view.Stacks, _canWrite, empty, _open, head, Explorer.Foot(_view.Stacks.Count, null, new EngineLine(_view.At, _view.Catalog)), new TableSort(_sort.Key, _sort.Descending, Here(false)), selection));
        if (_open is { } open && _view.Stacks.FirstOrDefault(s => RowIds.Of(ListPanels.StackPath(s.Name)) == open) is { } line) page.Add(ListPanels.Stack(line, _canWrite, Here()));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/install", "stacks.install", ButtonKind.Primary) { IconName = "download" }, new LinkButton("/foreign/add", "install.foreign", ButtonKind.Quiet) { IconName = "plus", IconOnly = true }) { Pill = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
    }
}
