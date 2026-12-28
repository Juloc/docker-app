using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The live log of one container as a part of a page: the same box on the container's page and on <see cref="LogsPage"/>.</summary>
public static class LogBodies
{
    /// <summary>The box of a container's log: the live log with its download, or the words of why Docker gave none. <paramref name="trusted"/> (the person may write) picks the stream that carries the logs of protected containers too.</summary>
    public static IComponent Box(string name, LogsView logs, bool trusted, IComponent? lead = null)
    {
        if (logs.Error is { } error) return new Notice("warn", new T(Display.ErrorKey(error)));
        // the base's LiveLog (decision 447): the first lines in the base's LogLine (level, text, the clock of the line as Docker wrote it)
        return new ZonedLog(logs, logs.Live ? LiveNames.LogsStream(name, trusted) : null, LogDoors.DownloadHref(name), lead);
    }

    /// <summary>The merged lines of several containers (decision 90): the base's log box without a stream (the lines carry their container's name) and without a download.</summary>
    public static IComponent Merged(LogsView logs, IComponent? lead = null)
    {
        if (logs.Error is { } error) return new Notice("warn", new T(Display.ErrorKey(error)));
        return new ZonedLog(logs, null, null, lead);
    }
}

/// <summary>The base's LiveLog with the first lines' clock in the person's zone, as the live lines are (base decision 448): the zone is known only while writing.</summary>
internal sealed class ZonedLog(LogsView logs, string? stream, string? download, IComponent? lead) : IComponent
{
    public void Write(ref Html h)
    {
        var zone = h.Context.Zone;
        var lines = logs.Lines.Select(l => new Base.Ui.LogLine(LogEvents.Level(l), l.Text, ClockIn(l.Time, zone))).ToList();
        new LiveLog("livelog.label", lines) { Stream = stream, DownloadHref = download, Lead = lead }.Write(ref h);
    }

    private static string ClockIn(string stamp, TimeZoneInfo zone)
    {
        if (!DateTimeOffset.TryParse(stamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) return MachineBodies.Clock(stamp);
        return TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);   // with seconds, as the live lines (base decision 448)
    }
}

/// <summary>
/// The logs (owner's decision 10 of 9 Dec 2026): one place in the menu for the live log of any container. One bar, the log's own: base's pick of several containers (searchable, the chosen names shown; choosing loads the page,
/// <c>?c=a&amp;c=b</c>, so it works without script), and the log's own search, times, pause and download. One container: its live log, with "Terminal" as the one key of the pill where the stacks offer it. Several (decision 90, up to
/// <see cref="LogMerge.MaxContainers"/>): their last lines merged by time, each line with its container's name in front, not followed live. Without <c>?c=</c> the first container that needs a look, else the first one that runs.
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

    public override void Define(PageBody page)
    {
        page.Title("logs.title").HeadUnseen();
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Lines.Count > 0, _view.Catalog)) page.Add(p);
        if (_chosen.Count == 0) { page.Add(new EmptyState(Ic.Search, "logs.none", "logs.none.text")); return; }
        var chosen = _chosen.Select(l => l.Row.Name).ToHashSet(StringComparer.Ordinal);
        // the pick stands in the log's own bar (base decision 1124); where Docker gave no log there is no such bar, so it stands alone
        var pick = new FilterBar("logs.choose", "/logs", [FilterItem.Multi("c", "col.containers", [.. _view.Lines.Select(l => new CheckRow(l.Row.Name, null, chosen.Contains(l.Row.Name), l.Row.Name))])]) { HasSearch = false };
        if (_logs.Error is not null) page.Add(pick);
        if (_chosen.Count > 1) { page.Add(LogBodies.Merged(_logs, pick)); return; }
        var one = _chosen[0];
        var name = one.Row.Name;
        page.Add(LogBodies.Box(name, _logs, _canWrite, pick));
        // the terminal of the one container whose log is shown: where the stacks offer it (the one rule, MUI-3)
        if (heads.Of(one.Stack, null, null) is { } stack && stack.Kids?.FirstOrDefault(k => k.Row.Name == name) is { } kid && StackRules.KidActions(stack, kid, _canWrite).Any(a => a.Act == RowAct.Terminal))
            page.Add(new ActionBar(null, null, new LinkButton("/containers/" + name + "/terminal", "container.tab_terminal", ButtonKind.Quiet) { IconName = Signs.Terminal }) { Pill = true });
    }
}
