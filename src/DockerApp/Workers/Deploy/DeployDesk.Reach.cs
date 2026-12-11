using Base.Core;
using DockerApp.Adopt;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

/// <summary>
/// The stacks without a take-over (decision 101): the list of every Compose project of the machine, merged with the stacks the app keeps, and how far the app reaches each (<see cref="StackReach"/>).
/// </summary>
public sealed partial class DeployDesk
{
    public const int MaxStacks = DockerAccess.MaxContainers;

    // ---- the list

    /// <summary>Every Compose project of the machine merged with the stacks the app keeps: name, kind, kept or not, state, how many run, the files it was started with and how far the app reaches it. At most <see cref="MaxStacks"/>.</summary>
    public async Task<Result<StackList>> ListAsync(IReadOnlyList<StackRow> rows, CancellationToken ct)
    {
        if (_limits.TryTake("list", ListsPerMinute, TimeSpan.FromMinutes(1)) is { } wait) return Error.TooMany(wait);
        var found = await docker.ProjectsAsync(ct);
        if (!found.Ok) return Error.Conflict("deploy_failed", "Docker cannot be asked now.");
        var withHealth = Health().Keys.ToHashSet();
        var view = machine.Current;
        var kept = rows.ToDictionary(r => r.Name, StringComparer.Ordinal);
        var live = found.Value!.ToDictionary(p => p.Name, StringComparer.Ordinal);
        var items = new List<StackSummary>();
        foreach (var name in kept.Keys.Concat(live.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(MaxStacks))
        {
            kept.TryGetValue(name, out var row);
            live.TryGetValue(name, out var project);
            var kind = row?.Kind ?? StackReach.KindOf(name, Protected, project?.FamilyLabel ?? false);
            var (running, total) = (project?.Containers.Count(c => c.Running) ?? 0, project?.Containers.Count ?? 0);
            var healthy = StackMath.Find(view, name)?.Containers.All(x => x.Fine) ?? false;
            items.Add(new StackSummary(name, kind, Protected.Contains(name) || kind == "core", withHealth.Contains(name), row?.CurrentVersion, total, healthy,
                row is not null, StackReach.StateOf(running, total), running, total, [.. (project?.ConfigFiles ?? []).Take(10).Select(f => Safe(f, 200))], ReachOf(row is not null, project)));
        }
        return new StackList(items);
    }

    /// <summary>How far the app reaches a project (<see cref="StackReach"/>); in place only when every file and the folder are also really there under their root.</summary>
    private string ReachOf(bool kept, FoundProject? project)
    {
        if (kept) return StackReach.Kept;
        if (project is null) return StackReach.EngineOnly;
        return StackReach.Of(false, import.Roots, project.ConfigFiles, project.WorkingDir) == StackReach.InPlace && project.ConfigFiles.Append(project.WorkingDir!).All(import.Reachable)
            ? StackReach.InPlace : StackReach.EngineOnly;
    }

    private static ComposeCli.InPlace Where(FoundProject p) => new([.. p.ConfigFiles.Select(f => ImportPaths.Clean(f)!)], ImportPaths.Clean(p.WorkingDir)!);
}
