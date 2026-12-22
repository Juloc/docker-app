using Base.Core;
using Base.Service;
using DockerApp.Backup;
using DockerApp.Copies;
using DockerApp.Stacks;
using DockerApp.Updates;

namespace DockerApp.Machine;

/// <summary>A stack that is not in order, with the tag that says what is wrong.</summary>
public sealed record StoppedStack(string Name, StackTag Tag);

/// <summary>The load as the widget draws it: per cent now and one value a minute for the last ten.</summary>
public sealed record WidgetLoad(int? Cpu, IReadOnlyList<double> CpuLine, int? Mem, long MemUsed, long MemTotal, IReadOnlyList<double> MemLine, int? Disk, long DiskFree)
{
    public static readonly WidgetLoad None = new(null, [], null, 0, 0, [], null, 0);

    public static WidgetLoad Of(LoadView load)
    {
        if (load.Host is not { } host) return None;
        var used = load.Containers.Values.Sum(c => c.MemUsed);
        return new WidgetLoad((int)Math.Round(load.MachineCpu), load.CpuRecent ?? [], host.MemTotal > 0 ? (int)Math.Round(100.0 * used / host.MemTotal) : null, used, host.MemTotal, load.MemRecent ?? [],
            host.DiskTotal > 0 ? CopyRules.UsedPercent(host.DiskTotal, host.DiskFree) : null, host.DiskFree);
    }
}

/// <summary>What the widget shows. <see cref="Read"/>: the machine was looked at; <see cref="Off"/>: the stacks that are stopped, which is no fault; <see cref="Updates"/> is null until the first check, <see cref="Waiting"/> names the stacks that have one.</summary>
public sealed record WidgetData(bool Read, int Running, int Off, IReadOnlyList<StoppedStack> Down, int? Updates, IReadOnlyList<string> Waiting, WidgetLoad Load, DateTimeOffset? LastBackup);

/// <summary>
/// The widget "Docker" (decision 211): everything from what is already stored (the last look at the machine and the last ten minutes of load, the last check for updates, the app's tables of stacks and backup runs). No call to Docker or to the NAS.
/// </summary>
[NoTool("it only feeds the widget")]
public sealed class ReadWidget(MachineSnapshot machine, LoadSnapshot load, UpdateScanner scanner, StackStore stacks, BackupStore backups) : Service<None, WidgetData>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<WidgetData>> Run(Call<None> c)
    {
        var scan = scanner.Current;
        var kept = await stacks.ListAsync(c.Sql, c.Ct);
        var last = await backups.LastGoodAsync(c.Ct);
        return Make(machine.Current, WidgetLoad.Of(load.Current), scan.Made ? [.. scan.Candidates.Select(x => x.Stack)] : null, kept.Select(r => r.Name), last?.FinishedAt ?? last?.StartedAt);
    }

    /// <summary>
    /// The numbers, pure. Down is what the stacks page tags red or amber for a fault. A stack whose containers are stopped, or that is kept without any, is off and no fault. "Partly stopped" holds only containers that ended with 0
    /// (every other end has its own tag), such as an init container, so it counts as running. <paramref name="updates"/> holds the stack of every newer image (null: never checked).
    /// </summary>
    public static WidgetData Make(MachineView view, WidgetLoad load, IReadOnlyList<string>? updates, IEnumerable<string> kept, DateTimeOffset? backup)
    {
        var read = view.At is not null;
        var shown = view.Stacks.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var all = read ? view.Stacks.Concat(kept.Where(n => !shown.Contains(n)).Select(n => new StackView(n, []))).ToList() : [];
        var tagged = all.Select(s => (s.Name, Tag: Attention.TagOf(s))).ToList();
        var down = tagged.Where(t => t.Tag.Kind is "danger" or "warn" && t.Tag.TextKey != "state.tag.partly")
            .OrderBy(t => t.Tag.Kind == "danger" ? 0 : 1).ThenBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new StoppedStack(t.Name, t.Tag)).ToList();
        var off = tagged.Count(t => t.Tag.Kind == "off");
        return new WidgetData(read, tagged.Count - down.Count - off, off, down, updates?.Count, updates is null ? [] : [.. updates.Distinct(StringComparer.Ordinal)], load, backup);
    }
}
