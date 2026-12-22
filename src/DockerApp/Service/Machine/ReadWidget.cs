using Base.Core;
using Base.Service;
using DockerApp.Backup;
using DockerApp.Copies;
using DockerApp.Stacks;
using DockerApp.Updates;

namespace DockerApp.Machine;

/// <summary>A stack that does not run, with the tag that says what is wrong.</summary>
public sealed record StoppedStack(string Name, StackTag Tag);

/// <summary>What the widget shows. <see cref="Read"/>: the machine was looked at; <see cref="Updates"/> and <see cref="DiskPercent"/> are null until the first check.</summary>
public sealed record WidgetData(bool Read, int Running, int Total, IReadOnlyList<StoppedStack> Down, int? Updates, int? DiskPercent, DateTimeOffset? LastBackup);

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

    /// <summary>The numbers, pure. A stack runs when the stacks page tags it "running"; the worst of the others stands first.</summary>
    public static WidgetData Make(MachineView view, HostLoad? host, int? updates, IEnumerable<string> kept, DateTimeOffset? backup)
    {
        var read = view.At is not null;
        var shown = view.Stacks.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var all = read ? view.Stacks.Concat(kept.Where(n => !shown.Contains(n)).Select(n => new StackView(n, []))).ToList() : [];
        var tagged = all.Select(s => (s.Name, Tag: Attention.TagOf(s))).ToList();
        var down = tagged.Where(t => t.Tag.TextKey != "state.tag.running")
            .OrderBy(t => t.Tag.Kind switch { "danger" => 0, "warn" => 1, _ => 2 }).ThenBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new StoppedStack(t.Name, t.Tag)).ToList();
        var disk = host is { DiskTotal: > 0 } ? CopyRules.UsedPercent(host.DiskTotal, host.DiskFree) : (int?)null;
        return new WidgetData(read, tagged.Count - down.Count, tagged.Count, down, updates, disk, backup);
    }
}
