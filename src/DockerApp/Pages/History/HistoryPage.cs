using Base.Ui;

namespace DockerApp.History;

/// <summary>
/// The history: everything that was done on this machine and by whom (a person, an AI with its chat, the update window, Docker), the newest first, filtered by the chips in the address (all, actions, failures; so it works without script) and paged by
/// a cursor. A line whose copy is still kept offers "Undo". One service reads it.
/// </summary>
[Page("/history", "docker.read")]
public sealed class HistoryPage(ReadHistory read, TimeProvider time) : Page
{
    private HistoryPageView _view = new([], null, "all", null);
    private bool _canWrite;
    private Guid? _open;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var stack = c.Query("stack") is { Length: > 0 and <= 63 } s ? s : null;
        var result = await c.Run(read, new HistoryIn(HistoryRules.ParseFilter(c.Query("f")), stack, c.Query("c")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        if (Guid.TryParse(c.Query(TablePanel<HistoryLine>.Query), out var id)) _open = id;
    }

    public override void Define(PageBody page)
    {
        page.Title("actlog.title").Sub("history.sub");
        if (_view.Stack is { } stack) page.Back("/stacks/" + stack);
        var now = time.GetUtcNow();
        page.Add(HistoryBodies.Body(_view, now, _canWrite, HistoryBodies.FilterChips(_view.Filter, _view.Stack), panel: true, open: _open));
        if (_open is { } id && _view.Lines.FirstOrDefault(l => RowIds.Of("/history/" + l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) == id) is { } line) page.Add(HistoryBodies.Panel(line, now, _canWrite, HistoryBodies.Address(_view.Filter, _view.Stack)));
    }
}

/// <summary>The panel of a line of the history as the answer to a click on a row (script): one of the newest lines; an older one follows the row's own link, which writes the panel on the page.</summary>
[Part("/panels/history/{id}", "docker.read")]
public sealed class HistoryPanelPart(ReadHistory read, TimeProvider time) : Part
{
    private HistoryLine? _line;
    private bool _canWrite;

    public override string? TitleKey => "actlog.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new HistoryIn());
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (!Guid.TryParse(c.Route("id"), out var id) || result.Value.Lines.FirstOrDefault(l => RowIds.Of("/history/" + l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) == id) is not { } line) { c.Fail(Base.Core.Error.NotFound()); return; }
        _line = line;
    }

    public override IComponent Define() => HistoryBodies.Panel(_line!, time.GetUtcNow(), _canWrite, "/history");
}
