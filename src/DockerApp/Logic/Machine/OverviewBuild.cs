using DockerApp.Stacks;

namespace DockerApp.Machine;

/// <summary>
/// Makes the rows of the stack tables, the status strip and the page of one stack from the last look at the machine, the last look at the load and the app's own table of stacks (pure: no socket, no clock, no database).
/// The kind of a stack is what the table says when the stack was taken over; else "family" for what the family made itself, "core" for the machine's protected ones, and "foreign" for the rest.
/// </summary>
public static class OverviewBuild
{
    public static readonly string[] Kinds = ["family", "foreign", "core"];

    /// <summary>The filter of the stack list: all, or one kind (anything else is all).</summary>
    public static string? ParseKind(string? text) => text is "family" or "foreign" or "core" ? text : null;

    public static StackLine Line(StackView stack, LoadView load, IReadOnlyList<StackRow> rows, IReadOnlySet<string> protectedNames)
    {
        var row = rows.FirstOrDefault(r => r.Name == stack.Name);
        var covered = stack.Name != StackMath.Apps && stack.Containers.Any(c => Protection.Covers(protectedNames, c.Name, stack.Name));
        var kind = row?.Kind ?? (stack.Name == StackMath.Apps ? "family" : covered ? "core" : "foreign");
        var sum = load.Sum(stack.Name, stack.Containers.Select(c => c.Name));
        var newer = stack.Containers.Select(c => c.Catalog).FirstOrDefault(c => c.Kind == CatalogKind.Newer)?.Latest;
        var kids = stack.Containers.Select(c => { var l = load.Containers.GetValueOrDefault(c.Name); return new StackKid(c, Attention.TagOf(c), l, l is null ? 0 : StackMath.CpuShare(l, load.Host), StackHints.OfContainer(c)); }).ToList();
        return new StackLine(stack.Name, kind, Attention.TagOf(stack), stack.Containers.Count(c => c.Running), stack.Containers.Count, StackMath.CpuShare(sum, load.Host), sum.MemUsed, newer, row?.Address, row is not null, covered, kids,
            StackHints.OfStack(stack, newer is not null, row is not null, covered));
    }

    public static IReadOnlyList<StackLine> Lines(MachineView view, LoadView load, IReadOnlyList<StackRow> rows, IReadOnlySet<string> protectedNames, string? kind = null, string? query = null)
    {
        var lines = view.Stacks.Select(s => Line(s, load, rows, protectedNames)).Where(l => kind is null || l.Kind == kind);
        if (!string.IsNullOrWhiteSpace(query)) lines = lines.Where(l => l.Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
        return [.. lines];
    }

    public static StripView Strip(MachineView view, LoadView load)
    {
        var all = view.Stacks.SelectMany(s => s.Containers).ToList();
        var host = load.Host;
        return new StripView(view.Storage?.Machine, view.Engine?.DockerVersion,
            host is null ? null : load.MachineCpu,
            host is null ? null : load.Containers.Values.Sum(c => c.MemUsed), host is { MemTotal: > 0 } ? host.MemTotal : null,
            host is { DiskTotal: > 0 } ? host.DiskTotal - host.DiskFree : null, host is { DiskTotal: > 0 } ? host.DiskTotal : null,
            all.Count(c => c.Running), all.Count, all.Count(c => c.Health == "unhealthy"),
            view.Storage?.Images, view.Storage?.ImageBytes, view.Storage?.Volumes.Count, view.Storage?.VolumeBytes);
    }

    public static OverviewView Overview(MachineView view, LoadView load, IReadOnlyList<StackRow> rows, IReadOnlySet<string> protectedNames, string? kind = null, string? query = null) =>
        new(view.Error ?? (view.At is null ? "not_read" : null), view.At, Strip(view, load), Lines(view, load, rows, protectedNames, kind, query), Attention.Of(view),
            load.History ?? new Dictionary<LoadSeries, SeriesView>(), view.Catalog, Events.NeedList.Empty);

    /// <summary>The volumes of a stack: Compose names them <c>project_name</c>. Docker's list has no label for it, so this goes by the name.</summary>
    public static IReadOnlyList<VolumeSummary> VolumesOf(string stack, StorageView? storage) =>
        storage is null || stack == StackMath.Apps ? [] : [.. storage.Volumes.Where(v => v.Name.StartsWith(stack + "_", StringComparison.Ordinal)).OrderBy(v => v.Name, StringComparer.Ordinal)];
}
