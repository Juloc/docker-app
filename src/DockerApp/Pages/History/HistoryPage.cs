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

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var stack = c.Query("stack") is { Length: > 0 and <= 63 } s ? s : null;
        var result = await c.Run(read, new HistoryIn(HistoryRules.ParseFilter(c.Query("f")), stack, c.Query("c")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("actlog.title").Sub("history.sub");
        if (_view.Stack is { } stack) page.Back("/stacks/" + stack);
        page.Add(new El(Tag.Section, new El(Tag.Div, HistoryBodies.FilterChips(_view.Filter, _view.Stack)).Class("dk-bar"), HistoryBodies.Body(_view, time.GetUtcNow(), _canWrite)).Class("panel").Class("table-panel"));
    }
}
