using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DockerApp.Adopt;

/// <summary>
/// Makes a Compose file from what runs (decision 68), for a project whose file the app cannot read. Pure: the records of <see cref="RebuildService"/> in, the text of the file and the same file as Compose would render it out (so the
/// check reads it like any other). A value of the environment is never in the input: the names come out as <c>NAME: ${NAME}</c>, a reference to the settings of the stack, which the owner gives later. Networks and volumes that start with
/// <c>&lt;project&gt;_</c> are the project's own; any other is written as external (and the check says whether it is allowed). Written in the long forms of Compose, so the text and the rendered file say the same.
/// </summary>
public static partial class Rebuild
{
    [GeneratedRegex(@"^\$\{[A-Za-z_][A-Za-z0-9_]*\}\z")] private static partial Regex Reference();
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex AnonymousVolume();
    [GeneratedRegex(@"^[A-Za-z0-9_.-]+\z")] private static partial Regex Plain();

    /// <summary>The first line of every rebuilt file: it says that the app wrote it, not a person (decision 229).</summary>
    public const string Header = "# Rebuilt by the docker app from what runs";

    public static bool IsRebuilt(string compose) => compose.StartsWith(Header, StringComparison.Ordinal);

    public static RebuiltFile Build(string project, IReadOnlyList<RebuildService> services)
    {
        var prefix = project + "_";
        var top = new JsonObject { ["name"] = project };
        var serviceNodes = new JsonObject();
        var networks = new JsonObject();
        var volumes = new JsonObject();
        var env = new SortedSet<string>(StringComparer.Ordinal);
        var differs = new List<string>();
        // a service on the project's own default network AND on another one has both written (decision 229): without `default` it would leave that network at the next roll-out. The top-level key is taken first, so no other network gets it
        bool BothDefault(RebuildService s) => s.NetworkMode is null && s.Networks.Contains(prefix + "default") && s.Networks.Any(n => n != prefix + "default");
        if (services.Any(BothDefault)) networks["default"] = new JsonObject { ["name"] = prefix + "default" };

        foreach (var s in services.OrderBy(s => s.Service, StringComparer.Ordinal))
        {
            var node = new JsonObject();
            if (s.Image is not null) node["image"] = s.Image;
            if (s.Restart is not null) node["restart"] = s.Restart;
            if (s.User is not null) node["user"] = s.User;
            if (s.EnvNames.Count > 0)
            {
                var e = new JsonObject();
                foreach (var name in s.EnvNames.Order(StringComparer.Ordinal)) { e[name] = "${" + name + "}"; env.Add(name); }
                node["environment"] = e;
            }
            if (s.Ports.Count > 0)
            {
                var ports = new JsonArray();
                foreach (var p in s.Ports)
                {
                    var port = new JsonObject { ["mode"] = "ingress" };
                    if (p.HostIp is not null) port["host_ip"] = p.HostIp;
                    port["target"] = p.Port; port["published"] = p.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture); port["protocol"] = p.Proto;
                    ports.Add(port);
                }
                node["ports"] = ports;
            }
            if (s.Mounts.Count > 0)
            {
                var mounts = new JsonArray();
                foreach (var m in s.Mounts)
                {
                    var mount = new JsonObject { ["type"] = m.Kind };
                    if (m.Kind == "volume" && m.Source is { } v && !AnonymousVolume().IsMatch(v))
                    {
                        var own = v.StartsWith(prefix, StringComparison.Ordinal) && v.Length > prefix.Length;
                        mount["source"] = Declare(volumes, own ? v[prefix.Length..] : v, v, own);
                    }
                    else if (m.Kind == "bind" && m.Source is not null) mount["source"] = m.Source;
                    mount["target"] = m.Target;
                    if (!m.ReadWrite) mount["read_only"] = true;
                    mounts.Add(mount);
                }
                node["volumes"] = mounts;
            }
            if (s.NetworkMode is not null) node["network_mode"] = s.NetworkMode;
            else
            {
                var own = new JsonObject();
                if (BothDefault(s)) own["default"] = new JsonObject();
                foreach (var n in s.Networks.Where(n => n != prefix + "default").Order(StringComparer.Ordinal))
                {
                    var isOwn = n.StartsWith(prefix, StringComparison.Ordinal) && n.Length > prefix.Length;
                    own[Declare(networks, isOwn ? n[prefix.Length..] : n, n, isOwn)] = new JsonObject();
                }
                if (own.Count > 0) node["networks"] = own;
            }
            if (s.Labels.Count > 0)
            {
                var labels = new JsonObject();
                foreach (var l in s.Labels.OrderBy(l => l.Key, StringComparer.Ordinal)) labels[l.Key] = l.Value;
                node["labels"] = labels;
            }
            if (s.Health is { } h && h.Test.Count > 0)
            {
                var health = new JsonObject { ["test"] = new JsonArray([.. h.Test.Select(t => (JsonNode)JsonValue.Create(t)!)]) };
                if (h.Interval is not null) health["interval"] = h.Interval;
                if (h.Timeout is not null) health["timeout"] = h.Timeout;
                if (h.Retries > 0) health["retries"] = h.Retries;
                node["healthcheck"] = health;
            }
            if (s.DependsOn.Count > 0)
            {
                var deps = new JsonObject();
                foreach (var d in s.DependsOn.Order(StringComparer.Ordinal)) deps[d] = new JsonObject { ["condition"] = "service_started", ["required"] = true };
                node["depends_on"] = deps;
            }
            if (s.CommandDiffers) differs.Add(s.Service);
            serviceNodes[s.Service] = node;
        }
        top["services"] = serviceNodes;
        if (networks.Count > 0) top["networks"] = networks;
        if (volumes.Count > 0) top["volumes"] = volumes;

        var yaml = new StringBuilder(Header + " (the file itself could not be read). Values of the environment are not in it.\n");
        foreach (var (key, value) in top) Emit(yaml, key, value!, 0);
        return new RebuiltFile(yaml.ToString(), top.ToJsonString(), [.. env], [.. differs]);
    }

    /// <summary>
    /// Declares a volume or network of the real name <paramref name="name"/> under <paramref name="key"/> and returns the key to use. The own <c>app_data</c> and an external <c>data</c> both come out as <c>data</c>: the second one gets a key
    /// of its own (<c>ext_</c> + its name), so two different ones are never one.
    /// </summary>
    private static string Declare(JsonObject map, string key, string name, bool own)
    {
        var use = key;
        for (var i = 2; map[use] is JsonObject taken && (string?)taken["name"] != name; i++) use = "ext_" + name + (i > 2 ? "_" + i : "");
        map[use] ??= own ? new JsonObject { ["name"] = name } : new JsonObject { ["name"] = name, ["external"] = true };
        return use;
    }

    // ---- the text: a small writer for maps, lists and scalars (every string in double quotes, so no word of a value is read as YAML)

    private static string Scalar(JsonNode node)
    {
        if (node is JsonValue v && v.TryGetValue<string>(out var s))
            // a "$" in a value must stay a "$" (Compose reads "$$"), except for the references to the settings that are written on purpose
            return JsonSerializer.Serialize(Reference().IsMatch(s) ? s : s.Replace("$", "$$", StringComparison.Ordinal));
        return node.ToJsonString();
    }

    private static string Key(string key) => Plain().IsMatch(key) && !key.StartsWith('-') ? key : JsonSerializer.Serialize(key);

    private static void Emit(StringBuilder text, string key, JsonNode value, int depth)
    {
        var pad = new string(' ', depth * 2);
        switch (value)
        {
            case JsonObject o when o.Count == 0: text.Append(pad).Append(Key(key)).Append(": {}\n"); break;
            case JsonObject o:
                text.Append(pad).Append(Key(key)).Append(":\n");
                foreach (var (k, v) in o) Emit(text, k, v!, depth + 1);
                break;
            case JsonArray a when a.All(i => i is JsonValue):
                text.Append(pad).Append(Key(key)).Append(": [").Append(string.Join(", ", a.Select(i => Scalar(i!)))).Append("]\n");
                break;
            case JsonArray a:
                text.Append(pad).Append(Key(key)).Append(":\n");
                foreach (var item in a) Item(text, item!, depth + 1);
                break;
            default: text.Append(pad).Append(Key(key)).Append(": ").Append(Scalar(value)).Append('\n'); break;
        }
    }

    private static void Item(StringBuilder text, JsonNode item, int depth)
    {
        var pad = new string(' ', depth * 2);
        var first = true;
        foreach (var (k, v) in (JsonObject)item)
        {
            var line = new StringBuilder();
            Emit(line, k, v!, depth + 1);
            var rest = line.ToString();
            if (first) { text.Append(pad).Append("- ").Append(rest[(pad.Length + 2)..]); first = false; }
            else text.Append(rest);
        }
    }
}
