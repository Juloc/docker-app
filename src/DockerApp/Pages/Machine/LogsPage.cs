using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The live log of one container as a part of a page: the same box on the container's page and on <see cref="LogsPage"/>.</summary>
public static class LogBodies
{
    /// <summary>The box of a container's log: the live log with its download, or the words of why Docker gave none. <paramref name="trusted"/> (the person may write) picks the stream that carries the logs of protected containers too.</summary>
    public static IComponent Box(string name, LogsView logs, bool trusted)
    {
        if (logs.Error is { } error) return new Notice("warn", new T(Display.ErrorKey(error)));
        // the base's LiveLog (decision 447): the first lines in the base's LogLine (level, text, the clock of the line as Docker wrote it)
        var lines = logs.Lines.Select(l => new Base.Ui.LogLine(LogEvents.Level(l), l.Text, MachineBodies.Clock(l.Time))).ToList();
        var live = new LiveLog("livelog.label", lines) { Stream = logs.Live ? LiveNames.LogsStream(name, trusted) : null, DownloadHref = LogDoors.DownloadHref(name) };
        return new El(Tag.Section, live).Class("panel").Class("table-panel");
    }
}

/// <summary>
/// The logs (owner's decision 10 of 9 Dec 2026): one place in the menu for the live log of any container, like Dockhand. A chooser (a plain form that sends <c>?c=</c>, so it works without script; the script sends it on a change) and the
/// live log of that container, with the terminal one link beside. Without <c>?c=</c> the first container that needs a look, else the first one that runs. One service reads the list, one the log (the same as the container's page).
/// </summary>
[Page("/logs", "docker.read", MaxBody = 4096)]
public sealed class LogsPage(ReadContainers list, ReadLogs readLogs) : Page
{
    private ContainersView _view = ContainersView.NotRead;
    private ContainerLine? _chosen;
    private LogsView _logs = LogsView.None;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(list, new ContainerFilter(null, null));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var lines = _view.Lines.OrderBy(l => l.Row.Name, StringComparer.Ordinal).ToList();
        var asked = c.Query("c");
        _chosen = asked is { Length: > 0 and <= 100 }
            ? lines.FirstOrDefault(l => l.Row.Name == asked)
            : lines.FirstOrDefault(l => !l.Row.Fine && l.Row.Running) ?? lines.FirstOrDefault(l => l.Row.Running) ?? lines.FirstOrDefault();
        if (asked is { Length: > 0 } && _chosen is null) { c.Fail(Base.Core.Error.NotFound()); return; }
        _view = _view with { Lines = lines };
        if (_chosen is null) return;
        var logs = await c.Run(readLogs, new LogsIn(_chosen.Row.Name, _canWrite));
        if (logs.Ok) _logs = logs.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("logs.title").Sub("logs.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, _view.Catalog)) page.Add(p);
        if (_chosen is null) { page.Add(new EmptyState(Ic.Search, "logs.none", "logs.none.text")); return; }
        var name = _chosen.Row.Name;
        var pick = new El(Tag.Select, [.. _view.Lines.Select(l => (IComponent)(l.Row.Name == name
            ? new El(Tag.Option, new Text(l.Row.Name)).Set(Attr.Value, l.Row.Name).Set(Attr.Selected, "selected")
            : new El(Tag.Option, new Text(l.Row.Name)).Set(Attr.Value, l.Row.Name)))]).Class("input").Set(Attr.NameOf, "c").Set(Attr.Id, "logs-pick").Set(Attr.Data("logs-pick"), "1");
        var go = new El(Tag.Button, new T("logs.show")).Class("btn").Class("sm").Class("quiet").Set(Attr.Type, "submit");
        var chooser = new El(Tag.Form, new El(Tag.Label, new T("logs.choose")).Set(Attr.For, "logs-pick").Class("sr-only"), pick, go)
            .Set(Attr.Method, "get").Set(Attr.Action, "/logs").Class("dk-logs-pick");
        var links = new List<IComponent> { new LinkButton("/containers/" + name, "logs.open", ButtonKind.Quiet) { IconName = "list" } };
        // the terminal beside the log (owner's decision): for a person who may write, on a container that runs and may be acted on
        if (_canWrite && _chosen.CanAct && _chosen.Row.Running) links.Add(new LinkButton("/containers/" + name + "/terminal", "container.tab_terminal", ButtonKind.Quiet) { IconName = "monitor" });
        page.Add(new El(Tag.Div, chooser, new El(Tag.Div, [.. links]).Class("dk-logs-links")).Class("dk-logs-head"));
        page.Add(LogBodies.Box(name, _logs, _canWrite));
    }
}
