namespace DockerApp.Machine;

/// <summary>The filter of the container list: a state (<c>running</c>, <c>stopped</c>, <c>look</c>; anything else is all) and a word in the name, the stack or the image. Both come from the address, so the page works without script.</summary>
public sealed record ContainerFilter(string? State = null, string? Query = null);

/// <summary>One container as a row of the list: the row, the stack it is in, its tag, its load, and whether the buttons of a row may be shown for it (not for the core's, the app's own or the family's loose containers), and whether the app keeps its stack (only then the stack can be edited).</summary>
public sealed record ContainerLine(ContainerRow Row, string Stack, StackTag Tag, ContainerLoad? Load, bool CanAct, bool Adopted = false);

/// <summary>How many containers each chip holds (for the word searched, whatever the state).</summary>
public sealed record ContainerCounts(int All, int Running, int Stopped, int Look);

/// <summary>What the list of the containers shows.</summary>
public sealed record ContainersView(string? Error, DateTimeOffset? At, IReadOnlyList<ContainerLine> Lines, ContainerCounts Counts, HostLoad? Host, CatalogState Catalog)
{
    public static readonly ContainersView NotRead = new("not_read", null, [], new ContainerCounts(0, 0, 0, 0), null, CatalogState.Missing);
}

/// <summary>Which container and which tab of its page (<c>overview</c>, <c>logs</c>, <c>settings</c>, <c>load</c>), the word to look for in the log, and whether the person may read the logs of protected containers.</summary>
public sealed record ContainerIn(string Name, string Tab, string? Query, bool Trusted)
{
    public static readonly string[] Tabs = ["overview", "logs", "settings", "load"];

    public static string ParseTab(string? text) => text is not null && Tabs.Contains(text) ? text : "overview";
}

/// <summary>
/// The page of one container: its row, its stack, its load, the volumes it uses with their sizes and, by tab, its settings (the names of its environment only) and its log. <see cref="DetailsError"/> is a fixed code when Docker could not
/// give the settings; the page then says so and still shows the rest.
/// </summary>
public sealed record ContainerPageView(string? Error, ContainerRow Row, string Stack, bool CanAct, StackTag Tag, ContainerLoad? Load, HostLoad? Host, string? LoadError, ContainerDetails? Details, string? DetailsError,
    IReadOnlyList<VolumeSummary> Volumes, LogsView? Logs);

/// <summary>A container that uses an image or a volume: its name and its stack.</summary>
public sealed record UserOf(string Container, string Stack);

public sealed record ImageFilter(string? Query = null);

/// <summary>One image as a row: the image, who uses it, and whether it has no name at all (dangling: a tag moved to a newer image, or a build that was not named).</summary>
public sealed record ImageLine(ImageFacts Image, IReadOnlyList<UserOf> UsedBy, bool Dangling);

/// <summary>What the list of the images shows. The images are counted every five minutes (<see cref="CountedAt"/>).</summary>
public sealed record ImagesView(string? Error, DateTimeOffset? CountedAt, IReadOnlyList<ImageLine> Lines, int Total, long TotalBytes, int Dangling)
{
    public static readonly ImagesView NotRead = new("not_read", null, [], 0, 0, 0);
}

public sealed record VolumeFilter(string? Query = null);

/// <summary>One volume as a row: the volume, the stack it belongs to (what Compose recorded on it, else the name's start), the containers that use it, the moment of its newest copy and whether a person may delete it (no container uses it and it is not protected).</summary>
public sealed record VolumeLine(VolumeSummary Volume, string? Stack, IReadOnlyList<UserOf> UsedBy, DateTimeOffset? LastCopy = null, bool CanDelete = false);

/// <summary>What the list of the volumes shows. The volumes are counted every five minutes (<see cref="CountedAt"/>).</summary>
public sealed record VolumesView(string? Error, DateTimeOffset? CountedAt, IReadOnlyList<VolumeLine> Lines, int Total, long TotalBytes, DockerApp.Copies.BackupSpace? Space = null)
{
    public static readonly VolumesView NotRead = new("not_read", null, [], 0, 0);
}

/// <summary>The settings of a container a model may read: how it restarts, its rights, networks, ports, mounts and health check. No environment (not even the names), no label, no log.</summary>
public sealed record ContainerSettings(string? CreatedAt, string? RestartPolicy, string? NetworkMode, string? User, bool Privileged, IReadOnlyList<string> CapAdd, IReadOnlyList<string> CapDrop,
    IReadOnlyList<NetworkInfo> Networks, IReadOnlyList<PortMap> Ports, IReadOnlyList<MountInfo> Mounts, HealthCheckInfo? Health);

/// <summary>What the tool read_container_facts answers: the container's row (state, health, image, ports, restarts), its stack, its load, its volumes and its settings. Never a log line and never an environment value.</summary>
public sealed record ContainerFactsView(string? Error, ContainerRow Row, string Stack, ContainerLoad? Load, IReadOnlyList<VolumeSummary> Volumes, ContainerSettings? Settings, string? SettingsError);
