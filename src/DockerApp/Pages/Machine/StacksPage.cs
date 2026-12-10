using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The list of the stacks as the base's explorer table (decision 424): one bar with the search and the chips of the kinds (in the address, so it works without script), sortable headers, the row's actions in the one "⋯", a click on a row opens its panel
/// (<c>?panel=&lt;id&gt;</c>), the ticked rows are acted on from the pill, and the pill holds "Install an app" and "Add a foreign program". Live by VALUES only (decision 85): the cells that change are
/// asked again as one small part and set in place, so no redraw loses a tick, the typed search or the open stacks.
/// </summary>
[Page("/stacks", "docker.read")]
public sealed class StacksPage(ReadOverview read) : Page
{
    private OverviewView _view = OverviewView.NotRead, _all = OverviewView.NotRead;
    private string? _show, _query, _host;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private Guid? _panel;
    private IReadOnlySet<string> _open = new HashSet<string>();

    /// <summary>The chips of the list: all, running, stopped and the ones with a note. Anything else in the address is all.</summary>
    public static string? ParseShow(string? text) => text is "running" or "stopped" or "hints" ? text : null;

    /// <summary>The names in <c>?open=a,b</c>: the stacks that are folded open (at most 50).</summary>
    public static IReadOnlySet<string> ParseOpen(string? text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(50).ToHashSet(StringComparer.Ordinal);

    public static bool Matches(StackLine l, string? show) => show switch { "running" => l.Running > 0, "stopped" => l.Running == 0, "hints" => l.Hint is not null, _ => true };

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _show = ParseShow(c.Query("f"));
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, StacksTable.SortKeys, "name");
        _open = ParseOpen(c.Query("open"));
        _host = Uri.TryCreate(c.Origin, UriKind.Absolute, out var origin) ? origin.Host : null;
        // the chips count the stacks of the word searched, whatever the chip; so the list is the counted ones cut to the chip here, and one read serves both
        var result = await c.Run(read, new StackFilter(null, _query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _all = result.Value;
        var rows = _show is null ? _all.Stacks : [.. _all.Stacks.Where(s => Matches(s, _show))];
        _view = _all with { Stacks = rows };
        if (Guid.TryParse(c.Query(TablePanel<StackEntry>.Query), out var id)) _panel = id;
    }

    private string Here(bool withSort = true, string? open = null) => Explorer.Address("/stacks", ("f", _show), ("q", _query), ("open", open ?? (_open.Count > 0 ? string.Join(',', _open.Order(StringComparer.Ordinal)) : null)),
        ("sort", withSort && _sort != ("name", false) ? _sort.Key : null), ("dir", withSort && _sort != ("name", false) ? (_sort.Descending ? "desc" : "asc") : null));

    private string FoldHref(string name)
    {
        var next = _open.Contains(name) ? _open.Where(o => o != name) : _open.Append(name);
        return Here(true, string.Join(',', next.Order(StringComparer.Ordinal)) is { Length: > 0 } list ? list : "");
    }

    public override void Define(PageBody page)
    {
        page.Title("stacks.title").Sub("stacks.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Stacks.Count > 0, _view.Catalog)) page.Add(p);
        List<(string, string)> keep = [];
        if (_show is not null) keep.Add(("f", _show));
        if (_open.Count > 0) keep.Add(("open", string.Join(',', _open.Order(StringComparer.Ordinal))));
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        var head = Explorer.Head("stacks.search", "/stacks", _query, "stacks.search", keep, ShowChips(), _canWrite ? new El(Tag.Div, ButtonList()).Class("cluster").Class("stk-buttons") : null);
        var empty = new EmptyState(Ic.Search, "stacks.none", "stacks.none.text");
        var rows = Explorer.Sorted([.. _view.Stacks.Select(s => new StackEntry(s))], _sort.Key, _sort.Descending, StacksTable.Sorts);
        page.Add(StacksTable.Build(rows, _canWrite, empty, _open, FoldHref, _host ?? "localhost", _panel, head, Explorer.Foot(_view.Stacks.Count, null, new EngineLine(_view.At, _view.Catalog)), new TableSort(_sort.Key, _sort.Descending, Here(false)), Here()));
        page.Add(new LiveNotice(Explorer.Address(StacksLivePart.Address, ("f", _show), ("q", _query), ("open", _open.Count > 0 ? string.Join(',', _open.Order(StringComparer.Ordinal)) : null)), LiveNames.RegionStacksList, Here()));
        if (_canWrite) page.Add(new ActionBar(null, null, ButtonList()));
        if (_panel is { } open && _view.Stacks.FirstOrDefault(s => RowIds.Of(ListPanels.StackPath(s.Name)) == open) is { } line) page.Add(ListPanels.Stack(line, _canWrite, Here()));
    }

    private IComponent ShowChips()
    {
        string Href(string? f) => Explorer.Address("/stacks", ("f", f), ("q", _query), ("open", _open.Count > 0 ? string.Join(',', _open.Order(StringComparer.Ordinal)) : null));
        var s = _all.Stacks;
        return new FilterChips("stacks.filter",
            new CountChip(Href(null), "chip.all", s.Count, _show is null),
            new CountChip(Href("running"), "chip.running", s.Count(l => Matches(l, "running")), _show == "running"),
            new CountChip(Href("stopped"), "chip.stopped", s.Count(l => Matches(l, "stopped")), _show == "stopped"),
            new CountChip(Href("hints"), "chip.hints", s.Count(l => Matches(l, "hints")), _show == "hints"));
    }

    /// <summary>The buttons of the page: only pages that exist (install, the updates, the clean-up). On a wide screen they stand at the right of the bar; on a phone the page's bar hands them to the pill (the first primary one is its "+").</summary>
    private static IComponent[] ButtonList() =>
    [
        new LinkButton("/install", "stacks.install", ButtonKind.Primary) { IconName = "download" },
        new LinkButton("/updates", "stacks.updates_check", ButtonKind.Quiet) { IconName = Ic.Refresh },
        new LinkButton("/updates/run", "stacks.updates_all", ButtonKind.Quiet) { IconName = "up" },
        new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = "trash" },
    ];
}
