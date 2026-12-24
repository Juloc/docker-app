using System.Text.Json;
using System.Text.RegularExpressions;
using DockerApp.Adopt;
using DockerApp.Machine;
using DockerApp.Networks;

namespace DockerApp.Docker;

/// <summary>
/// The engine's JSON into the app's records. Pure: every field is read by name and by kind and checked against a pattern, and a field of another kind counts as missing, so a wrong answer never becomes text on a page
/// (the filter did the same before the app spoke to Docker itself, DECISIONS 65). What Docker sends and the app does not read is dropped here: no environment, no mounts, no ports, no command line.
/// </summary>
public static partial class EngineParse
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/@-]{0,299}\z")] private static partial Regex Reference();
    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")] public static partial Regex ImageId();
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] public static partial Regex ContainerId();
    [GeneratedRegex(@"@(sha256:[0-9a-f]{64})\z")] private static partial Regex DigestInReference();
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{8,30}(Z|[+-][0-9]{2}:[0-9]{2})\z")] private static partial Regex Stamp();
    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z._+-]{0,63}\z")] private static partial Regex VersionText();
    [GeneratedRegex(@"^[a-z][a-z_]{0,29}(: [A-Za-z_]{1,30})?\z")] private static partial Regex EventAction();
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}\z")] private static partial Regex Word();
    [GeneratedRegex(@"^[A-Za-z0-9_.:,-]{0,600}\z")] private static partial Regex DependsOnText();

    /// <summary>Whether a text is a reference of an image the way the engine's own list gives them (name, tag or fingerprint).</summary>
    public static bool IsReference(string text) => Reference().IsMatch(text);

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

    public static EngineHost Host(JsonElement raw) => new((int)Num(raw, "NCPU", 0, 4096), Num(raw, "MemTotal", 0, 1L << 50), Text(Str(raw, "Name"), EngineNames.Pattern()), Text(Str(raw, "LoggingDriver"), Word()));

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
            rows.Add(new ContainerSummary(id, name, state, Labels(Obj(entry, "Labels")), Text(Str(entry, "ImageID"), ImageId())));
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
            (int)Num(state, "ExitCode", 0, 65535), Flag(state, "OOMKilled"), (int)Num(raw, "RestartCount", 0, 1_000_000_000), Text(Str(state, "StartedAt"), Stamp()), [], null, PortMaps(raw), MountsOf(raw).Where(m => m.Kind == "volume" && m.Source is not null).Select(m => m.Source!).Distinct().ToList(),
            FirstAddress(raw), Num(Obj(raw, "HostConfig"), "Memory", 0, 1L << 50), AliasesOf(raw), NetworksOf(raw));
    }

    /// <summary>The networks a container is on, running or not, each with the names (<c>Aliases</c>, <c>DNSNames</c>) and asked-for addresses it has there.</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> NetworksOf(JsonElement raw)
    {
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (Obj(Obj(raw, "NetworkSettings"), "Networks") is not { ValueKind: JsonValueKind.Object } nets) return found;
        foreach (var n in nets.EnumerateObject().Take(40))
        {
            if (Text(n.Name, EngineNames.Pattern()) is not { } net) continue;
            var asked = Obj(n.Value, "IPAMConfig");
            found[net] = [.. Words(n.Value, "Aliases").Concat(Words(n.Value, "DNSNames")).Select(w => Text(w, HostName()))
                .Concat(new[] { Str(asked, "IPv4Address"), Str(asked, "IPv6Address") }.Concat(Words(asked, "LinkLocalIPs")).Select(a => a is null ? null : Text(a, AddressText())))
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(60)];
        }
        return found;
    }

    /// <summary>The names other containers reach this one by, on any of its networks (<c>Aliases</c> and <c>DNSNames</c>), each once: how a connection string's host is matched to its container.</summary>
    private static IReadOnlyList<string> AliasesOf(JsonElement raw)
    {
        var names = new List<string>();
        if (Obj(Obj(raw, "NetworkSettings"), "Networks") is { ValueKind: JsonValueKind.Object } nets)
            foreach (var n in nets.EnumerateObject())
                foreach (var key in new[] { "Aliases", "DNSNames" })
                    foreach (var a in Arr(n.Value, key))
                        if (a.ValueKind == JsonValueKind.String && Text(a.GetString(), HostName()) is { } h && !names.Contains(h, StringComparer.OrdinalIgnoreCase)) names.Add(h);
        return names;
    }


    /// <summary>The mounts of a container and the value of its <c>BASE_DATA</c> (decision 174): no other value of the environment is read.</summary>
    public static RunningFacts Running(JsonElement raw)
    {
        string? baseData = null;
        foreach (var e in Arr(Obj(raw, "Config"), "Env"))
            if (e.ValueKind == JsonValueKind.String && e.GetString() is { } line && line.StartsWith("BASE_DATA=", StringComparison.Ordinal)) baseData = Text(line["BASE_DATA=".Length..], PathText());
        var asked = new List<HostMount>();
        foreach (var m in Arr(Obj(raw, "HostConfig"), "Mounts"))
            if (Text(Str(m, "Target"), PathText()) is { } target && asked.Count < 100)
                asked.Add(new HostMount(Text(Str(m, "Source"), PathText()), target, Text(Str(Obj(m, "VolumeOptions"), "Subpath"), PathText()), Flag(m, "ReadOnly")));
        return new RunningFacts(MountsOf(raw), baseData, asked);
    }

    /// <summary>The first address a container has on a network (the one a person would use to reach it from this machine); null when it has none (stopped, or host network).</summary>
    private static string? FirstAddress(JsonElement raw) =>
        Obj(Obj(raw, "NetworkSettings"), "Networks") is { ValueKind: JsonValueKind.Object } nets
            ? nets.EnumerateObject().Select(n => Text(Str(n.Value, "IPAddress"), HostAddress())).FirstOrDefault(a => a is not null) : null;

    [GeneratedRegex(@"^[0-9]{1,5}/(tcp|udp|sctp)\z")] private static partial Regex PortKey();
    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9_.-]{0,252}[A-Za-z0-9])?\z")] private static partial Regex HostName();
    [GeneratedRegex(@"^[0-9A-Fa-f:.\[\]]{1,60}\z")] private static partial Regex HostAddress();
    /// <summary>A network mode: a plain name (host, none, bridge, a network) or <c>container:</c> / <c>service:</c> and a plain name or id. Not the name pattern alone: its colon-less shape would drop <c>container:&lt;id&gt;</c>, and the check would never see it.</summary>
    [GeneratedRegex(@"^((container|service):)?[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z")] private static partial Regex NetworkMode();
    [GeneratedRegex(@"^[ -~\u00A0-\uFFFF]{1,400}\z")] private static partial Regex PathText();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]{0,99}\z")] private static partial Regex EnvName();
    [GeneratedRegex(@"^[0-9]{1,6}(ns|us|ms|s|m|h)?\z")] private static partial Regex Span();

    /// <summary>The ports a container publishes (from its host config: what was asked for, so a stopped container has them too); a port that is published on no host port is left out.</summary>
    private static List<PortMap> PortMaps(JsonElement raw)
    {
        var found = new List<PortMap>();
        var bindings = Obj(Obj(raw, "HostConfig"), "PortBindings");
        if (bindings.ValueKind != JsonValueKind.Object) return found;
        foreach (var port in bindings.EnumerateObject())
        {
            if (!PortKey().IsMatch(port.Name) || port.Value.ValueKind != JsonValueKind.Array) continue;
            var split = port.Name.Split('/');
            foreach (var b in port.Value.EnumerateArray())
            {
                if (!int.TryParse(Str(b, "HostPort"), out var host) || host is < 1 or > 65535 || !int.TryParse(split[0], out var inner)) continue;
                found.Add(new PortMap(Text(Str(b, "HostIp"), HostAddress()) is { Length: > 0 } ip && ip is not ("0.0.0.0" or "::") ? ip : null, host, inner, split[1]));
            }
            if (found.Count >= 64) break;
        }
        return [.. found.OrderBy(p => p.HostPort).ThenBy(p => p.Proto, StringComparer.Ordinal)];
    }

    private static List<MountInfo> MountsOf(JsonElement raw)
    {
        var found = new List<MountInfo>();
        foreach (var m in Arr(raw, "Mounts"))
        {
            var kind = Str(m, "Type");
            if (kind is not ("volume" or "bind" or "tmpfs") || Text(Str(m, "Destination"), PathText()) is not { } target) continue;
            var source = kind == "volume" ? Text(Str(m, "Name"), EngineNames.Pattern()) : Text(Str(m, "Source"), PathText());
            found.Add(new MountInfo(kind, source, target, !m.TryGetProperty("RW", out var rw) || rw.ValueKind != JsonValueKind.False));
            if (found.Count >= 100) break;
        }
        return found;
    }

    /// <summary>
    /// The settings of a container from its inspect: restart policy, network mode, user, capabilities, networks, ports, mounts, the NAMES of the environment (the part before the first "=": the value is never kept, so no value can reach a
    /// page), the labels of Compose and the health check. Every text is cut to a pattern; what does not fit is left out.
    /// </summary>
    public static ContainerDetails Details(JsonElement raw)
    {
        var config = Obj(raw, "Config");
        var host = Obj(raw, "HostConfig");
        var networks = new List<NetworkInfo>();
        if (Obj(Obj(raw, "NetworkSettings"), "Networks") is { ValueKind: JsonValueKind.Object } nets)
            foreach (var n in nets.EnumerateObject())
                if (Text(n.Name, EngineNames.Pattern()) is { } name) networks.Add(new NetworkInfo(name, Text(Str(n.Value, "IPAddress"), HostAddress())));
        var env = new List<string>();
        foreach (var e in Arr(config, "Env"))
            if (e.ValueKind == JsonValueKind.String && e.GetString() is { } line && Text(line.Split('=', 2)[0], EnvName()) is { } key && !env.Contains(key)) env.Add(key);
        var labels = Labels(Obj(config, "Labels")).Where(l => l.Key.StartsWith("com.docker.compose.", StringComparison.Ordinal) && l.Key != "com.docker.compose.depends_on" && PathText().IsMatch(l.Value))
            .OrderBy(l => l.Key, StringComparer.Ordinal).ToList();
        var test = Arr(Obj(config, "Healthcheck"), "Test").Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToList();
        HealthCheckInfo? health = null;
        if (test.Count > 0 && test[0] != "NONE")
        {
            var command = string.Join(' ', test.Skip(test[0] is "CMD" or "CMD-SHELL" ? 1 : 0));
            var hc = Obj(config, "Healthcheck");
            health = new HealthCheckInfo(command.Length is > 0 and <= 200 && PathText().IsMatch(command) ? command : null, Nanos(hc, "Interval"), Nanos(hc, "Timeout"), (int)Num(hc, "Retries", 0, 1000));
        }
        string[] Caps(string name) => [.. Arr(host, name).Where(c => c.ValueKind == JsonValueKind.String).Select(c => Text(c.GetString(), Word())).Where(c => c is not null).Select(c => c!).Take(40)];
        return new ContainerDetails(Text(Str(raw, "Created"), Stamp()), Text(Str(Obj(host, "RestartPolicy"), "Name"), Word()), Text(Str(host, "NetworkMode"), NetworkMode()), Text(Str(config, "User"), PathText()),
            Flag(host, "Privileged"), Caps("CapAdd"), Caps("CapDrop"), [.. networks.OrderBy(n => n.Name, StringComparer.Ordinal).Take(40)], PortMaps(raw), MountsOf(raw), [.. env.Take(300)], labels, health);
    }

    // ---- what a rebuilt Compose file needs (slice 2, decision 68)

    private static readonly string[] OwnLabelPrefixes = ["com.docker.", "io.julos.", "org.opencontainers.", "desktop.docker."];

    /// <summary>The words of a JSON array of strings (a command, a health check test); empty when it is none.</summary>
    private static List<string> Words(JsonElement o, string name) => [.. Arr(o, name).Where(w => w.ValueKind == JsonValueKind.String).Select(w => w.GetString()!)];

    private static bool Same(List<string> a, List<string> b) => a.SequenceEqual(b, StringComparer.Ordinal);

    /// <summary>
    /// One container, for a rebuilt Compose file: the image reference with its registry fingerprint, the NAMES of the environment that the container has beyond its image's (no value is read into the record), the ports, mounts, networks,
    /// the restart policy, the labels beyond the image's own and beyond the ones of Compose and the app, and a health check that is not the image's. <paramref name="image"/> is the image's own inspect, or an empty element when it could not be had
    /// (then nothing is taken for the image's own). Null when the container has no plain name or no service.
    /// </summary>
    public static RebuildService? Rebuild(JsonElement container, JsonElement image)
    {
        var name = Text(Str(container, "Name")?.TrimStart('/'), EngineNames.Pattern());
        var config = Obj(container, "Config");
        var host = Obj(container, "HostConfig");
        var theirs = Obj(config, "Labels");
        var service = Label(Labels(theirs), "com.docker.compose.service", EngineNames.Pattern()) ?? name;
        if (service is null) return null;
        var imageConfig = Obj(image, "Config");

        var imageEnv = Arr(imageConfig, "Env").Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!.Split('=', 2)[0]).ToHashSet(StringComparer.Ordinal);
        var imageEnvLines = Arr(imageConfig, "Env").Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToHashSet(StringComparer.Ordinal);
        var env = new List<string>();
        // for the drift check only (decision 185): all values, and the names that are not the image's own; a line that does not fit leaves both out (null = not read whole)
        var envAll = new Dictionary<string, string>(StringComparer.Ordinal);
        var envOwn = new List<string>();
        var envWhole = true;
        foreach (var e in Arr(config, "Env"))
        {
            if (e.ValueKind != JsonValueKind.String) continue;
            var line = e.GetString()!;
            var parts = line.Split('=', 2);
            if (Text(parts[0], EnvName()) is { } key)
            {
                if (!imageEnv.Contains(key) && !env.Contains(key)) env.Add(key);
                if (parts.Length == 2 && parts[1].Length <= 8000) { envAll[key] = parts[1]; if ((!imageEnv.Contains(key) || !imageEnvLines.Contains(line)) && !envOwn.Contains(key)) envOwn.Add(key); }
                else envWhole = false;
            }
            else if (!imageEnv.Contains(parts[0])) envWhole = false;
        }
        if (envAll.Count > 300) envWhole = false;

        var imageLabels = Obj(imageConfig, "Labels");
        var labels = new List<KeyValuePair<string, string>>();
        var labelsAll = new Dictionary<string, string>(StringComparer.Ordinal);
        if (theirs.ValueKind == JsonValueKind.Object)
            foreach (var l in theirs.EnumerateObject().Where(l => l.Value.ValueKind == JsonValueKind.String && l.Value.GetString()!.Length <= 8000)) labelsAll[l.Name] = l.Value.GetString()!;
        if (theirs.ValueKind == JsonValueKind.Object)
            foreach (var l in theirs.EnumerateObject())
                if (l.Value.ValueKind == JsonValueKind.String && l.Value.GetString() is { Length: <= 400 } v && Text(l.Name, LabelKey()) is { } key && !OwnLabelPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal))
                    && !(imageLabels.ValueKind == JsonValueKind.Object && imageLabels.TryGetProperty(l.Name, out var same) && same.ValueKind == JsonValueKind.String && same.GetString() == v))
                    labels.Add(new(key, v));

        var networks = new List<string>();
        if (Obj(Obj(container, "NetworkSettings"), "Networks") is { ValueKind: JsonValueKind.Object } nets)
            foreach (var n in nets.EnumerateObject())
                if (Text(n.Name, EngineNames.Pattern()) is { } net) networks.Add(net);
        var mode = Text(Str(host, "NetworkMode"), NetworkMode());
        var networkMode = mode is "host" or "none" ? mode : mode is not null && (mode.StartsWith("container:", StringComparison.Ordinal) || mode.StartsWith("service:", StringComparison.Ordinal)) ? mode : null;

        var policy = Obj(host, "RestartPolicy");
        var restart = Text(Str(policy, "Name"), Word()) switch
        {
            "always" => "always", "unless-stopped" => "unless-stopped",
            "on-failure" => Num(policy, "MaximumRetryCount", 0, 1000) is > 0 and var n ? "on-failure:" + n : "on-failure",
            _ => null,
        };

        var test = Words(Obj(config, "Healthcheck"), "Test");
        RebuildHealth? health = null;
        if (test.Count > 0 && test[0] != "NONE" && !Same(test, Words(Obj(imageConfig, "Healthcheck"), "Test")))
        {
            var hc = Obj(config, "Healthcheck");
            health = new RebuildHealth([.. test.Take(20).Select(t => t.Length > 400 ? t[..400] : t)], Nanos(hc, "Interval"), Nanos(hc, "Timeout"), (int)Num(hc, "Retries", 0, 1000));
        }

        var depends = (Label(Labels(theirs), "com.docker.compose.depends_on", DependsOnText()) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(d => d.Split(':')[0]).Where(d => EngineNames.IsPlain(d)).Distinct().ToList();
        var differs = !Same(Words(config, "Cmd"), Words(imageConfig, "Cmd")) || !Same(Words(config, "Entrypoint"), Words(imageConfig, "Entrypoint"));
        var user = Text(Str(config, "User"), PathText());
        // the folder of a volume that a mount shows stands only in what the container was asked for
        var subpaths = Arr(host, "Mounts").Select(m => (Target: Str(m, "Target"), Subpath: Str(Obj(m, "VolumeOptions"), "Subpath"))).Where(x => x.Target is not null && x.Subpath is { Length: > 0 }).GroupBy(x => x.Target!).ToDictionary(g => g.Key, g => g.First().Subpath, StringComparer.Ordinal);
        var mounts = MountsOf(container).Select(m => subpaths.TryGetValue(m.Target, out var sub) ? m with { Subpath = sub } : m).ToList();
        // the names every container of a service answers to by itself: its own name, the service's, its short id and its host name
        var ownNames = new HashSet<string?>(StringComparer.OrdinalIgnoreCase) { name, service, Str(container, "Id") is { Length: >= 12 } full ? full[..12] : null, Str(config, "Hostname") };
        var aliases = new List<string>();
        var addresses = new List<string>();
        if (Obj(Obj(container, "NetworkSettings"), "Networks") is { ValueKind: JsonValueKind.Object } asked)
            foreach (var n in asked.EnumerateObject())
            {
                if (Text(n.Name, EngineNames.Pattern()) is not { } net) continue;
                aliases.AddRange(Words(n.Value, "Aliases").Where(a => !ownNames.Contains(a)).Select(a => net + "|" + a));
                var fixedTo = Obj(n.Value, "IPAMConfig");
                addresses.AddRange(new[] { Str(fixedTo, "IPv4Address"), Str(fixedTo, "IPv6Address") }.Concat(Words(fixedTo, "LinkLocalIPs")).Where(a => a is { Length: > 0 }).Select(a => net + "|" + a));
            }
        var (traits, unknown) = DockerApp.Drift.Traits.OfContainer(container);
        return new RebuildService(service, ImageReference(Text(Str(config, "Image"), Reference()), image), [.. env.Take(300)], PortMaps(container), mounts, [.. networks.Order(StringComparer.Ordinal).Take(40)], networkMode, restart,
            user is { Length: > 0 } ? user : null, [.. labels.OrderBy(l => l.Key, StringComparer.Ordinal).Take(60)], health, depends, differs,
            envWhole ? envAll : null, envWhole ? envOwn : null, labelsAll, aliases, addresses, traits, DockerApp.Drift.Traits.OfImage(image), unknown);
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.:/-]{0,199}\z")] private static partial Regex LabelKey();

    /// <summary>The image as the container was made with it, pinned to the fingerprint the registry gave when that is known and the reference has none (<c>repo:tag@sha256:...</c>).</summary>
    private static string? ImageReference(string? reference, JsonElement image)
    {
        if (reference is null || reference.Contains("@sha256:", StringComparison.Ordinal)) return reference;
        var last = reference[(reference.LastIndexOf('/') + 1)..];
        var repo = last.Contains(':') ? reference[..reference.LastIndexOf(':')] : reference;
        foreach (var r in Arr(image, "RepoDigests"))
            if (r.ValueKind == JsonValueKind.String && r.GetString() is { } text && DigestInReference().Match(text) is { Success: true } m && text[..text.IndexOf('@')] == repo) return reference + "@" + m.Groups[1].Value;
        return reference;
    }

    /// <summary>A health check time (Docker keeps nanoseconds) as seconds or minutes: "30s", "2m".</summary>
    private static string? Nanos(JsonElement o, string name)
    {
        var n = Num(o, name, 0, long.MaxValue / 2);
        if (n <= 0) return null;
        var seconds = n / 1_000_000_000;
        return seconds >= 120 && seconds % 60 == 0 ? seconds / 60 + "m" : seconds > 0 ? seconds + "s" : n / 1_000_000 + "ms";
    }

    public static ImageFacts? Image(JsonElement raw, string? idIfMissing = null)
    {
        var id = Text(Str(raw, "Id") ?? idIfMissing, ImageId());
        if (id is null) return null;
        var labels = Obj(Obj(raw, "Config"), "Labels");
        var tags = Arr(raw, "RepoTags").Where(t => t.ValueKind == JsonValueKind.String).Select(t => Text(t.GetString(), Reference())).Where(t => t is not null).Select(t => t!).Take(8).ToList();
        return new ImageFacts(id, tags, Digests(raw), Text(Str(labels, "org.opencontainers.image.version"), VersionText()), CreatedStamp(raw), Num(raw, "Size", 0, 1L << 50), Text(Str(raw, "Os"), Word()), Text(Str(raw, "Architecture"), Word()));
    }

    /// <summary>The time an image was made: an inspect has a time stamp, the list has seconds since 1970; both come out as a stamp.</summary>
    private static string? CreatedStamp(JsonElement raw)
    {
        if (Text(Str(raw, "Created"), Stamp()) is { } stamp) return stamp;
        var seconds = Num(raw, "Created", 1, 4_000_000_000L);
        return seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) : null;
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
            var labels = Obj(v, "Labels");
            rows.Add(new VolumeSummary(name, Text(Str(v, "Driver"), Word()), usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("Size", out var s) && s.TryGetInt64(out var size) ? size : -1,
                usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("RefCount", out var r) && r.TryGetInt32(out var count) ? count : -1,
                Text(Str(labels, "com.docker.compose.project"), EngineNames.Pattern()), Text(Str(v, "Mountpoint"), PathText())));
        }
        return rows;
    }

    /// <summary>What the machine's disk holds besides images and volumes, from the same <c>/system/df</c>: what the containers wrote into their own layers and the whole build cache (a field of another kind counts as nothing).</summary>
    public static StoreCount Stores(JsonElement df) =>
        new(Volumes(df), Arr(df, "Containers").Sum(c => Math.Max(0, Num(c, "SizeRw"))), Arr(df, "BuildCache").Sum(b => Num(b, "Size")));

    /// <summary>The disk count (<c>/system/df</c>) for the clean-up: images with the containers that use them, every container, the layers' size and the build cache. Fields of another kind count as missing.</summary>
    public static DiskUsage? Usage(JsonElement df)
    {
        if (df.ValueKind != JsonValueKind.Object) return null;
        var images = new List<DfImage>();
        foreach (var i in Arr(df, "Images"))
        {
            if (Text(Str(i, "Id"), ImageId()) is not { } id) continue;
            var tags = Arr(i, "RepoTags").Where(t => t.ValueKind == JsonValueKind.String).Select(t => Text(t.GetString(), Reference())).OfType<string>().Where(t => t != "<none>:<none>").ToList();
            images.Add(new DfImage(id, tags, Num(i, "Size"), (int)Num(i, "Containers", 0, 1_000_000)));
        }
        var containers = new List<DfContainer>();
        foreach (var c in Arr(df, "Containers"))
        {
            var name = Arr(c, "Names").FirstOrDefault() is { ValueKind: JsonValueKind.String } n ? Text(n.GetString()!.TrimStart('/'), EngineNames.Pattern()) : null;
            if (name is null) continue;
            var state = Str(c, "State") is { } s && States.Contains(s) ? s : "unknown";
            var labels = Labels(Obj(c, "Labels"));
            containers.Add(new DfContainer(name, state, Label(labels, "com.docker.compose.project", EngineNames.Pattern()), Text(Str(c, "ImageID"), ImageId()), Num(c, "SizeRw")));
        }
        long unused = 0, total = 0;
        var count = 0;
        foreach (var b in Arr(df, "BuildCache"))
        {
            var size = Num(b, "Size");
            total += size;
            count++;
            if (!Flag(b, "InUse")) unused += size;
        }
        return new DiskUsage(images, containers, Num(df, "LayersSize"), count, unused, total);
    }

    /// <summary>What a build-cache prune says it gave back (<c>SpaceReclaimed</c>).</summary>
    public static long Reclaimed(JsonElement raw) => Num(raw, "SpaceReclaimed");

    [GeneratedRegex(@"^[0-9a-fA-F:.]{2,45}(/[0-9]{1,3})?\z")] private static partial Regex AddressText();

    /// <summary>
    /// One network from <c>GET /networks/{id}</c>: the id, the name, the driver, the first address range, whether it is internal, the Compose project and the containers on it with their address. A network without a plain name or a full id is
    /// null; a container that is not one is left out. The labels other than Compose's and every option are dropped.
    /// </summary>
    public static NetworkFacts? Network(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object || Text(Str(raw, "Id"), ContainerId()) is not { } id || Text(Str(raw, "Name"), EngineNames.Pattern()) is not { } name) return null;
        var firstConfig = Arr(Obj(raw, "IPAM"), "Config").Select(c => (Subnet: Text(Str(c, "Subnet"), AddressText()), Range: Text(Str(c, "IPRange"), AddressText()))).FirstOrDefault(c => c.Subnet is not null);
        var subnet = firstConfig.Subnet;
        var members = new List<NetworkMember>();
        if (Obj(raw, "Containers") is { ValueKind: JsonValueKind.Object } containers)
            foreach (var c in containers.EnumerateObject())
                if (Text(Str(c.Value, "Name"), EngineNames.Pattern()) is { } member) members.Add(new NetworkMember(member, Text(Str(c.Value, "IPv4Address"), AddressText())));
        return new NetworkFacts(id, name, Text(Str(raw, "Driver"), Word()), subnet, Flag(raw, "Internal"), Text(Str(Obj(raw, "Labels"), "com.docker.compose.project"), EngineNames.Pattern()), [.. members.OrderBy(m => m.Name, StringComparer.Ordinal)], firstConfig.Range);
    }

    /// <summary>The ids of the networks from <c>GET /networks</c>.</summary>
    public static List<string> NetworkIds(JsonElement list) =>
        list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray().Select(n => Text(Str(n, "Id"), ContainerId())).OfType<string>()] : [];

    /// <summary>The environment and the working folder of an image from <c>GET /images/{reference}/json</c> (<c>Config.Env</c>, <c>Config.WorkingDir</c>); lines and a folder that are too long are dropped.</summary>
    public static ImageConfig? ImageConfigOf(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object) return null;
        var config = Obj(raw, "Config");
        var env = new List<string>();
        if (config.ValueKind == JsonValueKind.Object && config.TryGetProperty("Env", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var e in list.EnumerateArray().Take(500))
                if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 4096 } line) env.Add(line);
        var dir = Str(config, "WorkingDir");
        return new ImageConfig(env, dir is { Length: <= 1024 } ? dir : "");
    }

    /// <summary>One volume from <c>GET /volumes/{name}</c>: its name and the Compose project recorded on it.</summary>
    public static VolumeFacts? Volume(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Object && Text(Str(raw, "Name"), EngineNames.Pattern()) is { } name ? new VolumeFacts(name, Text(Str(Obj(raw, "Labels"), "com.docker.compose.project"), EngineNames.Pattern()), Text(Str(Obj(raw, "Labels"), "com.docker.compose.volume"), EngineNames.Pattern()), Text(Str(raw, "Mountpoint"), PathText())) : null;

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
        if (raw.ValueKind != JsonValueKind.Object || Text(Str(raw, "Type"), Word()) is not { } type || Text(Str(raw, "Action") ?? Str(raw, "status"), EventAction()) is not { } action) return null;
        var actor = Obj(raw, "Actor");
        var attributes = Obj(actor, "Attributes");
        var seconds = Num(raw, "time", 0, 4_000_000_000L);
        // the attributes of an event are strings; the exit code and the signal are numbers in text
        int? Number(string name) => Str(attributes, name) is { Length: <= 6 } t && int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
        return new EngineEvent(type, action, Text(Str(actor, "ID"), ContainerId()), Text(Str(attributes, "name"), EngineNames.Pattern()), DateTimeOffset.FromUnixTimeSeconds(seconds),
            Text(Str(attributes, "com.docker.compose.project"), EngineNames.Pattern()), Text(Str(attributes, "io.julos.app"), EngineNames.Pattern()), Number("exitCode"));
    }
}
