using Base.Data;
using DockerApp.Actions;
using DockerApp.Cleanup;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Cleanup;

/// <summary>
/// The clean-up (slice 3b, decision 70): Docker's disk count is taken, the preview is made with the pure rules of <see cref="CleanupPlan"/> (what a stack of the app's tables owns is told apart from what is loose), and what the groups chosen hold is removed
/// one thing at a time: an image or a container that became used or protected since the preview is skipped, not forced. Volumes are never touched here, whatever is asked. What was freed is what the layers shrank by (a second disk count; Docker shares
/// layers, so the sum of the images' sizes would be too much), what the removed containers had written and what the cache prune says. A failure to reach Docker ends the run; the rest of the chosen things stay as they are.
/// </summary>
public sealed class CleanupDesk(DockerAccess docker, MachineSnapshot machine, NpgsqlDataSource db, StackStore stacks, ILogger<CleanupDesk> log)
{
    /// <summary>The preview, from a fresh count. <paramref name="adopted"/> names the stacks the app keeps.</summary>
    private IReadOnlySet<string> UsedImages() => machine.Current.Stacks.SelectMany(st => st.Containers).Select(c => c.ImageId).OfType<string>().ToHashSet();

    public async Task<CleanupView> PreviewAsync(IReadOnlySet<string> adopted, CancellationToken ct)
    {
        var df = await docker.DiskUsageAsync(ct);
        if (!df.Ok) return CleanupView.NotRead with { Error = df.Code };
        return CleanupPlan.Preview(df.Value!, VisibleNames(), adopted, docker.Shielded(machine.Current), UsedImages());
    }

    private HashSet<string> VisibleNames() => [.. machine.Current.Stacks.SelectMany(s => s.Containers.Select(c => c.Name))];

    /// <summary>The names among <paramref name="candidates"/> that are rows of the table of stacks.</summary>
    private async Task<HashSet<string>> AdoptedAsync(IEnumerable<string?> candidates)
    {
        var found = new HashSet<string>();
        await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
        foreach (var name in candidates.OfType<string>().Distinct())
            if (await stacks.FindAsync(tx, name, CancellationToken.None) is not null) found.Add(name);
        await tx.CommitAsync(CancellationToken.None);
        return found;
    }

    /// <summary>Codes that only mean "this one is not to be removed now": the run goes on with the next.</summary>
    private static bool Skippable(string code) => code is "in_use" or "protected" or "not_found" or "container_running";

    public async Task<CleanupResult> RunAsync(IReadOnlyList<string> groups, Action<string, StepState, string> step, CancellationToken ct)
    {
        if (!CleanupPlan.ValidGroups(groups)) return new("bad_value", 0, 0, 0);
        var before = await docker.DiskUsageAsync(ct);
        if (!before.Ok) return new(before.Code, 0, 0, 0);
        NpgsqlException? dbError = null;
        HashSet<string> adopted;
        try { adopted = await AdoptedAsync(before.Value!.Containers.Select(c => c.Stack)); }
        catch (NpgsqlException e) { dbError = e; adopted = []; }
        // a database that cannot answer means "which stacks are kept" is not known: the containers of stacks are not removed then (fail closed)
        if (dbError is not null) { log.LogError(dbError, "The stacks of the app could not be read, so no container is removed by the clean-up"); groups = [.. groups.Where(g => g is not (CleanupPlan.Containers or CleanupPlan.Stacked))]; }
        var view = CleanupPlan.Preview(before.Value!, VisibleNames(), adopted, docker.Shielded(machine.Current), UsedImages());
        var (images, containers) = CleanupPlan.Selected(view, groups);
        long freedContainers = 0, freedCache = 0;
        int removed = 0, skipped = 0;
        var noop = new Action<ActionProgress>(_ => { });
        if (groups.Contains(CleanupPlan.Images))
        {
            step(ActionPlan.CleanupKeyImages, StepState.Run, CleanupPlan.Progress(0, images.Count));
            int done = 0, skippedImages = 0;
            foreach (var image in images)
            {
                var reply = await docker.RemoveImageAsync(image.Id, image.Tags ?? [], CleanupPlan.ShortId(image.Id), noop, ct);
                if (reply.Ok) removed++;
                else if (Skippable(reply.Code)) { skipped++; skippedImages++; }
                else { step(ActionPlan.CleanupKeyImages, StepState.Failed, CleanupPlan.Progress(done, images.Count)); return new(reply.Code, 0, removed, skipped); }
                step(ActionPlan.CleanupKeyImages, StepState.Run, CleanupPlan.Progress(++done, images.Count));
            }
            step(ActionPlan.CleanupKeyImages, StepState.Done, CleanupPlan.Progress(images.Count - skippedImages, images.Count));
        }
        if (groups.Contains(CleanupPlan.Containers) || groups.Contains(CleanupPlan.Stacked))
        {
            step(ActionPlan.CleanupKeyContainers, StepState.Run, CleanupPlan.Progress(0, containers.Count));
            int done = 0, skippedContainers = 0;
            foreach (var container in containers)
            {
                var reply = await docker.RemoveContainerAsync(container.Name, noop, ct);
                if (reply.Ok) { removed++; freedContainers += container.Size; }
                else if (Skippable(reply.Code)) { skipped++; skippedContainers++; }
                else { step(ActionPlan.CleanupKeyContainers, StepState.Failed, CleanupPlan.Progress(done, containers.Count)); return new(reply.Code, 0, removed, skipped); }
                step(ActionPlan.CleanupKeyContainers, StepState.Run, CleanupPlan.Progress(++done, containers.Count));
            }
            step(ActionPlan.CleanupKeyContainers, StepState.Done, CleanupPlan.Progress(containers.Count - skippedContainers, containers.Count));
        }
        if (groups.Contains(CleanupPlan.Cache))
        {
            step(ActionPlan.CleanupKeyCache, StepState.Run, "");
            var pruned = await docker.PruneBuildCacheAsync(ct);
            if (!pruned.Ok) { step(ActionPlan.CleanupKeyCache, StepState.Failed, ""); return new(pruned.Code, 0, removed, skipped); }
            freedCache = pruned.Value;
            step(ActionPlan.CleanupKeyCache, StepState.Done, "");
        }
        var after = await docker.DiskUsageAsync(ct);
        var layers = after.Ok ? Math.Max(0, before.Value!.LayersSize - after.Value!.LayersSize) : images.Sum(i => i.Size);
        machine.RecountStorage();
        return new("ok", layers + freedContainers + freedCache, removed, skipped);
    }
}
