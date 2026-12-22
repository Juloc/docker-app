using Base.Core;
using Base.Service;
using DockerApp.Backup;
using DockerApp.Copies;
using DockerApp.Stacks;
using DockerApp.Updates;

namespace DockerApp.Machine;

/// <summary>A stack that is not in order, with the tag that says what is wrong.</summary>
public sealed record StoppedStack(string Name, StackTag Tag);

/// <summary>What the widget shows. <see cref="Read"/>: the machine was looked at; <see cref="Off"/>: the stacks that are stopped, which is no fault; <see cref="Updates"/> and <see cref="DiskPercent"/> are null until the first check.</summary>
public sealed record WidgetData(bool Read, int Running, int Off, IReadOnlyList<StoppedStack> Down, int? Updates, int? DiskPercent, DateTimeOffset? LastBackup);

/// <summary>
/// The widget "Docker" (decision 207): everything from what is already stored (the last look at the machine and at the load, the last check for updates, the app's tables of stacks and backup runs). No call to Docker or to the NAS.
/// </summary>
[NoTool("it only feeds the widget")]
public sealed class ReadWidget(MachineSnapshot machine, LoadSnapshot load, UpdateScanner scanner, StackStore stacks, BackupStore backups) : Service<None, WidgetData>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<WidgetData>> Run(Call<None> c)
    {
        var view = machine.Current;
        var host = load.Current.Host;
        var scan = scanner.Current;
        var kept = await stacks.ListAsync(c.Sql, c.Ct);
        var last = await backups.LastGoodAsync(c.Ct);
        return Make(view, host, scan.Made ? scan.Candidates.Count : null, kept.Select(r => r.Name), last?.FinishedAt ?? last?.StartedAt);
    }

    /// <summary>
    /// The numbers, pure. Down is what the stacks page tags red or amber for a fault. A stack whose containers are stopped, or that is kept without any, is off and no fault. "Partly stopped" holds only containers that ended with 0
    /// (every other end has its own tag), such as an init container, so it counts as running.
    /// </summary>
    public static WidgetData Make(MachineView view, HostLoad? host, int? updates, IEnumerable<string> kept, DateTimeOffset? backup)
    {
        var read = view.At is not null;
        var shown = view.Stacks.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var all = read ? view.Stacks.Concat(kept.Where(n => !shown.Contains(n)).Select(n => new StackView(n, []))).ToList() : [];
        var tagged = all.Select(s => (s.Name, Tag: Attention.TagOf(s))).ToList();
        var down = tagged.Where(t => t.Tag.Kind is "danger" or "warn" && t.Tag.TextKey != "state.tag.partly")
            .OrderBy(t => t.Tag.Kind == "danger" ? 0 : 1).ThenBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new StoppedStack(t.Name, t.Tag)).ToList();
        var off = tagged.Count(t => t.Tag.Kind == "off");
        var disk = host is { DiskTotal: > 0 } ? CopyRules.UsedPercent(host.DiskTotal, host.DiskFree) : (int?)null;
        return new WidgetData(read, tagged.Count - down.Count - off, off, down, updates, disk, backup);
    }
}
