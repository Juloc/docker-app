namespace DockerApp.Machine;

/// <summary>Whether the machine has a catalog file, and whether it could be read (DESIGN section 3: the machine's own copy; in D1 a local file).</summary>
public enum CatalogState { Missing, Ok, Refused }

/// <summary>What the catalog says about a running container, by its image fingerprint: it is the newest version, a newer one is known, or the fingerprint is not in the catalog at all.</summary>
public enum CatalogKind { None, Current, Newer, Unknown }

public sealed record CatalogHint(CatalogKind Kind, string? AppId, string? Current, string? Latest, DateTimeOffset? MayRunFrom, bool AllowedNow)
{
    public static readonly CatalogHint None = new(CatalogKind.None, null, null, null, null, false);
}

/// <summary>One container as the app shows it: fixed fields only (never the environment, the mounts or the command).</summary>
public sealed record ContainerRow(
    string Id, string Name, string? Stack, string? Service, string? App, string? Image, string State, bool Running, string Health, int ExitCode, bool OomKilled, int Restarts,
    DateTimeOffset? StartedAt, IReadOnlyList<string> Fingerprints, string? Version, CatalogHint Catalog, string? ImageId = null, IReadOnlyList<PortMap>? Ports = null, IReadOnlyList<string>? Volumes = null, string? Ip = null, long MemLimit = 0, bool Finished = false)
{
    /// <summary>
    /// Whether a container ran to its end as its stack asks (decision 247): it exited with 0, was not ended for memory, and another service of the stack waits for it to do just that (<c>service_completed_successfully</c> in that one's
    /// <c>com.docker.compose.depends_on</c>, given as <paramref name="dependsOn"/> of the stack's containers). Such a container is finished, not stopped: it counts neither as running nor in the total.
    /// </summary>
    public static bool IsFinished(string state, int exitCode, bool oomKilled, string? service, IEnumerable<string?> dependsOn) =>
        state == "exited" && exitCode == 0 && !oomKilled && service is not null
        && dependsOn.Any(one => one is not null && one.Split(',').Any(part => part.Split(':') is [var name, "service_completed_successfully", ..] && name == service));

    /// <summary>Nothing to look at: it runs and is not unhealthy, or it was stopped on purpose (exit code 0). A crash, an out-of-memory kill, a restart loop, a pause and an unhealthy check are to be looked at.</summary>
    public bool Fine => !OomKilled && Health != "unhealthy" && (State == "running" || State == "exited" && ExitCode == 0);
}

public sealed record StackView(string Name, IReadOnlyList<ContainerRow> Containers);

public sealed record EngineInfo(string? DockerVersion, string? DockerApi);

/// <summary>What the status strip says of the machine's stores: its name, the images (count and size) and the volumes with their sizes. Read slowly (Docker's disk count takes long), so it may be older than the rest.</summary>
public sealed record StorageView(string? Machine, int Images, long ImageBytes, IReadOnlyList<VolumeSummary> Volumes, IReadOnlyList<ImageFacts>? ImageList = null, DateTimeOffset? At = null, long ContainerBytes = 0, long CacheBytes = 0)
{
    public long VolumeBytes => Volumes.Where(v => v.Size > 0).Sum(v => v.Size);
}

/// <summary>
/// What the page shows. <see cref="Error"/> is a fixed code of the engine call (or "not_read") when the last look failed; the stacks are then the last good ones (with their own time, <see cref="At"/>),
/// or none yet.
/// </summary>
public sealed record MachineView(string? Error, DateTimeOffset? At, EngineInfo? Engine, IReadOnlyList<StackView> Stacks, CatalogState Catalog, StorageView? Storage = null)
{
    public static readonly MachineView NotRead = new("not_read", null, null, [], CatalogState.Missing);

    public int Count => Stacks.Sum(s => s.Containers.Count(c => !c.Finished));
    public int Healthy => Stacks.Sum(s => s.Containers.Count(c => c.Fine && !c.Finished));
    public int NeedLook => Count - Healthy;
    public int Newer => Stacks.Sum(s => s.Containers.Count(c => c.Catalog.Kind == CatalogKind.Newer));
}
