using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerApp.Drift;

/// <summary>
/// Everything a container carries beside what <see cref="DriftRules"/> compares (decision 230): its whole <c>HostConfig</c> and <c>Config</c> from the inspect, and the same words read out of a rendered Compose file, each as items <c>word TAB value</c>.
/// It does not tick off a list of what it looks at: every field of the inspect is either read into an item, named in <see cref="Ignored"/> with its reason, or, when it is not empty, reported as unknown, so an engine that says something new is refused and
/// never passed over. A value the engine gives by itself (<see cref="EngineDefaults"/>) is no item. Values are compared and never printed: only the words leave this class.
/// </summary>
public static partial class Traits
{
    /// <summary>Fields of the inspect that say nothing about what a container is made with, each with its reason.</summary>
    public static readonly IReadOnlyDictionary<string, string> Ignored = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["HostConfig.ContainerIDFile"] = "where the client that made it wrote the id",
        ["HostConfig.ConsoleSize"] = "the size of the terminal of the client that started it",
        ["HostConfig.MaskedPaths"] = "the engine's own cover of /proc and /sys (none only with privileged, which is read)",
        ["HostConfig.ReadonlyPaths"] = "the engine's own cover of /proc (the same)",
        ["HostConfig.NetworkMode"] = "compared with the networks",
        ["HostConfig.PortBindings"] = "compared with the ports",
        ["HostConfig.Mounts"] = "compared with the volumes (their options are read below)",
        ["HostConfig.Binds"] = "compared with the volumes (their options are read below)",
        ["Config.Image"] = "compared with the image",
        ["Config.Env"] = "compared with the environment",
        ["Config.Labels"] = "compared with the labels",
        ["Config.AttachStdin"] = "who was attached when it was started",
        ["Config.AttachStdout"] = "who was attached when it was started",
        ["Config.AttachStderr"] = "who was attached when it was started",
        ["Config.StdinOnce"] = "follows the attach",
        ["Config.ExposedPorts"] = "what the image or `expose` announces; it publishes nothing",
        ["Config.Volumes"] = "the places declared for volumes; the mounts are compared",
        ["Config.ArgsEscaped"] = "a mark of the image builder on Windows",
        ["Config.NetworkDisabled"] = "network mode none, compared with the networks",
        ["Config.OnBuild"] = "used only when an image is built",
        ["Config.Shell"] = "used only when an image is built",
    };

    /// <summary>What an engine says of a container that nobody asked for it: no item. Each with its reason.</summary>
    public static readonly IReadOnlyList<(string Word, string Value, string Why)> EngineDefaults =
    [
        ("restart", "no", "not restarted unless asked"),
        ("shm_size", "67108864", "the engine gives 64 MiB"),
        ("ipc", "private", "the engine's own namespace"),
        ("ipc", "shareable", "the engine's own namespace, on engines that share it"),
        ("cgroup", "private", "the engine's choice on a machine with cgroup v2"),
        ("cgroup", "host", "the engine's choice on a machine with cgroup v1"),
        ("runtime", "runc", "the engine's runtime"),
        ("isolation", "default", "Linux has no other"),
        ("mem_swappiness", "-1", "not set"),
        ("pids_limit", "-1", "no limit"),
        ("healthcheck.retries", "0", "not set"),
    ];

    /// <summary>The words that say what a container may do and may not use: what a preview names when a roll-out would take it away.</summary>
    public static readonly IReadOnlySet<string> Guarding = new HashSet<string>(StringComparer.Ordinal)
    {
        "cap_add", "privileged", "devices", "device_cgroup_rules", "gpus", "group_add", "cap_drop", "security_opt", "read_only", "tmpfs", "sysctls", "userns_mode",
        "mem_limit", "memswap_limit", "mem_reservation", "cpus", "cpu_shares", "cpu_quota", "cpuset", "pids_limit", "ulimits", "shm_size",
    };

    // the fields that are read by their value alone, with the word Compose has for each
    private static readonly Dictionary<string, string> Plain = new(StringComparer.Ordinal)
    {
        ["HostConfig.CapAdd"] = "cap_add", ["HostConfig.CapDrop"] = "cap_drop", ["HostConfig.SecurityOpt"] = "security_opt", ["HostConfig.GroupAdd"] = "group_add", ["HostConfig.Privileged"] = "privileged",
        ["HostConfig.ReadonlyRootfs"] = "read_only", ["HostConfig.Dns"] = "dns", ["HostConfig.DnsOptions"] = "dns_opt", ["HostConfig.DnsSearch"] = "dns_search", ["HostConfig.ExtraHosts"] = "extra_hosts",
        ["HostConfig.IpcMode"] = "ipc", ["HostConfig.PidMode"] = "pid", ["HostConfig.UTSMode"] = "uts", ["HostConfig.UsernsMode"] = "userns_mode", ["HostConfig.CgroupnsMode"] = "cgroup", ["HostConfig.Cgroup"] = "cgroup",
        ["HostConfig.CgroupParent"] = "cgroup_parent", ["HostConfig.Runtime"] = "runtime", ["HostConfig.Isolation"] = "isolation", ["HostConfig.ShmSize"] = "shm_size", ["HostConfig.Memory"] = "mem_limit",
        ["HostConfig.MemoryReservation"] = "mem_reservation", ["HostConfig.MemorySwappiness"] = "mem_swappiness", ["HostConfig.NanoCpus"] = "cpus", ["HostConfig.CpuShares"] = "cpu_shares",
        ["HostConfig.CpuQuota"] = "cpu_quota", ["HostConfig.CpuPeriod"] = "cpu_period", ["HostConfig.CpuRealtimePeriod"] = "cpu_rt_period", ["HostConfig.CpuRealtimeRuntime"] = "cpu_rt_runtime",
        ["HostConfig.CpusetCpus"] = "cpuset", ["HostConfig.CpusetMems"] = "cpuset", ["HostConfig.CpuCount"] = "cpu_count", ["HostConfig.CpuPercent"] = "cpu_percent", ["HostConfig.PidsLimit"] = "pids_limit",
        ["HostConfig.OomKillDisable"] = "oom_kill_disable", ["HostConfig.OomScoreAdj"] = "oom_score_adj", ["HostConfig.Init"] = "init", ["HostConfig.Sysctls"] = "sysctls", ["HostConfig.StorageOpt"] = "storage_opt",
        ["HostConfig.Annotations"] = "annotations", ["HostConfig.DeviceCgroupRules"] = "device_cgroup_rules", ["HostConfig.VolumesFrom"] = "volumes_from", ["HostConfig.VolumeDriver"] = "volume_driver",
        ["HostConfig.Links"] = "links", ["HostConfig.AutoRemove"] = "auto_remove", ["HostConfig.PublishAllPorts"] = "publish_all_ports", ["HostConfig.BlkioWeight"] = "blkio_config",
        ["HostConfig.BlkioWeightDevice"] = "blkio_config", ["HostConfig.BlkioDeviceReadBps"] = "blkio_config", ["HostConfig.BlkioDeviceWriteBps"] = "blkio_config", ["HostConfig.BlkioDeviceReadIOps"] = "blkio_config",
        ["HostConfig.BlkioDeviceWriteIOps"] = "blkio_config", ["HostConfig.IOMaximumIOps"] = "blkio_config", ["HostConfig.IOMaximumBandwidth"] = "blkio_config", ["HostConfig.KernelMemory"] = "kernel_memory",
        ["HostConfig.KernelMemoryTCP"] = "kernel_memory",
        ["Config.User"] = "user", ["Config.WorkingDir"] = "working_dir", ["Config.StopSignal"] = "stop_signal", ["Config.StopTimeout"] = "stop_grace_period", ["Config.Domainname"] = "domainname",
        ["Config.Tty"] = "tty", ["Config.OpenStdin"] = "stdin_open", ["Config.MacAddress"] = "mac_address",
    };

    /// <summary>Every word an inspect of a container can come to. A test holds each against the same setting in a Compose file (decision 249).</summary>
    public static IReadOnlySet<string> AllWords => new HashSet<string>(Plain.Values.Concat(["restart", "logging", "memswap_limit", "devices", "gpus", "tmpfs", "ulimits", "command", "entrypoint", "healthcheck", "hostname", "volume_options"]), StringComparer.Ordinal);

    // how a mount is opened and relabelled, and macOS's caching: none of it is a setting a Linux container keeps beside its read-only mark
    private static readonly HashSet<string> NoOption = ["rw", "ro", "z", "Z", "cached", "delegated", "consistent", "rprivate"];
    private static readonly HashSet<string> Propagations = ["shared", "slave", "private", "rshared", "rslave", "rprivate"];

    /// <summary>One option of a mount in the one form both sides use: <c>propagation=…</c>, <c>nocopy</c>, else the letter itself; nothing for what is no setting.</summary>
    private static void Mount(HashSet<string> items, string? target, string? option)
    {
        if (string.IsNullOrEmpty(option) || NoOption.Contains(option)) return;
        Add(items, "volume_options", target + " " + (Propagations.Contains(option) ? "propagation=" + option : option));
    }

    [GeneratedRegex(@"([0-9]+(?:\.[0-9]+)?)(h|ms|us|ns|m|s)")] private static partial Regex Span();

    /// <summary>The settings an engine may give every container of its own accord.</summary>
    public static readonly string[] DaemonWords = ["logging", "ulimits", "runtime", "shm_size", "ipc", "cgroup", "init"];

    /// <summary>The items without those the engine gives every container (<paramref name="defaults"/>), one by one: a default limit of the daemon stands beside the limits a file sets.</summary>
    public static HashSet<string> WithoutDefaults(IReadOnlySet<string> items, IReadOnlyList<IReadOnlySet<string>> defaults) =>
        [.. items.Where(i => !(DaemonWords.Contains(Word(i)) && defaults.Any(d => d.Contains(i))))];

    public static string Word(string item)
    {
        var word = item[..item.IndexOf('\t')];
        var dot = word.IndexOf('.');
        return dot < 0 ? word : word[..dot];
    }

    private static void Add(HashSet<string> items, string word, string? value)
    {
        if (string.IsNullOrEmpty(value) || value == "false") return;
        // a zero is "not set" for a number; a user, a group or a name "0" is a choice
        if (value == "0" && word is not ("user" or "group_add" or "cpuset")) return;
        if (EngineDefaults.Any(d => d.Word == word && d.Value == value)) return;
        items.Add(word + "\t" + value);
    }

    private static string? Value(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Object or JsonValueKind.Array => v.GetRawText(),
        _ => null,
    };

    private static bool Empty(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => true,
        JsonValueKind.String => v.GetString()!.Length == 0,
        JsonValueKind.Number => v.GetRawText() == "0",
        JsonValueKind.Array => v.GetArrayLength() == 0,
        JsonValueKind.Object => !v.EnumerateObject().Any(),
        _ => false,
    };

    private static JsonElement Get(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v : default;

    private static string? Text(JsonElement o, string name) => Get(o, name) is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) } v ? Value(v) : null;

    private static IEnumerable<JsonElement> Items(JsonElement v) => v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static IEnumerable<JsonProperty> Properties(JsonElement v) => v.ValueKind == JsonValueKind.Object ? v.EnumerateObject() : [];

    private static string Capability(string name) => name.ToUpperInvariant() is var up && up.StartsWith("CAP_", StringComparison.Ordinal) ? up[4..] : up;

    private static string SecurityOption(string option)
    {
        if (option.StartsWith("no-new-privileges", StringComparison.Ordinal)) return "no-new-privileges=" + (option.EndsWith("false", StringComparison.Ordinal) ? "false" : "true");
        var at = option.IndexOfAny(['=', ':']);
        if (at < 0) return option;
        var (name, value) = (option[..at], option[(at + 1)..]);
        // a file names a profile of its own by its path, the engine says its content: both are "a profile of its own"
        return name + "=" + (name == "seccomp" && value is not ("unconfined" or "builtin") ? "profile" : value);
    }

    // the engine names the container it joins by its id, the file by its service
    private static string Joined(string value) => value.StartsWith("container:", StringComparison.Ordinal) || value.StartsWith("service:", StringComparison.Ordinal) ? "joined" : value;

    private static string Host(string entry)
    {
        var at = entry.IndexOf('=') is var eq and >= 0 ? eq : entry.IndexOf(':');
        return at < 0 ? entry : entry[..at] + "=" + entry[(at + 1)..];
    }

    private static void AddPlain(HashSet<string> items, string word, JsonElement v)
    {
        string Shape(string s) => word switch { "cap_add" or "cap_drop" => Capability(s), "security_opt" => SecurityOption(s), "extra_hosts" => Host(s), "pid" or "ipc" or "uts" => Joined(s), _ => s };
        if (v.ValueKind == JsonValueKind.Array) foreach (var one in v.EnumerateArray()) Add(items, word, Value(one) is { } s ? Shape(s) : null);
        else if (v.ValueKind == JsonValueKind.Object) foreach (var kv in v.EnumerateObject()) Add(items, word, word == "extra_hosts" ? kv.Name + "=" + Value(kv.Value) : kv.Name + "=" + Value(kv.Value));
        else if (Value(v) is { } s) Add(items, word, Shape(s));
    }

    private static void Words(HashSet<string> items, string word, JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0) items.Add(word + "\t" + string.Join('\u0001', v.EnumerateArray().Select(x => Value(x))));
        else if (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) items.Add(word + "\t" + s);
    }

    private static void Health(HashSet<string> items, JsonElement test, JsonElement interval, JsonElement timeout, JsonElement start, JsonElement startInterval, JsonElement retries)
    {
        Words(items, "healthcheck.test", test);
        foreach (var (name, v) in new[] { ("interval", interval), ("timeout", timeout), ("start_period", start), ("start_interval", startInterval) })
            if (v.ValueKind == JsonValueKind.Number) Add(items, "healthcheck." + name, v.GetRawText());
            else if (v.ValueKind == JsonValueKind.String) Add(items, "healthcheck." + name, Nanoseconds(v.GetString()!).ToString(CultureInfo.InvariantCulture));
        if (Value(retries) is { } n) Add(items, "healthcheck.retries", n);
    }

    private static long Nanoseconds(string span)
    {
        double total = 0;
        foreach (Match m in Span().Matches(span))
            total += double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * m.Groups[2].Value switch { "h" => 3_600e9, "m" => 60e9, "s" => 1e9, "ms" => 1e6, "us" => 1e3, _ => 1 };
        return (long)total;
    }

    private static string? Bytes(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var t = text.Trim().ToLowerInvariant().TrimEnd('b');
        var unit = t.Length > 0 && t[^1] is 'k' or 'm' or 'g' ? t[^1] : ' ';
        if (!double.TryParse(unit == ' ' ? t : t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return text;
        return ((long)(n * unit switch { 'k' => 1024d, 'm' => 1024d * 1024, 'g' => 1024d * 1024 * 1024, _ => 1d })).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// What a text made from a container does not say of it (<paramref name="service"/>: the service as the text renders): the words of its items the text lacks, its unknown fields, and aliases, fixed addresses and volume subpaths, which a rebuilt text
    /// never writes. <paramref name="logDefaults"/>: logging that is the engine's own.
    /// </summary>
    public static IReadOnlyList<string> Unsaid(JsonElement service, DockerApp.Adopt.RebuildService running, IReadOnlyList<IReadOnlySet<string>> logDefaults)
    {
        var said = OfFile(service, running.ImageTraits ?? new HashSet<string>());
        var words = WithoutDefaults(running.Traits ?? new HashSet<string>(), logDefaults).Where(i => !said.Contains(i)).Select(Word).ToList();
        words.AddRange(running.Unknown ?? []);
        if (running.Aliases is { Count: > 0 }) words.Add("aliases");
        if (running.Addresses is { Count: > 0 }) words.Add("fixed_address");
        if (running.Mounts.Any(m => m.Subpath is not null)) words.Add("subpath");
        return [.. words.Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>The items of an image's own settings: what a container has when its file says nothing.</summary>
    public static IReadOnlySet<string> OfImage(JsonElement image)
    {
        var items = new HashSet<string>(StringComparer.Ordinal);
        var config = Get(image, "Config");
        Words(items, "command", Get(config, "Cmd"));
        Words(items, "entrypoint", Get(config, "Entrypoint"));
        var h = Get(config, "Healthcheck");
        Health(items, Get(h, "Test"), Get(h, "Interval"), Get(h, "Timeout"), Get(h, "StartPeriod"), Get(h, "StartInterval"), Get(h, "Retries"));
        foreach (var (field, word) in new[] { ("User", "user"), ("WorkingDir", "working_dir"), ("StopSignal", "stop_signal") }) Add(items, word, Text(config, field));
        return items;
    }

    /// <summary>The items of a container from its inspect, and the names of the fields that are not known and not empty.</summary>
    public static (IReadOnlySet<string> Items, IReadOnlyList<string> Unknown) OfContainer(JsonElement container)
    {
        var items = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var shortId = Text(container, "Id") is { Length: >= 12 } id ? id[..12] : null;
        var memory = Text(Get(container, "HostConfig"), "Memory");
        foreach (var section in new[] { "HostConfig", "Config" })
            foreach (var field in Properties(Get(container, section)))
            {
                var (name, v) = (section + "." + field.Name, field.Value);
                switch (name)
                {
                    case var _ when Ignored.ContainsKey(name): break;
                    // limits of the disk are said as "asked": the engine's form of them is not the file's
                    case var _ when Plain.TryGetValue(name, out var word) && word == "blkio_config":
                        if (!Empty(v)) Add(items, word, "asked");
                        break;
                    case var _ when Plain.TryGetValue(name, out var word): AddPlain(items, word, v); break;
                    case "HostConfig.RestartPolicy":
                        var policy = Text(v, "Name");
                        Add(items, "restart", policy == "on-failure" && Text(v, "MaximumRetryCount") is { } max and not "0" ? policy + ":" + max : policy);
                        break;
                    case "HostConfig.LogConfig":
                        Add(items, "logging", Text(v, "Type") is { Length: > 0 } driver ? "driver=" + driver : null);
                        foreach (var option in Properties(Get(v, "Config"))) Add(items, "logging", option.Name + "=" + Value(option.Value));
                        break;
                    case "HostConfig.MemorySwap":
                        // twice the memory is what the engine gives when only a memory limit is set
                        if (Value(v) is { } swap && !(long.TryParse(memory, CultureInfo.InvariantCulture, out var m) && m > 0 && swap == (2 * m).ToString(CultureInfo.InvariantCulture))) Add(items, "memswap_limit", swap);
                        break;
                    case "HostConfig.Devices":
                        foreach (var d in Items(v)) Add(items, "devices", Text(d, "PathOnHost") + ":" + Text(d, "PathInContainer") + ":" + (Text(d, "CgroupPermissions") is { Length: > 0 } p ? p : "rwm"));
                        break;
                    case "HostConfig.DeviceRequests":
                        if (!Empty(v)) Add(items, "gpus", "asked");
                        break;
                    case "HostConfig.Tmpfs":
                        foreach (var t in Properties(v)) Add(items, "tmpfs", Value(t.Value) is { Length: > 0 } opts ? t.Name + ":" + opts : t.Name);
                        break;
                    case "HostConfig.Ulimits":
                        foreach (var u in Items(v)) Add(items, "ulimits", Text(u, "Name") + "=" + Text(u, "Soft") + ":" + Text(u, "Hard"));
                        break;
                    case "Config.Cmd": Words(items, "command", v); break;
                    case "Config.Entrypoint": Words(items, "entrypoint", v); break;
                    case "Config.Healthcheck": Health(items, Get(v, "Test"), Get(v, "Interval"), Get(v, "Timeout"), Get(v, "StartPeriod"), Get(v, "StartInterval"), Get(v, "Retries")); break;
                    case "Config.Hostname":
                        // on the host's network or another container's the engine gives that one's name by itself
                        var net = Text(Get(container, "HostConfig"), "NetworkMode") ?? "";
                        if (Value(v) is { } host && host != shortId && !(net == "host" || net.StartsWith("container:", StringComparison.Ordinal))) Add(items, "hostname", host);
                        break;
                    default:
                        if (!Empty(v)) unknown.Add(field.Name);
                        break;
                }
            }
        // the options of a mount that the list of mounts does not say
        foreach (var mount in Items(Get(Get(container, "HostConfig"), "Mounts")))
        {
            var target = Text(mount, "Target");
            if (Text(Get(mount, "VolumeOptions"), "NoCopy") == "true") Mount(items, target, "nocopy");
            if (!Empty(Get(Get(mount, "VolumeOptions"), "DriverConfig"))) Mount(items, target, "driver");
            Mount(items, target, Text(Get(mount, "BindOptions"), "Propagation"));
            if (Get(mount, "TmpfsOptions") is { ValueKind: JsonValueKind.Object } tmpfs && tmpfs.EnumerateObject().Any(o => !Empty(o.Value))) Mount(items, target, "tmpfs");
        }
        foreach (var bind in Items(Get(Get(container, "HostConfig"), "Binds")))
            if (Value(bind)?.Split(':') is { Length: 3 } parts) foreach (var option in parts[2].Split(',')) Mount(items, parts[1], option);
        // the engine switches the security label off by itself for a privileged container and one that shares the host's processes or memory
        if (items.Contains("privileged\ttrue") || items.Contains("pid\thost") || items.Contains("ipc\thost")) items.Remove("security_opt\tlabel=disable");
        return (items, [.. unknown.Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The items a service of a rendered file comes to: what it states, and for what it leaves unsaid what the image has (<paramref name="image"/>). A health check is stated field by field, and a stated entry point leaves the image's command out, as the
    /// engine does.
    /// </summary>
    public static IReadOnlySet<string> OfFile(JsonElement service, IReadOnlySet<string> image)
    {
        var items = new HashSet<string>(StringComparer.Ordinal);
        string? deployRestart = null;
        foreach (var field in Properties(service))
        {
            var (key, v) = (field.Name, field.Value);
            if (v.ValueKind == JsonValueKind.Null) continue;
            switch (key)
            {
                case "command" or "entrypoint": Words(items, key, v); break;
                case "healthcheck":
                    if (Text(v, "disable") == "true") items.Add("healthcheck.test\tNONE");
                    else Health(items, Get(v, "test"), Get(v, "interval"), Get(v, "timeout"), Get(v, "start_period"), Get(v, "start_interval"), Get(v, "retries"));
                    break;
                case "restart": Add(items, "restart", Value(v)); break;
                case "logging":
                    Add(items, "logging", Text(v, "driver") is { Length: > 0 } driver ? "driver=" + driver : null);
                    foreach (var option in Properties(Get(v, "options"))) Add(items, "logging", option.Name + "=" + Value(option.Value));
                    break;
                case "stop_grace_period": Add(items, key, v.ValueKind == JsonValueKind.String ? (Nanoseconds(v.GetString()!) / 1_000_000_000).ToString(CultureInfo.InvariantCulture) : Value(v)); break;
                case "mem_limit" or "memswap_limit" or "mem_reservation" or "shm_size": Add(items, key, Bytes(Value(v))); break;
                case "cpus": Add(items, key, double.TryParse(Value(v), NumberStyles.Float, CultureInfo.InvariantCulture, out var cpus) ? ((long)Math.Round(cpus * 1e9)).ToString(CultureInfo.InvariantCulture) : Value(v)); break;
                // the options of a mount (a rendered file writes every mount in the long form)
                case "volumes":
                    foreach (var mount in Items(v).Where(x => x.ValueKind == JsonValueKind.Object))
                    {
                        var target = Text(mount, "target");
                        if (Text(Get(mount, "volume"), "nocopy") == "true") Mount(items, target, "nocopy");
                        Mount(items, target, Text(Get(mount, "bind"), "propagation"));
                        if (Get(mount, "tmpfs") is { ValueKind: JsonValueKind.Object } sized && sized.EnumerateObject().Any(o => !Empty(o.Value))) Mount(items, target, "tmpfs");
                    }
                    break;
                case "extra_hosts" when v.ValueKind == JsonValueKind.Object:
                    foreach (var host in Properties(v))
                        foreach (var address in host.Value.ValueKind == JsonValueKind.Array ? Items(host.Value).ToList() : [host.Value]) Add(items, key, host.Name + "=" + Value(address));
                    break;
                case "tmpfs":
                    if (v.ValueKind == JsonValueKind.String) Add(items, key, v.GetString()); else foreach (var t in Items(v)) Add(items, key, Value(t));
                    break;
                case "devices":
                    foreach (var d in Items(v))
                    {
                        var (from, to, perm) = d.ValueKind == JsonValueKind.Object ? (Text(d, "source"), Text(d, "target"), Text(d, "permissions"))
                            : Value(d)!.Split(':') is var p ? (p[0], p.Length > 1 ? p[1] : p[0], p.Length > 2 ? p[2] : null) : (null, null, null);
                        // a device named by its kind (`vendor/class=name`) is asked of the engine like a graphics card
                        if (from?.Contains('=') == true) Add(items, "gpus", "asked"); else Add(items, "devices", from + ":" + (to ?? from) + ":" + (perm is { Length: > 0 } ? perm : "rwm"));
                    }
                    break;
                case "ulimits":
                    foreach (var u in Properties(v))
                        Add(items, "ulimits", u.Name + "=" + (u.Value.ValueKind == JsonValueKind.Object ? Text(u.Value, "soft") + ":" + Text(u.Value, "hard") : Value(u.Value) + ":" + Value(u.Value)));
                    break;
                case "sysctls" or "annotations" or "storage_opt" when v.ValueKind == JsonValueKind.Array:
                    foreach (var one in Items(v)) Add(items, key, Value(one));
                    break;
                case "gpus": Add(items, "gpus", "asked"); break;
                case "blkio_config": Add(items, "blkio_config", "asked"); break;
                case "deploy":
                    var resources = Get(v, "resources");
                    Add(items, "mem_limit", Bytes(Text(Get(resources, "limits"), "memory")));
                    Add(items, "pids_limit", Text(Get(resources, "limits"), "pids"));
                    if (double.TryParse(Text(Get(resources, "limits"), "cpus"), NumberStyles.Float, CultureInfo.InvariantCulture, out var limit)) Add(items, "cpus", ((long)Math.Round(limit * 1e9)).ToString(CultureInfo.InvariantCulture));
                    Add(items, "mem_reservation", Bytes(Text(Get(resources, "reservations"), "memory")));
                    if (!Empty(Get(Get(resources, "reservations"), "devices"))) Add(items, "gpus", "asked");
                    // the deploy block's restart rule takes the place of `restart`
                    if (Get(v, "restart_policy") is { ValueKind: JsonValueKind.Object } again)
                    {
                        var when = Text(again, "condition") switch { "none" or "no" => "no", "on-failure" => "on-failure", "unless-stopped" => "unless-stopped", _ => "always" };
                        items.RemoveWhere(i => i.StartsWith("restart\t", StringComparison.Ordinal));
                        deployRestart = when == "on-failure" && Text(again, "max_attempts") is { } tries and not "0" ? when + ":" + tries : when;
                    }
                    break;
                // compared elsewhere, or nothing a container keeps
                // compose's links become names on the network, and the files of env_file are settings, compared with the environment
                case "links" or "external_links" or "env_file": break;
                case "image" or "environment" or "labels" or "ports" or "networks" or "network_mode" or "depends_on" or "container_name" or "expose" or "pull_policy" or "profiles" or "extends" or "platform" or "scale" or "develop" or "attach" or "secrets" or "configs" or "post_start" or "pre_stop": break;
                default:
                    if (key.StartsWith("x-", StringComparison.Ordinal)) break;
                    AddPlain(items, key, v);
                    break;
            }
        }
        if (deployRestart is not null) { items.RemoveWhere(i => i.StartsWith("restart\t", StringComparison.Ordinal)); Add(items, "restart", deployRestart); }
        // twice the memory is what the engine gives anyway, so it says nothing on either side
        if (items.FirstOrDefault(i => i.StartsWith("mem_limit\t", StringComparison.Ordinal)) is { } limited && long.TryParse(limited[10..], CultureInfo.InvariantCulture, out var bytes)) items.Remove("memswap_limit\t" + (2 * bytes).ToString(CultureInfo.InvariantCulture));
        var stated = items.Select(i => i[..i.IndexOf('\t')]).ToHashSet(StringComparer.Ordinal);
        var disabled = items.Contains("healthcheck.test\tNONE");
        foreach (var item in image)
        {
            var key = item[..item.IndexOf('\t')];
            if (stated.Contains(key) || disabled && Word(item) == "healthcheck" || key == "command" && stated.Contains("entrypoint")) continue;
            items.Add(item);
        }
        return items;
    }
}
