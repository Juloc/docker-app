namespace DockerApp.Machine;

/// <summary>
/// What a call to the Docker engine gives back: <see cref="Value"/> when <see cref="Ok"/>, or a fixed <see cref="Code"/> (a short word, never text of Docker). The codes: <c>unreachable</c> (no socket, no answer in time),
/// <c>bad_answer</c> (not JSON, too big, or not what was asked), <c>not_found</c>, <c>refused</c> (Docker said no), <c>bad_value</c> (a name that is no plain name; nothing was sent), <c>api_too_old</c>,
/// and of the layer above: <c>busy</c>, <c>protected</c>, <c>self_unknown</c>.
/// </summary>
public sealed record EngineReply<T>(string Code, T? Value)
{
    public bool Ok => Code == "ok";

    public static EngineReply<T> Done(T value) => new("ok", value);

    public static EngineReply<T> Failed(string code) => new(code, default);

    /// <summary>The same failure for another kind of value.</summary>
    public EngineReply<U> Carry<U>() => new(Code, default);
}

/// <summary>The engine's own version and the API it speaks (from <c>/version</c>).</summary>
public sealed record EngineVersion(string? Version, string? ApiVersion, string? MinApiVersion, string? Os, string? Arch);

/// <summary>The machine as Docker counts it (from <c>/info</c>): cores, memory and its name (the host name Docker reports, when it is a plain name).</summary>
public sealed record EngineHost(int Cpus, long MemTotal, string? Name = null, string? LogDriver = null);

/// <summary>One line of the container list: the checked name and id, the state, and the few labels the app reads (the Compose and family ones).</summary>
public sealed record ContainerSummary(string FullId, string Name, string State, IReadOnlyDictionary<string, string> Labels, string? ImageId = null);

/// <summary>
/// One container as the app uses it: fixed fields only, each checked against a pattern (never the environment, the mounts, the ports or the command). The fingerprints and the version come from its image.
/// </summary>
public sealed record ContainerFacts(
    string FullId, string Name, string? Stack, string? Service, string? DependsOn, string? App, string? Image, string? ImageId, string State, bool Running, string Health, int ExitCode, bool OomKilled, int Restarts,
    string? StartedAt, IReadOnlyList<string> Fingerprints, string? Version, IReadOnlyList<PortMap>? Ports = null, IReadOnlyList<string>? VolumeNames = null, string? Ip = null, long MemLimit = 0, IReadOnlyList<string>? Aliases = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Networks = null)
{
    /// <summary>The short id (twelve characters) that <c>docker ps</c> shows and that a container's own hostname is.</summary>
    public string Id => FullId.Length > 12 ? FullId[..12] : FullId;
}

/// <summary>An image as the app uses it: its tags, the registry fingerprints, the version label and the size.</summary>
public sealed record ImageFacts(string Id, IReadOnlyList<string> Tags, IReadOnlyList<string> Fingerprints, string? Version, string? Created, long Size, string? Os, string? Arch);

/// <summary>A volume with its size (from <c>/system/df</c>): the size is -1 when Docker did not count it, the use count likewise. The stack is the Compose project Docker recorded on it, the mountpoint is where it lives on the machine.</summary>
public sealed record VolumeSummary(string Name, string? Driver, long Size, int UseCount, string? Stack = null, string? Mountpoint = null);

/// <summary>A port a container publishes: the host address (null for every address), the host port, the container's port and its protocol.</summary>
public sealed record PortMap(string? HostIp, int HostPort, int Port, string Proto);

/// <summary>A mount of a container: its kind (<c>volume</c>, <c>bind</c>, <c>tmpfs</c>), the volume's name or the host path, where it is in the container and whether it can be written.</summary>
public sealed record MountInfo(string Kind, string? Source, string Target, bool ReadWrite, string? Subpath = null);

/// <summary>What a connect reads of one running container (decision 174): its mounts, and the value of <c>BASE_DATA</c> in its environment (the one value read; every other stays unread).</summary>
public sealed record RunningFacts(IReadOnlyList<MountInfo> Mounts, string? BaseData, IReadOnlyList<HostMount> HostMounts);

/// <summary>A mount as the container was asked for it (<c>HostConfig.Mounts</c>): the source, the target, the subfolder of a volume it shows (the plain mount list does not give it) and whether it is read-only.</summary>
public sealed record HostMount(string? Source, string Target, string? Subpath, bool ReadOnly);

/// <summary>A network a container is on, and its address there.</summary>
public sealed record NetworkInfo(string Name, string? Address);

/// <summary>A container's health check as declared: the command (cut), the times as Docker's words ("30s") and the number of tries.</summary>
public sealed record HealthCheckInfo(string? Command, string? Interval, string? Timeout, int Retries);

/// <summary>
/// What the settings tab of a container shows (from the engine's inspect). The environment is the NAMES only: every value is dropped where the answer is read (<see cref="EngineParse.Details"/>), so no value can reach a page. A command line
/// and the labels other than Compose's are not read either.
/// </summary>
public sealed record ContainerDetails(string? CreatedAt, string? RestartPolicy, string? NetworkMode, string? User, bool Privileged, IReadOnlyList<string> CapAdd, IReadOnlyList<string> CapDrop,
    IReadOnlyList<NetworkInfo> Networks, IReadOnlyList<PortMap> Ports, IReadOnlyList<MountInfo> Mounts, IReadOnlyList<string> EnvNames, IReadOnlyList<KeyValuePair<string, string>> ComposeLabels, HealthCheckInfo? Health);

/// <summary>The last lines of a log, and whether Docker had more than the app was willing to read.</summary>
public sealed record LogTail(IReadOnlyList<LogLine> Lines, bool Truncated);

/// <summary>
/// One event of the engine (container start, die, oom, health ...): what kind of thing, what happened (for a health change the action reads <c>health_status: unhealthy</c>), which container, the Compose project and the family label it carries (the
/// two things that make a container one the app shows), and the exit code of a <c>die</c>.
/// </summary>
public sealed record EngineEvent(string Type, string Action, string? Id, string? Name, DateTimeOffset At, string? Project = null, string? App = null, int? ExitCode = null);

/// <summary>One step of an action told to its job: the phase (<c>stop</c> or <c>start</c>), the container, and <c>begin</c>, <c>done</c>, <c>unchanged</c> or <c>failed</c>.</summary>
public sealed record ActionProgress(string Phase, string Name, string State);

/// <summary>The end of an action: <c>ok</c> or a fixed code, and the names of the containers that could not be stopped or started.</summary>
public sealed record ActResult(string Code, IReadOnlyList<string> Failed)
{
    public bool Ok => Code == "ok";
}

/// <summary>The machine's numbers of one look at the load: its cores, memory and the disk Docker lives on, and every running container's counters.</summary>
public sealed record LoadReading(HostLoad Host, IReadOnlyList<RawLoad> Containers);

/// <summary>A volume as <c>docker volume inspect</c> says it: its name and the Compose project Docker recorded on it.</summary>
public sealed record VolumeFacts(string Name, string? Stack, string? Key = null, string? Mountpoint = null);

/// <summary>What an image says of itself that a start depends on: its own environment (<c>NAME=value</c> lines) and its working folder (empty when it sets none).</summary>
public sealed record ImageConfig(IReadOnlyList<string> Env, string WorkingDir);

/// <summary>A mount of the helper container of a copy: <c>volume</c> (the source is its name) or <c>bind</c> (the source is a path of the host), where it is in the helper and whether it can be written; a <c>tmpfs</c> has a size (bytes, 0 = Docker's default of half the memory).</summary>
public sealed record HelperMount(string Type, string Source, string Target, bool ReadOnly, long SizeBytes = 0);

/// <summary>What a helper container runs: the image (name with a fingerprint), the command as a list (never a shell line with a name in it), its mounts (a mount of the type <c>tmpfs</c> has no source) the labels it carries (the test restore of the machine backup marks its helpers, decision 188) and its limits: memory in bytes (swap as much, so none) and the number of processes (0 = none set).</summary>
public sealed record HelperSpec(string Image, IReadOnlyList<string> Cmd, IReadOnlyList<HelperMount> Mounts, IReadOnlyDictionary<string, string>? Labels = null, long MemoryBytes = 0, int PidsLimit = 0);

/// <summary>An image as <c>/system/df</c> counts it: its id, its tags, its size and how many containers (running or not) use it.</summary>
public sealed record DfImage(string Id, IReadOnlyList<string> Tags, long Size, int Containers);

/// <summary>A container as <c>/system/df</c> counts it: its name, state, Compose project, image id and the size of what it wrote (-1: not counted).</summary>
public sealed record DfContainer(string Name, string State, string? Stack, string? ImageId, long SizeRw);

/// <summary>
/// What Docker's disk count says (slice 3b, decision 70): every image and every container (also those the app does not show), the size of all layers, and the build cache (its count, what no build uses now and its whole size). The count is slow on a
/// big machine, so it is asked only for the clean-up.
/// </summary>
public sealed record DiskUsage(IReadOnlyList<DfImage> Images, IReadOnlyList<DfContainer> Containers, long LayersSize, int CacheCount, long CacheUnused, long CacheTotal);

/// <summary>What one <c>/system/df</c> gives for the stores: the volumes with their sizes, what the containers wrote into their own layers and the size of the build cache.</summary>
public sealed record StoreCount(IReadOnlyList<VolumeSummary> Volumes, long ContainerBytes, long CacheBytes);
