using System.Globalization;

namespace DockerApp.Machine;

/// <summary>
/// Turns what Docker said into what the page shows. Pure: no file, no socket, no clock of its own. the engine client has already cut every field to a pattern; here the containers become rows, the rows become stacks
/// and the catalog's hint is added.
/// </summary>
public static class MachineBuild
{
    public static MachineView Build(IReadOnlyList<ContainerFacts> containers, EngineVersion? version, CatalogData catalog, DateTimeOffset now)
    {
        var waits = containers.Where(c => c.Stack is not null && c.DependsOn is not null).ToLookup(c => c.Stack!, c => c.DependsOn);
        var rows = containers.Select(c => new ContainerRow(c.Id, c.Name, c.Stack, c.Service, c.App, c.Image, c.State, c.Running,
            // the engine keeps the last health word of a container it stopped: health counts only while a container runs (decision 250)
            c.Running ? c.Health : "none", c.ExitCode, c.OomKilled, c.Restarts, Time(c.StartedAt),
            c.Fingerprints, c.Version, Hint(catalog, c.Fingerprints, now), c.ImageId, c.Ports, c.VolumeNames, c.Ip, c.MemLimit,
            c.Stack is not null && ContainerRow.IsFinished(c.State, c.ExitCode, c.OomKilled, c.Service, waits[c.Stack]))).ToList();
        // a stack by its Compose project; what the family made itself (no project) stands under its app's id
        var stacks = rows.GroupBy(r => r.Stack ?? "apps").OrderBy(g => g.Key == "apps" ? 1 : 0).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new StackView(g.Key, [.. g.OrderBy(r => r.Service ?? r.Name, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal)])).ToList();
        return new MachineView(null, now, version is null ? null : new EngineInfo(version.Version, version.ApiVersion), stacks, catalog.State);
    }

    /// <summary>What the catalog says about a container, by the fingerprints of its image: found (and newest, or a newer one is known) or not found. Without a catalog there is no hint at all.</summary>
    public static CatalogHint Hint(CatalogData catalog, IReadOnlyList<string> fingerprints, DateTimeOffset now)
    {
        if (catalog.State != CatalogState.Ok) return CatalogHint.None;
        var mine = catalog.Versions.FirstOrDefault(v => fingerprints.Contains(v.Fingerprint));
        if (mine is null) return new CatalogHint(CatalogKind.Unknown, null, null, null, null, false);
        if (catalog.Offered(mine.AppId, mine.Version, now) is not { } newest) return new CatalogHint(CatalogKind.Current, mine.AppId, mine.Version, mine.Version, null, false);
        return new CatalogHint(CatalogKind.Newer, mine.AppId, mine.Version, newest.Version, newest.MayRunFrom, CatalogData.MayRun(newest, now));
    }

    /// <summary>A time stamp of Docker's as a time; null for none or for Docker's zero time.</summary>
    public static DateTimeOffset? Time(string? stamp) =>
        stamp is not null && DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at.Year > 1 ? at : null;
}
