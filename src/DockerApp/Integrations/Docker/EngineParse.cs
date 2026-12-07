using System.Text.Json;
using System.Text.RegularExpressions;
using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>
/// The engine's JSON into the app's records. Pure: every field is read by name and by kind and checked against a pattern, and a field of another kind counts as missing, so a wrong answer never becomes text on a page
/// (the filter did the same before the app spoke to Docker itself, DECISIONS 65). What Docker sends and the app does not read is dropped here: no environment, no mounts, no ports, no command line.
/// </summary>
public static partial class EngineParse
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/@-]{0,299}\z")] private static partial Regex Reference();
    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")] public static partial Regex ImageId();
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex ContainerId();
    [GeneratedRegex(@"@(sha256:[0-9a-f]{64})\z")] private static partial Regex DigestInReference();
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{8,30}(Z|[+-][0-9]{2}:[0-9]{2})\z")] private static partial Regex Stamp();
    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z._+-]{0,63}\z")] private static partial Regex VersionText();
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}\z")] private static partial Regex Word();
    [GeneratedRegex(@"^[A-Za-z0-9_.:,-]{0,600}\z")] private static partial Regex DependsOnText();

    private static readonly HashSet<string> States = ["created", "running", "paused", "restarting", "removing", "exited", "dead"], Healths = ["healthy", "unhealthy", "starting"];

    /// <summary>The labels the app reads; every other label of a container is dropped.</summary>
    public static bool KeepsLabel(string key) => key.StartsWith("com.docker.compose.", StringComparison.Ordinal) || key.StartsWith("io.julos.", StringComparison.Ordinal);

    // ---- small readers

    private static JsonElement Obj(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
    private static IEnumerable<JsonElement> Arr(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array ? p.EnumerateArray() : [];
    private static string? Str(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    private static string? Text(string? value, Regex pattern) => value is not null && pattern.IsMatch(value) ? value : null;
    private static bool Flag(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
    private static long Num(JsonElement o, string name, long low = 0, long high = long.MaxValue) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n) && n >= low && n <= high ? n : 0;

    private static Dictionary<string, string> Labels(JsonElement labels)
    {
        var kept = new Dictionary<string, string>();
        if (labels.ValueKind != JsonValueKind.Object) return kept;
        foreach (var p in labels.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.String && KeepsLabel(p.Name) && p.Value.GetString() is { Length: <= 700 } v) kept[p.Name] = v;
        return kept;
    }

    private static string? Label(IReadOnlyDictionary<string, string> labels, string key, Regex pattern) => labels.TryGetValue(key, out var v) ? Text(v, pattern) : null;

    // ---- the answers

    public static EngineVersion Version(JsonElement raw) =>
        new(Text(Str(raw, "Version"), VersionText()), Text(Str(raw, "ApiVersion"), VersionText()), Text(Str(raw, "MinAPIVersion"), VersionText()), Text(Str(raw, "Os"), Word()), Text(Str(raw, "Arch"), Word()));

    public static EngineHost Host(JsonElement raw) => new((int)Num(raw, "NCPU", 0, 4096), Num(raw, "MemTotal", 0, 1L << 50), Text(Str(raw, "Name"), EngineNames.Pattern()));

    /// <summary>The container list (<c>/containers/json</c>): the ones with a plain name and a full id; the rest are left out. The name is the first of Docker's names without its slash.</summary>
    public static List<ContainerSummary> Summaries(JsonElement list)
    {
        var rows = new List<ContainerSummary>();
        if (list.ValueKind != JsonValueKind.Array) return rows;
        foreach (var entry in list.EnumerateArray())
        {
            var id = Text(Str(entry, "Id"), ContainerId());
            var name = Arr(entry, "Names").FirstOrDefault() is { ValueKind: JsonValueKind.String } n ? Text(n.GetString()!.TrimStart('/'), EngineNames.Pattern()) : null;
            if (id is null || name is null) continue;
            var state = Str(entry, "State") is { } s && States.Contains(s) ? s : "unknown";
            rows.Add(new ContainerSummary(id, name, state, Labels(Obj(entry, "Labels"))));
        }
        return rows;
    }

    /// <summary>One container from <c>/containers/{id}/json</c>; null when it has no plain name or no full id. The image's fingerprints and version are added by the caller.</summary>
    public static ContainerFacts? Container(JsonElement raw)
    {
        var id = Text(Str(raw, "Id"), ContainerId());
        var name = Text(Str(raw, "Name")?.TrimStart('/'), EngineNames.Pattern());
        if (id is null || name is null) return null;
        var config = Obj(raw, "Config");
        var labels = Labels(Obj(config, "Labels"));
        var state = Obj(raw, "State");
        var health = Str(Obj(state, "Health"), "Status");
        var status = Str(state, "Status");
        return new ContainerFacts(id, name, Label(labels, "com.docker.compose.project", EngineNames.Pattern()), Label(labels, "com.docker.compose.service", EngineNames.Pattern()),
            Label(labels, "com.docker.compose.depends_on", DependsOnText()), Label(labels, "io.julos.app", EngineNames.Pattern()), Text(Str(config, "Image"), Reference()), Text(Str(raw, "Image"), ImageId()),
            status is not null && States.Contains(status) ? status : "unknown", Flag(state, "Running"), health is not null && Healths.Contains(health) ? health : "none",
            (int)Num(state, "ExitCode", 0, 65535), Flag(state, "OOMKilled"), (int)Num(raw, "RestartCount", 0, 1_000_000_000), Text(Str(state, "StartedAt"), Stamp()), [], null);
    }

    public static ImageFacts? Image(JsonElement raw, string? idIfMissing = null)
    {
        var id = Text(Str(raw, "Id") ?? idIfMissing, ImageId());
        if (id is null) return null;
        var labels = Obj(Obj(raw, "Config"), "Labels");
        var tags = Arr(raw, "RepoTags").Where(t => t.ValueKind == JsonValueKind.String).Select(t => Text(t.GetString(), Reference())).Where(t => t is not null).Select(t => t!).Take(8).ToList();
        return new ImageFacts(id, tags, Digests(raw), Text(Str(labels, "org.opencontainers.image.version"), VersionText()), Text(Str(raw, "Created"), Stamp()), Num(raw, "Size", 0, 1L << 50), Text(Str(raw, "Os"), Word()), Text(Str(raw, "Architecture"), Word()));
    }

    /// <summary>The sha256 fingerprints of an image's registry references.</summary>
    public static List<string> Digests(JsonElement image)
    {
        var found = new List<string>();
        foreach (var r in Arr(image, "RepoDigests"))
            if (r.ValueKind == JsonValueKind.String && DigestInReference().Match(r.GetString()!) is { Success: true } m && !found.Contains(m.Groups[1].Value)) found.Add(m.Groups[1].Value);
        return found.Take(8).ToList();
    }

    /// <summary>The list of <c>/images/json</c>.</summary>
    public static List<ImageFacts> Images(JsonElement list) => list.ValueKind != JsonValueKind.Array ? [] : [.. list.EnumerateArray().Select(i => Image(i)).Where(i => i is not null).Select(i => i!)];

    /// <summary>The volumes of <c>/system/df</c> with the size Docker counted.</summary>
    public static List<VolumeSummary> Volumes(JsonElement df)
    {
        var rows = new List<VolumeSummary>();
        foreach (var v in Arr(df, "Volumes"))
        {
            if (Text(Str(v, "Name"), EngineNames.Pattern()) is not { } name) continue;
            var usage = Obj(v, "UsageData");
            rows.Add(new VolumeSummary(name, Text(Str(v, "Driver"), Word()), usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("Size", out var s) && s.TryGetInt64(out var size) ? size : -1,
                usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("RefCount", out var r) && r.TryGetInt32(out var count) ? count : -1));
        }
        return rows;
    }

    /// <summary>
    /// The load of one container from a stats answer: CPU in tenths of a per cent of one core (the change since the engine's own previous sample), memory without the cache, and the counters of network and disk, which only grow.
    /// </summary>
    public static RawLoad Stats(JsonElement raw, string name)
    {
        const long big = 1L << 62;
        var cpu = Obj(raw, "cpu_stats");
        var pre = Obj(raw, "precpu_stats");
        var used = Num(Obj(cpu, "cpu_usage"), "total_usage", 0, big);
        var preUsed = Num(Obj(pre, "cpu_usage"), "total_usage", 0, big);
        var system = Num(cpu, "system_cpu_usage", 0, big);
        var preSystem = Num(pre, "system_cpu_usage", 0, big);
        var cpus = Num(cpu, "online_cpus", 1, 4096);
        if (cpus == 0) cpus = Math.Max(1, Arr(Obj(cpu, "cpu_usage"), "percpu_usage").Count());
        long tenths = 0;
        if (used > preUsed && system > preSystem)
            tenths = Math.Min((long)Math.Round((double)(used - preUsed) / (system - preSystem) * cpus * 1000, MidpointRounding.ToEven), cpus * 1000);
        var memory = Obj(raw, "memory_stats");
        var detail = Obj(memory, "stats");
        var cache = Num(detail, "inactive_file", 0, big);
        if (cache == 0) cache = Num(detail, "total_inactive_file", 0, big);
        long rx = 0, tx = 0, read = 0, write = 0;
        if (Obj(raw, "networks") is { ValueKind: JsonValueKind.Object } networks)
            foreach (var card in networks.EnumerateObject()) { rx += Num(card.Value, "rx_bytes", 0, big); tx += Num(card.Value, "tx_bytes", 0, big); }
        foreach (var entry in Arr(Obj(raw, "blkio_stats"), "io_service_bytes_recursive"))
            switch (Str(entry, "op")?.ToLowerInvariant())
            {
                case "read": read += Num(entry, "value", 0, big); break;
                case "write": write += Num(entry, "value", 0, big); break;
            }
        return new RawLoad(name, tenths, Math.Max(0, Num(memory, "usage", 0, big) - cache), Num(memory, "limit", 0, big), rx, tx, read, write);
    }

    /// <summary>One line of the events stream; null for a line that is not one.</summary>
    public static EngineEvent? Event(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object || Text(Str(raw, "Type"), Word()) is not { } type || Text(Str(raw, "Action") ?? Str(raw, "status"), Reference()) is not { } action) return null;
        var actor = Obj(raw, "Actor");
        var attributes = Obj(actor, "Attributes");
        var seconds = Num(raw, "time", 0, 4_000_000_000L);
        return new EngineEvent(type, action, Text(Str(actor, "ID"), ContainerId()), Text(Str(attributes, "name"), EngineNames.Pattern()), DateTimeOffset.FromUnixTimeSeconds(seconds));
    }
}
