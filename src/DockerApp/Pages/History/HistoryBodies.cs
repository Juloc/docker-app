using Base.Ui;
using DockerApp.Machine;

namespace DockerApp.History;

/// <summary>
/// The body of the history, made from the same page of lines by the page and by the tab of a stack: the dense table (the time first; on a phone the kit's two-line row with what was done on top), the filter chips and the link to the lines after these.
/// Every text is a key; names (a stack, a container, a person) are data and encoded. A copy that can still be used offers "Undo" as a link to the question page (no script needed).
/// </summary>
public static class HistoryBodies
{
    public static string Address(string? filter, string? stack, string? cursor = null)
    {
        var pairs = new List<string>();
        if (filter is "actions" or "errors") pairs.Add("f=" + filter);
        if (stack is not null) pairs.Add("stack=" + Uri.EscapeDataString(stack));
        if (cursor is not null) pairs.Add("c=" + Uri.EscapeDataString(cursor));
        return pairs.Count == 0 ? "/history" : "/history?" + string.Join('&', pairs);
    }

    public static IComponent FilterChips(string filter, string? stack) => new Chips("history.filter",
        new Chip(Address(null, stack), "chip.all", filter == "all"),
        new Chip(Address("actions", stack), "history.chip.actions", filter == "actions"),
        new Chip(Address("errors", stack), "history.chip.errors", filter == "errors"));

    private static (string Icon, string Key) Doer(HistoryLine l) => l.WhoKind switch
    {
        "ai" => ("bot", "history.who.ai"),
        "window" => ("clock", "history.who.window"),
        "docker" => ("cpu", "history.who.docker"),
        _ => ("user", "history.who.person"),
    };

    private static IComponent Who(HistoryLine l)
    {
        var (icon, key) = Doer(l);
        IComponent name = l.WhoKind switch
        {
            "ai" => new El(Tag.Span, new T(key), new Text(l.Chat is { Length: > 0 } chat ? ": " + chat : l.WhoId.Length > 0 ? ": " + l.WhoId : "")),
            "person" => new Text(l.WhoId),
            _ => new T(key),
        };
        return new El(Tag.Span, new Icon(icon), name).Class("dk-who");
    }

    private static IComponent What(HistoryLine l)
    {
        IComponent action = HistoryRules.HasText(l.Action) ? new T("history.action." + l.Action) : new El(Tag.Span, new Text(l.Action)).Class("mono");
        // an event of Docker that came again inside the repeat window is one line that counts (slice 7)
        if (l.Times > 1) action = new Sequence().Add(action).Add(new Text(" ×" + l.Times.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return l.Target is { Length: > 0 } target && target != l.Stack
            ? new Sequence().Add(action).Add(new Text(" ")).Add(new El(Tag.Span, new Text(target)).Class("mono"))
            : action;
    }

    private static IComponent Result(HistoryLine l, DateTimeOffset now) => HistoryRules.State(l.Result, l.At, now) switch
    {
        "danger" => StackTags.Of(new StackTag("danger", "history.result." + HistoryRules.Word(l.Result, l.At, now), "x-circle")),
        "warn" => StackTags.Of(new StackTag("warn", "history.result.running", "refresh")),
        _ => StackTags.Of(new StackTag("ok", "history.result.ok", "check-circle")),
    };

    private static IComponent Copy(HistoryLine l, bool canWrite)
    {
        if (l.Action is "terminal.open" or "terminal.close") return l.TerminalId is { } id && canWrite ? new LinkButton("/terminals/" + id.ToString("N"), "history.recording", ButtonKind.Tonal) { IconName = "play" } : new El(Tag.Span, new T("history.recording_gone")).Class("rm");
        if (l.CopyId is null) return new Text("–");
        if (l.CanUndo && canWrite) return new LinkButton("/copies/" + l.CopyId.Value.ToString("N") + "/restore", "history.undo", ButtonKind.Tonal) { IconName = "left" };
        return new El(Tag.Span, new T(l.UndoState switch { "done" => "history.copy.done", "expired" => "history.copy.expired", _ => l.CopyUsable ? "history.copy.kept" : "history.copy.gone" })).Class("rm");
    }

    public static IComponent Table(HistoryPageView v, DateTimeOffset now, bool canWrite)
    {
        DenseCol[] columns = [new("col.who"), new("col.what"), new("col.stack", PhoneHide: true), new("col.result"), new("col.copy")];
        return new DenseTable<HistoryLine>("history.label", "col.time", columns, v.Lines, l =>
        {
            var tag = Result(l, now);
            IComponent stack = l.Stack is { } s ? new El(Tag.A, new Text(s)).Set(Attr.Href, "/stacks/" + s) : new Text("–");
            return new DenseRow(null, new Moment(l.At), [Who(l), What(l), stack, tag, Copy(l, canWrite)], null, tag,
                new El(Tag.Span, new Moment(l.At), new Text(" · " + (l.Stack is { } st ? st + " · " : "")), l.WhoKind == "person" ? new Text(l.WhoId) : new T(Doer(l).Key)), What(l));
        }, actions: false);
    }

    /// <summary>The body: the filter chips, the table or the words that nothing is there, and the link to the next lines.</summary>
    public static IComponent Body(HistoryPageView v, DateTimeOffset now, bool canWrite, Func<string, string>? nextAddress = null)
    {
        var body = new Sequence();
        if (v.Lines.Count == 0) { body.Add(new EmptyState(Ic.Search, "history.none", v.Filter == "errors" ? "history.none.errors" : "history.none.text")); return body; }
        body.Add(Table(v, now, canWrite));
        body.Add(new Pager(v.Next is null ? null : nextAddress is null ? Address(v.Filter, v.Stack, v.Next) : nextAddress(v.Next)));
        return body;
    }
}
