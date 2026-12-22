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
        return new El(Tag.Section, new ZonedLog(logs, logs.Live ? LiveNames.LogsStream(name, trusted) : null, LogDoors.DownloadHref(name))).Class("panel").Class("table-panel");
    }

    /// <summary>The merged lines of several containers (decision 90): the base's log box without a stream (the lines carry their container's name) and without a download.</summary>
    public static IComponent Merged(LogsView logs)
    {
        if (logs.Error is { } error) return new Notice("warn", new T(Display.ErrorKey(error)));
        return new El(Tag.Section, new ZonedLog(logs, null, null)).Class("panel").Class("table-panel");
    }
}

/// <summary>The base's LiveLog with the first lines' clock in the person's zone, as the live lines are (base decision 448): the zone is known only while writing.</summary>
internal sealed class ZonedLog(LogsView logs, string? stream, string? download) : IComponent
{
    public void Write(ref Html h)
    {
        var zone = h.Context.Zone;
        var lines = logs.Lines.Select(l => new Base.Ui.LogLine(LogEvents.Level(l), l.Text, ClockIn(l.Time, zone))).ToList();
        new LiveLog("livelog.label", lines) { Stream = stream, DownloadHref = download }.Write(ref h);
    }

    private static string ClockIn(string stamp, TimeZoneInfo zone)
    {
        if (!DateTimeOffset.TryParse(stamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) return MachineBodies.Clock(stamp);
        return TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);   // with seconds, as the live lines (base decision 448)
    }
}

/// <summary>
/// The logs (owner's decision 10 of 9 Dec 2026): one place in the menu for the live log of any container, like Dockhand. A list of check boxes in a plain form that sends <c>?c=a&amp;c=b</c> (so it works without script). One container: its live
/// log, with the terminal one link beside, as before. Several (decision 90, up to <see cref="LogMerge.MaxContainers"/>): their last lines merged by time, each line with its container's name in front, not followed live. Without <c>?c=</c> the first
/// container that needs a look, else the first one that runs.
/// </summary>
[Page("/logs", "docker.read", MaxBody = 4096)]
public sealed class LogsPage(ReadContainers list, ReadLogs readLogs, ReadMergedLogsByPerson readMerged, StackHeads heads) : Page
{
    private ContainersView _view = ContainersView.NotRead;
    private List<ContainerLine> _chosen = [];
    private LogsView _logs = LogsView.None;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(list, new ContainerFilter(null, null));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var lines = _view.Lines.OrderBy(l => l.Row.Name, StringComparer.Ordinal).ToList();
        var asked = LogMerge.Names(c.Query("c"));
        if (asked.Count > 0)
        {
            _chosen = [.. asked.Select(n => lines.FirstOrDefault(l => l.Row.Name == n)).OfType<ContainerLine>()];
            if (_chosen.Count == 0) { c.Fail(Base.Core.Error.NotFound()); return; }
        }
        else if ((lines.FirstOrDefault(l => !l.Row.Fine && l.Row.Running) ?? lines.FirstOrDefault(l => l.Row.Running) ?? lines.FirstOrDefault()) is { } first) _chosen = [first];
        _view = _view with { Lines = lines };
        if (_chosen.Count == 0) return;
        var logs = _chosen.Count == 1
            ? await c.Run(readLogs, new LogsIn(_chosen[0].Row.Name, _canWrite))
            : await c.Run(readMerged, new MergedLogsIn([.. _chosen.Select(l => l.Row.Name)], _canWrite));
        if (logs.Ok) _logs = logs.Value;
    }

    private IComponent Chooser()
    {
        var on = _chosen.Select(l => l.Row.Name).ToHashSet(StringComparer.Ordinal);
        var boxes = _view.Lines.Select(l =>
        {
            var box = new El(Tag.Input).Set(Attr.Type, "checkbox").Set(Attr.NameOf, "c").Set(Attr.Value, l.Row.Name);
            if (on.Contains(l.Row.Name)) box.Flag(Attr.Checked);
            return (IComponent)new El(Tag.Label, box, new El(Tag.Span, new Text(l.Row.Name))).Class("check").Class("dk-logs-check");
        });
        var go = new El(Tag.Button, new T("logs.show")).Class("btn").Class("sm").Class("primary").Set(Attr.Type, "submit");
        return new El(Tag.Form,
            new El(Tag.Div, new El(Tag.Span, new T("logs.choose")).Class("sr-only"), new El(Tag.Div, [.. boxes]).Class("dk-logs-checks")).Class("dk-logs-set"),
            new El(Tag.Div, new Muted(new Say("logs.pick_hint", ("n", LogMerge.MaxContainers.ToString(System.Globalization.CultureInfo.InvariantCulture)))), go).Class("dk-logs-go"))
            .Set(Attr.Method, "get").Set(Attr.Action, "/logs").Class("dk-logs-pick");
    }

    public override void Define(PageBody page)
    {
        page.Title("logs.title").Sub("logs.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, _view.Catalog)) page.Add(p);
        if (_chosen.Count == 0) { page.Add(new EmptyState(Ic.Search, "logs.none", "logs.none.text")); return; }
        var links = new List<IComponent>();
        if (_chosen.Count == 1)
        {
            var one = _chosen[0];
            var name = one.Row.Name;
            links.Add(new LinkButton("/containers/" + name, "logs.open", ButtonKind.Quiet) { IconName = "list" });
            // the terminal beside the log (owner's decision): where the stacks list offers it (the one rule, MUI-3)
            if (heads.Of(one.Stack, null, null) is { } stack && stack.Kids?.FirstOrDefault(k => k.Row.Name == name) is { } kid && StackRules.KidActions(stack, kid, _canWrite).Any(a => a.Act == RowAct.Terminal)) links.Add(new LinkButton("/containers/" + name + "/terminal", "container.tab_terminal", ButtonKind.Quiet) { IconName = "monitor" });
        }
        page.Add(new El(Tag.Div, Chooser(), new El(Tag.Div, [.. links]).Class("dk-logs-links")).Class("dk-logs-head"));
        if (_chosen.Count == 1) { page.Add(LogBodies.Box(_chosen[0].Row.Name, _logs, _canWrite)); return; }
        page.Add(new Muted("logs.merged_note"));
        page.Add(LogBodies.Merged(_logs));
    }
}
