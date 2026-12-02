namespace DockerApp.Machine;

/// <summary>Whether the machine has a catalog file, and whether it could be read (DESIGN section 3: the machine's own copy; in D1 a local file).</summary>
public enum CatalogState { Missing, Ok, Refused }

/// <summary>What the catalog says about a running container, by its image fingerprint: it is the newest version, a newer one is known, or the fingerprint is not in the catalog at all.</summary>
public enum CatalogKind { None, Current, Newer, Unknown }

public sealed record CatalogHint(CatalogKind Kind, string? AppId, string? Current, string? Latest, DateTimeOffset? MayRunFrom, bool AllowedNow)
{
    public static readonly CatalogHint None = new(CatalogKind.None, null, null, null, null, false);
}

/// <summary>One container as the filter shows it: fixed fields only (never the environment, the mounts or the command).</summary>
public sealed record ContainerRow(
    string Id, string Name, string? Stack, string? Service, string? App, string? Image, string State, bool Running, string Health, int ExitCode, bool OomKilled, int Restarts,
    DateTimeOffset? StartedAt, IReadOnlyList<string> Fingerprints, string? Version, CatalogHint Catalog)
{
    /// <summary>Healthy, or has no health check and runs: nothing to look at.</summary>
    public bool Fine => Running && Health is "healthy" or "none" && !OomKilled;
}

public sealed record StackView(string Name, IReadOnlyList<ContainerRow> Containers);

public sealed record EngineInfo(string? DockerVersion, string? DockerApi, string FilterVersion);

/// <summary>
/// What the page shows. <see cref="Error"/> is a fixed code of the filter (or "unreachable", "not_read") when the last look failed; the stacks are then the last good ones (with their own time, <see cref="At"/>),
/// or none yet.
/// </summary>
public sealed record MachineView(string? Error, DateTimeOffset? At, EngineInfo? Engine, IReadOnlyList<StackView> Stacks, CatalogState Catalog)
{
    public static readonly MachineView NotRead = new("not_read", null, null, [], CatalogState.Missing);

    public int Count => Stacks.Sum(s => s.Containers.Count);
    public int Healthy => Stacks.Sum(s => s.Containers.Count(c => c.Fine));
    public int NeedLook => Count - Healthy;
    public int Newer => Stacks.Sum(s => s.Containers.Count(c => c.Catalog.Kind == CatalogKind.Newer));
}
