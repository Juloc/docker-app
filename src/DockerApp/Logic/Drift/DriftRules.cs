using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerApp.Drift;

/// <summary>
/// One service as the drift check compares it (decision 185): the same shape for what a stored version renders to and for what runs. <see cref="Env"/> holds the values (compared, never printed); <see cref="OwnEnv"/> the
/// names that the file or the owner gave (for a running container: the ones that are not the image's own); <see cref="OwnLabels"/> likewise.
/// </summary>
public sealed record ServiceFacts(string Service, string? Image, IReadOnlyDictionary<string, string> Env, IReadOnlySet<string> OwnEnv, IReadOnlySet<string> Ports, IReadOnlySet<string> Mounts,
    IReadOnlyDictionary<string, string> Labels, IReadOnlySet<string> OwnLabels, IReadOnlySet<string> Networks, string? NetworkMode, IReadOnlySet<string>? Aliases = null, IReadOnlySet<string>? Addresses = null);

/// <summary>
/// The pure part of the drift check (decision 185): a rendered Compose file and a running container are both read into <see cref="ServiceFacts"/>, and <see cref="Diff"/> says what differs, by names only (a service and a word
/// like <c>image</c>, <c>env NAME</c>, <c>ports</c>): no value of an environment, no label value, no path. Networks with their aliases and fixed addresses, and volumes with their subpath, are part of it (decision 230). What else a container carries (rights,
/// hardening, limits, command and more) is <see cref="Traits"/>'.
/// </summary>
public static partial class DriftRules
{
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex AnonymousVolume();

    // ---- the stored side: the file as Compose renders it (config --format json)

    /// <summary>The services of a rendered file, or null when it is not a Compose file in JSON.</summary>
    public static IReadOnlyList<ServiceFacts>? FromConfig(string json, string project)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Object) return null;
            var volumeNames = Names(root, "volumes", project);
            var networkNames = Names(root, "networks", project);
            var found = new List<ServiceFacts>();
            foreach (var s in services.EnumerateObject())
            {
                var v = s.Value;
                var env = new Dictionary<string, string>(StringComparer.Ordinal);
                if (v.TryGetProperty("environment", out var e) && e.ValueKind == JsonValueKind.Object)
                    foreach (var kv in e.EnumerateObject())
                        if (kv.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) env[kv.Name] = kv.Value.ValueKind == JsonValueKind.String ? kv.Value.GetString()! : kv.Value.ToString().ToLowerInvariant();
                var labels = new Dictionary<string, string>(StringComparer.Ordinal);
                if (v.TryGetProperty("labels", out var l) && l.ValueKind == JsonValueKind.Object)
                    foreach (var kv in l.EnumerateObject().Where(kv => !kv.Name.StartsWith("com.docker.", StringComparison.Ordinal)))
                        labels[kv.Name] = kv.Value.ValueKind == JsonValueKind.String ? kv.Value.GetString()! : kv.Value.ToString();
                var ports = new HashSet<string>(StringComparer.Ordinal);
                var ephemeral = new List<string>();
                if (v.TryGetProperty("ports", out var p) && p.ValueKind == JsonValueKind.Array)
                    foreach (var port in p.EnumerateArray())
                    {
                        var ip = Any(Text(port, "host_ip"));
                        var published = Text(port, "published") ?? "";
                        var target = Text(port, "target") ?? "";
                        var proto = Text(port, "protocol") ?? "tcp";
                        ports.Add(PortKey(ip, published, target, proto));
                    }
                var mounts = new HashSet<string>(StringComparer.Ordinal);
                if (v.TryGetProperty("volumes", out var m) && m.ValueKind == JsonValueKind.Array)
                    foreach (var mount in m.EnumerateArray())
                    {
                        var type = Text(mount, "type") ?? "volume";
                        var source = Text(mount, "source");
                        var target = Text(mount, "target") ?? "";
                        var ro = mount.TryGetProperty("read_only", out var r) && r.ValueKind == JsonValueKind.True;
                        if (type == "volume" && source is null) continue;                                      // an anonymous volume: Docker makes it, the check leaves it out
                        if (type == "volume") source = volumeNames.GetValueOrDefault(source!, project + "_" + source);
                        var sub = mount.TryGetProperty("volume", out var options) && options.ValueKind == JsonValueKind.Object ? Text(options, "subpath") : null;
                        mounts.Add(MountKey(type, type == "tmpfs" ? null : source, target, ro, sub));
                    }
                string? mode = v.TryGetProperty("network_mode", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() : null;
                var nets = new HashSet<string>(StringComparer.Ordinal);
                if (mode is null)
                {
                    if (v.TryGetProperty("networks", out var n) && n.ValueKind == JsonValueKind.Object && n.EnumerateObject().Any())
                        foreach (var kv in n.EnumerateObject()) nets.Add(networkNames.GetValueOrDefault(kv.Name, project + "_" + kv.Name));
                    else if (v.TryGetProperty("networks", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0)
                        foreach (var kv in arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)) nets.Add(networkNames.GetValueOrDefault(kv.GetString()!, project + "_" + kv.GetString()));
                    else nets.Add(project + "_default");
                }
                var image = v.TryGetProperty("image", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
                var aliases = new HashSet<string>(StringComparer.Ordinal);
                var addresses = new HashSet<string>(StringComparer.Ordinal);
                if (mode is null && v.TryGetProperty("networks", out var on) && on.ValueKind == JsonValueKind.Object)
                    foreach (var kv in on.EnumerateObject().Where(kv => kv.Value.ValueKind == JsonValueKind.Object))
                    {
                        var net = networkNames.GetValueOrDefault(kv.Name, project + "_" + kv.Name);
                        if (kv.Value.TryGetProperty("aliases", out var al) && al.ValueKind == JsonValueKind.Array)
                            foreach (var a in al.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String && a.GetString() != s.Name && a.GetString() != Text(v, "container_name"))) aliases.Add(net + "|" + a.GetString());
                        foreach (var key in new[] { "ipv4_address", "ipv6_address" })
                            if (Text(kv.Value, key) is { Length: > 0 } ip) addresses.Add(net + "|" + ip);
                        if (kv.Value.TryGetProperty("link_local_ips", out var ll) && ll.ValueKind == JsonValueKind.Array)
                            foreach (var a in ll.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String)) addresses.Add(net + "|" + a.GetString());
                    }
                found.Add(new ServiceFacts(s.Name, image, env, env.Keys.ToHashSet(StringComparer.Ordinal), ports, mounts, labels, labels.Keys.ToHashSet(StringComparer.Ordinal), nets, mode, aliases, addresses));
            }
            return found;
        }
        catch (JsonException) { return null; }
    }

    private static Dictionary<string, string> Names(JsonElement root, string section, string project)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty(section, out var top) && top.ValueKind == JsonValueKind.Object)
            foreach (var kv in top.EnumerateObject())
                if (Text(kv.Value, "name") is { } name) names[kv.Name] = name;
        return names;
    }

    private static string? Text(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.ToString(), _ => null } : null;

    private static string Any(string? ip) => ip is null or "0.0.0.0" or "::" or "[::]" ? "" : ip;

    private static string PortKey(string ip, string published, string target, string proto) => ip + "|" + published + "|" + target + "|" + proto;

    private static string MountKey(string type, string? source, string target, bool readOnly, string? subpath = null) => type + "|" + (source ?? "") + "|" + target + "|" + (readOnly ? "ro" : "rw") + (subpath is { Length: > 0 } ? "|" + subpath.Trim('/') : "");

    // ---- the running side: what the engine says of a container

    /// <summary>A running container as facts, or null when its values could not be read whole (then the check cannot say anything).</summary>
    public static ServiceFacts? FromRunning(DockerApp.Adopt.RebuildService s, IReadOnlyList<ServiceFacts> stored)
    {
        if (s.EnvAll is null || s.EnvOwn is null || s.LabelsAll is null) return null;
        var mine = stored.FirstOrDefault(x => x.Service == s.Service);
        var ports = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in s.Ports)
        {
            var ip = Any(p.HostIp);
            var host = p.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var target = p.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // a port the file publishes with no host port gets one from Docker: it is the same port
            var ephemeral = mine is not null && mine.Ports.Contains(PortKey(ip, "", target, p.Proto));
            ports.Add(PortKey(ip, ephemeral ? "" : host, target, p.Proto));
        }
        var mounts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in s.Mounts)
        {
            if (m.Kind == "volume" && (m.Source is null || AnonymousVolume().IsMatch(m.Source))) continue;
            mounts.Add(MountKey(m.Kind, m.Kind == "tmpfs" ? null : m.Source, m.Target, !m.ReadWrite, m.Subpath));
        }
        var labels = s.LabelsAll.Where(l => !l.Key.StartsWith("com.docker.", StringComparison.Ordinal)).ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal);
        var own = s.Labels.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        return new ServiceFacts(s.Service, s.Image, s.EnvAll, s.EnvOwn.ToHashSet(StringComparer.Ordinal), ports, mounts, labels, own, s.Networks.ToHashSet(StringComparer.Ordinal), s.NetworkMode,
            s.NetworkMode is null ? (s.Aliases ?? []).ToHashSet(StringComparer.Ordinal) : [], s.NetworkMode is null ? (s.Addresses ?? []).ToHashSet(StringComparer.Ordinal) : []);
    }

    // ---- the comparison

    /// <summary>What differs between the stored version's services and the running ones, by names only (sorted). The two lists must name the same services; the caller checks that first.</summary>
    public static IReadOnlyList<string> Diff(IReadOnlyList<ServiceFacts> stored, IReadOnlyList<ServiceFacts> running)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var s in stored)
        {
            if (running.FirstOrDefault(r => r.Service == s.Service) is not { } r) continue;
            if (!SameImage(s.Image, r.Image)) found.Add(s.Service + " image");
            foreach (var kv in s.Env) if (!r.Env.TryGetValue(kv.Key, out var value) || value != kv.Value) found.Add(s.Service + " env " + kv.Key);
            foreach (var name in r.OwnEnv) if (!s.Env.ContainsKey(name)) found.Add(s.Service + " env " + name);
            foreach (var kv in s.Labels) if (!r.Labels.TryGetValue(kv.Key, out var value) || value != kv.Value) found.Add(s.Service + " label " + kv.Key);
            foreach (var name in r.OwnLabels) if (!s.Labels.ContainsKey(name)) found.Add(s.Service + " label " + name);
            if (!s.Ports.SetEquals(r.Ports)) found.Add(s.Service + " ports");
            if (!s.Mounts.SetEquals(r.Mounts)) found.Add(s.Service + " mounts");
            if (s.NetworkMode != r.NetworkMode || (s.NetworkMode is null && !s.Networks.SetEquals(r.Networks))) found.Add(s.Service + " networks");
            if (!SameSet(s.Aliases, r.Aliases)) found.Add(s.Service + " aliases");
            if (!SameSet(s.Addresses, r.Addresses)) found.Add(s.Service + " fixed_address");
        }
        return [.. found];
    }

    private static bool SameSet(IReadOnlySet<string>? a, IReadOnlySet<string>? b) => (a ?? new HashSet<string>()).SetEquals(b ?? new HashSet<string>());

    /// <summary>
    /// Whether <paramref name="target"/> takes a running service off a network it shares with another service of the same stack (<paramref name="running"/>: the networks of each running service).
    /// </summary>
    public static bool CutsOff(IReadOnlyDictionary<string, IReadOnlySet<string>> running, IReadOnlyList<ServiceFacts> target) =>
        running.Any(s => target.FirstOrDefault(t => t.Service == s.Key) is { } next && s.Value.Any(n => !next.Networks.Contains(n) && running.Any(o => o.Key != s.Key && o.Value.Contains(n))));

    /// <summary>Whether the service names of the two sides are the same ones.</summary>
    public static bool SameServices(IReadOnlyList<ServiceFacts> stored, IReadOnlyList<ServiceFacts> running) =>
        stored.Select(s => s.Service).Order(StringComparer.Ordinal).SequenceEqual(running.Select(s => s.Service).Order(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>
    /// Two image references are the same when repository and tag are (a missing tag is <c>latest</c>); the fingerprint is compared only when both name one.
    /// </summary>
    public static bool SameImage(string? a, string? b)
    {
        if (a is null || b is null) return a == b;
        var (nameA, digestA) = Split(a);
        var (nameB, digestB) = Split(b);
        return nameA == nameB && (digestA is null || digestB is null || digestA == digestB);
    }

    private static (string Name, string? Digest) Split(string reference)
    {
        var at = reference.IndexOf('@');
        var name = at < 0 ? reference : reference[..at];
        var digest = at < 0 ? null : reference[(at + 1)..];
        var last = name[(name.LastIndexOf('/') + 1)..];
        if (!last.Contains(':') && digest is null) name += ":latest";
        else if (!last.Contains(':')) name += ":latest";
        return (name, digest);
    }

    /// <summary>The reason text of an adopted version: the names of what differed, cut to fit a note.</summary>
    public static string Reason(IReadOnlyList<string> differences)
    {
        var text = "adopted before rollout: " + string.Join(", ", differences);
        return text.Length > 500 ? text[..497] + "..." : text;
    }

    // ---- the settings of an adopted version

    /// <summary>
    /// The text of a <c>.env</c> file for these values, one <c>NAME='value'</c> line each (a single-quoted value is taken as it is by Compose, no <c>$</c> is read in it). Null when a value has a quote or a line break in it: it cannot be written whole,
    /// so the state is not faithfully readable.
    /// </summary>
    public static string? EnvFile(IReadOnlyDictionary<string, string> values)
    {
        var text = new System.Text.StringBuilder();
        foreach (var kv in values.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (kv.Value.Contains('\'') || kv.Value.Contains('\n') || kv.Value.Contains('\r')) return null;
            text.Append(kv.Key).Append("='").Append(kv.Value).Append("'\n");
        }
        return text.ToString();
    }
}
