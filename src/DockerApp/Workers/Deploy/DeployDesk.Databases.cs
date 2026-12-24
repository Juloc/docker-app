using Base.Core;
using DockerApp.Drift;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

/// <summary>A test hook (decision 221): with <see cref="Off"/> a roll-out goes over the wall against a move to another database major, as the app did before there was one. Nothing in the app sets it.</summary>
public sealed class MajorWall
{
    public bool Off { get; set; }
}

/// <summary>What the wall found before a roll-out: the service whose database would move to another major (null: none), and the services whose image is not to be fetched again.</summary>
internal sealed record DatabaseLook(string? Moved, IReadOnlySet<string> NotPulled);

public sealed partial class DeployDesk
{
    private static Error DatabaseMajor => Error.Conflict("database_major", "The roll-out would move a database to another major version, which cannot read the data. Nothing was changed.");

    /// <summary>
    /// The databases of a stack that are there now and keep data: from its containers (running or not) and, for a service without one, from the stored version and the volumes on the machine. <paramref name="current"/> is the version that runs (null: none);
    /// with <paramref name="before"/> the image each had before its last move to another major is read from the versions that ran.
    /// </summary>
    private async Task<List<DatabaseNow>> DatabasesNowAsync(string stack, IReadOnlyList<ContainerFacts> containers, StackRow? row, StackVersion? current, bool before, CancellationToken ct)
    {
        var model = current is null ? null : ComposeModel.Parse(current.Compose).Model;
        var services = containers.Select(c => c.Service).OfType<string>().Concat(model?.Services.Select(s => s.Name) ?? []).Distinct(StringComparer.Ordinal).ToList();
        var found = new List<DatabaseNow>();
        foreach (var service in services)
        {
            var mine = containers.Where(c => c.Service == service).ToList();
            var stored = model?.Services.FirstOrDefault(s => s.Name == service);
            var image = mine.Select(c => c.Image).FirstOrDefault(i => DatabaseImage.Of(i) is not null) ?? (DatabaseImage.Of(stored?.Image.Value) is null ? null : stored!.Image.Value);
            if (image is null) continue;
            var named = model?.Mounts(service).SelectMany(m => new[] { stack + "_" + m.Source, m.Source }).ToList() ?? [];
            var volumes = mine.SelectMany(c => c.VolumeNames ?? []).Concat(named).Distinct(StringComparer.Ordinal).ToList();
            var written = stored is not null && (!stored.Volumes.Editable || stored.Volumes.Value.Count > 0);
            bool data;
            if (mine.Count > 0) data = written || mine.Any(c => c.VolumeNames is { Count: > 0 });
            else
            {
                // nothing runs: a named volume that was taken away holds no data any more; a folder of the machine (or a mount the reader cannot follow) is taken to hold some
                data = written && named.Count == 0;
                foreach (var volume in named)
                {
                    var there = await docker.VolumeExistsAsync(volume, ct);
                    data |= !there.Ok || there.Value;
                }
            }
            if (!data) continue;
            var well = mine.Count > 0 && mine.All(c => GuardWatch.Fine(c) && c.Restarts <= 3);
            found.Add(new DatabaseNow(service, image, well, volumes));
        }
        if (!before || row is null || current is null || found.Count == 0) return found;
        List<StackVersion> ran;
        await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct)) ran = await stacks.RanAsync(tx, row.Id, ct);
        var older = ran.Where(v => v.Version < current.Version).OrderByDescending(v => v.Version).Select(v => ComposeModel.Parse(v.Compose).Model).ToList();
        return [.. found.Select(d => d with { ImageBefore = older.Select(m => m?.Services.FirstOrDefault(s => s.Name == d.Service)?.Image.Value).OfType<string>().FirstOrDefault(i => !DatabaseImage.Keeps(d.Image, i)) })];
    }

    /// <summary>
    /// The look at the wall (decision 221) for a roll-out of <paramref name="target"/> (its images) written as <paramref name="targetCompose"/>. A way back (<paramref name="forced"/>) always goes through; putting an <paramref name="earlier"/> version back goes through
    /// to the major before the last move while the database does not run well.
    /// </summary>
    private async Task<DatabaseLook> LookAtDatabasesAsync(string stack, IReadOnlyDictionary<string, string> target, string? targetCompose, IReadOnlyList<ContainerFacts> containers, StackRow? row, StackVersion? current, bool forced, bool earlier, CancellationToken ct)
    {
        var now = await DatabasesNowAsync(stack, containers, row, current, earlier && !forced, ct);
        var model = targetCompose is null ? null : ComposeModel.Parse(targetCompose).Model;
        var moved = forced || wall.Off ? null
            : DatabaseRules.Moved(now, target, s => model?.Mounts(s).SelectMany(m => new[] { stack + "_" + m.Source, m.Source }).ToList() ?? [], earlier);
        return new DatabaseLook(moved, wall.Off ? new HashSet<string>() : DatabaseRules.NotPulled(now, target));
    }

    private static Error NetworkLost => Error.Conflict("network_lost", "The file the app made by itself would take a running service off a network it shares with another one. Nothing was changed.");

    /// <summary>
    /// The wall around a rebuilt file (decision 231): whether rolling <paramref name="target"/> out would take a running service of the stack off a network it shares with another of its services. Only for a version the app rebuilt and no person has
    /// saved since: what a person wrote is theirs to roll out.
    /// </summary>
    public async Task<bool> CutsNetworkAsync(string stack, StackVersion target, IReadOnlyList<ContainerFacts> containers, CancellationToken ct)
    {
        if (!await drift.IsRebuiltAsync(stack, target, ct)) return false;
        var running = containers.Where(c => c.Running && c.Service is not null).GroupBy(c => c.Service!)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.SelectMany(c => c.Networks?.Keys ?? []).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        return await drift.FactsAsync(stack, target.Compose, target.Env, ct) is { } facts && DriftRules.CutsOff(running, facts);
    }
}
