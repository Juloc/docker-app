using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>One thing the check found: where (a service, a network, a volume, or "file") and which rule. <see cref="Family"/> is the rule without its variable part, the key of its text (<c>compose.&lt;family&gt;</c>, I18N-02).</summary>
public sealed record Finding(string Where, string Rule, StackException? Needs = null, bool OtherImage = false)
{
    public string Code => Where + ":" + Rule;

    public string Family => ComposeCheck.FamilyOf(Rule);
}

/// <summary>
/// The result of a check: what refuses the file, what only deserves a look, and what would refuse it but is allowed by an exception the owner granted (<see cref="Allowed"/>, decision 71). A refusal that has <see cref="Finding.Needs"/>
/// can be granted; the others cannot.
/// </summary>
public sealed record CheckResult(IReadOnlyList<Finding> Refusals, IReadOnlyList<Finding> Warnings, IReadOnlyList<Finding>? Allowed = null)
{
    public IReadOnlyList<Finding> Allowed { get; } = Allowed ?? [];

    public bool Ok => Refusals.Count == 0;
}

/// <summary>
/// What the check needs to know about the stack it looks at. <see cref="Reserved"/> are the names (stacks and projects) that a volume, a network or a container of this stack may not take; <see cref="Grants"/> the exceptions the
/// owner granted this stack (decision 71: each covers exactly what it names); <see cref="PathLink"/> how a symbolic link of a path is read (null: none is followed, <see cref="HostPath"/>); <see cref="ExternalAllowed"/> the networks and
/// volumes that may be external; <see cref="OwnNetworks"/> the named networks the stack may make and own (the catalog entry's <c>owns_networks</c>): exactly those names, not external, escape the rule that a reserved name's prefix is refused;
/// <see cref="Machine"/> what exists on the machine under the names the file asks for (null: the file alone is looked at, decision 209); <see cref="WayBack"/> the automatic way back after a bad update, where the rules of
/// decision 209 refuse only what hits a protected stack.
/// </summary>
public sealed record ComposeContext(
    string Stack,
    IReadOnlySet<string> Reserved,
    IReadOnlyList<StackException>? Grants = null,
    IReadOnlySet<string>? ExternalAllowed = null,
    IReadOnlySet<int>? ReservedPorts = null,
    Func<string, string?>? PathLink = null,
    IReadOnlySet<string>? OwnNetworks = null,
    MachineUse? Machine = null,
    bool WayBack = false)
{
    /// <summary>The stack that is the docker app itself: the only one that may mount the Docker socket (decision 66).</summary>
    public const string SelfStack = "docker-app";

    public static readonly IReadOnlySet<int> DefaultReservedPorts = new HashSet<int> { 22, 80, 443, 2375, 2376, 3000, 5432, 8104 };
    public static readonly IReadOnlySet<string> DefaultExternal = new HashSet<string> { "proxy" };

    /// <summary>The context of a stack: every protected and core stack and the app's own project are reserved, except the stack itself.</summary>
    public static ComposeContext For(string stack, IEnumerable<string> protectedNames, IReadOnlyList<StackException>? grants = null, IEnumerable<string>? ownNetworks = null, string? sharedDbNetwork = null) =>
        new(stack, new HashSet<string>(protectedNames.Concat(Core.Names).Append(SelfStack)).Where(n => n != stack).ToHashSet(), grants, PathLink: HostPath.Local, OwnNetworks: ownNetworks?.ToHashSet(),
            ExternalAllowed: sharedDbNetwork is { Length: > 0 } ? new HashSet<string>(DefaultExternal) { sharedDbNetwork } : null);
}

/// <summary>The core stacks of the machine (decisions 47 and 53): they are changed by a click, always guarded.</summary>
public static class Core
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string> { "caddy", "julos", "docker-app", "arr" };
}

/// <summary>
/// What a Compose file may do (the lint of the deployer, DEPLOY-TOOLS 3.4, and the refusals of the filter, moved to C#; decision 66). Pure: it reads the file as Compose renders it
/// (<c>docker compose config --format json --no-env-resolution</c>, so <c>env_file</c> and the variables are still there to be seen) and says <c>service:rule</c> for each rule it breaks. An ALLOW list: a service may use the keys named
/// here, with the values checked here, and nothing else. **No exception can allow:** <c>build</c>, <c>volumes_from</c>, <c>env_file</c>, joining another container's network, pid or ipc, a name of a reserved stack, an external network or volume that is
/// not listed, the networks host, none, bridge and default by name, a name that is not the stack's own, an alias or address on an external or another stack's network, a label of Compose or of the app, the Docker socket in any stack but the docker app's own unless the owner granted it. **Exceptions (decision 71):** a refusal of a folder of the host, a capability, a device, a security option, a published port, the host's network or the
/// Docker socket, a volume or network of another stack (decision 209), or joining a named external network (decision 118) is let through (and listed as allowed) only when a grant of the owner covers exactly it. Warnings (the file may still be deployed): a
/// port on every interface, an image without a fixed tag, a secret written into <c>environment</c>.
/// </summary>
public static partial class ComposeCheck
{
    private static readonly HashSet<string> ServiceKeys =
    [
        "image", "command", "entrypoint", "environment", "ports", "expose", "networks", "volumes", "restart", "healthcheck", "depends_on", "labels", "user", "working_dir", "logging", "mem_limit",
        "mem_reservation", "memswap_limit", "cpus", "deploy", "read_only", "tmpfs", "stop_grace_period", "stop_signal", "init", "extra_hosts", "group_add", "pull_policy", "pids_limit", "shm_size",
        "oom_score_adj", "hostname", "tty", "stdin_open", "profiles", "cap_drop",
    ];

    // keys that are allowed with a value check below
    private static readonly HashSet<string> CheckedKeys = ["network_mode", "container_name", "security_opt", "privileged", "pid", "ipc", "uts", "userns_mode", "cgroup", "cap_add", "devices", "device_cgroup_rules", "sysctls", "cgroup_parent"];
    private static readonly HashSet<string> HardKeys = ["build", "volumes_from", "env_file"];
    private static readonly HashSet<string> DeployKeys = ["resources", "restart_policy"], ResourceKeys = ["limits", "reservations"], ResourceValues = ["cpus", "memory"];
    private static readonly HashSet<string> NoNewPrivs = ["no-new-privileges", "no-new-privileges:true", "no-new-privileges=true"];
    private static readonly HashSet<string> NetworkKeys = ["name", "driver", "internal", "ipam", "labels", "external", "attachable", "enable_ipv6"];
    private static readonly HashSet<string> VolumeKeys = ["name", "driver", "labels", "external"];
    private static readonly HashSet<string> NeverNames = ["host", "none", "bridge", "default"];
    private static readonly HashSet<string> ExternalAttach = ["aliases", "ipv4_address", "ipv6_address", "link_local_ips"];
    private static readonly string[] LabelPrefixes = ["com.docker.", "io.julos."];

    /// <summary>The capabilities a container has anyway (Docker's default set): adding one of them changes nothing, adding any other is refused.</summary>
    private static readonly HashSet<string> DefaultCaps = ["CHOWN", "DAC_OVERRIDE", "FSETID", "FOWNER", "MKNOD", "NET_RAW", "SETGID", "SETUID", "SETFCAP", "SETPCAP", "NET_BIND_SERVICE", "SYS_CHROOT", "KILL", "AUDIT_WRITE"];

    [GeneratedRegex(@"(PASSWORD|SECRET|TOKEN|KEY)", RegexOptions.IgnoreCase)] private static partial Regex SecretName();
    [GeneratedRegex(@"(^|/)(postgres|mariadb|mysql|mongo|redis)\b", RegexOptions.IgnoreCase)] private static partial Regex DatabaseImage();
    [GeneratedRegex(@"\b(env_file|build|include|extends|volumes_from)\b")] private static partial Regex SourceWords();

    /// <summary>The rules that have a text of their own; any other rule is a variable one (<c>key_gpus</c>, <c>top_include</c>, <c>volume_labelz</c>) and has the text of its prefix.</summary>
    private static readonly HashSet<string> Known =
    [
        "label_reserved", "privileged", "pid_host", "ipc_host", "uts_host", "userns_mode_host", "cgroup_host", "network_mode_container", "network_mode_host", "network_mode_other", "container_name", "cap_add", "devices",
        "device_cgroup_rules", "sysctls", "cgroup_parent", "security_opt", "oom_score_adj", "pids_limit", "external_network_attach", "port_form", "host_ip", "port_low", "port_reserved", "port_unreadable", "volume_type", "docker_socket",
        "bind_mount", "root_with_bind", "variable_left", "service_name_shared", "network_shared_name", "volume_driver", "volume_of_reserved", "external_not_allowed", "network_driver", "network_name", "network_of_reserved", "secrets_from_host", "configs_from_host",
        "build", "volumes_from", "env_file", "port_all_interfaces", "image_unpinned", "secret_env",
        "source:build", "source:env_file", "source:include", "source:extends", "source:volumes_from", "source:quoted_key", "source:key_form",
        "hostname_shared", "container_name_shared", "alias_shared", "volume_foreign", "network_foreign",
        "takes_away",
    ];

    private static readonly HashSet<string> LetByWhatRuns = ["service_name_shared", "hostname_shared", "alias_shared", "container_name_shared", "external_network_attach", "network_mode_other", "volume_foreign", "network_foreign"];

    /// <summary>Whether a refusal may fall away once the version that runs is known (decision 209): only then is it worth reading.</summary>
    public static bool MayBeAlreadyDeclared(Finding refusal) => LetByWhatRuns.Contains(refusal.Rule);

    /// <summary>The key of the text of a rule: the rule itself, or its prefix for the rules that carry a name (<c>key_deploy</c>, <c>key</c>, <c>top</c>, <c>volume_field</c>, <c>network_field</c>).</summary>
    public static string FamilyOf(string rule) =>
        Known.Contains(rule) ? rule.Replace(':', '_')
        : rule.StartsWith("key_deploy_", StringComparison.Ordinal) ? "key_deploy"
        : rule.StartsWith("key_", StringComparison.Ordinal) ? "key"
        : rule.StartsWith("top_", StringComparison.Ordinal) ? "top"
        : rule.StartsWith("volume_", StringComparison.Ordinal) ? "volume_field"
        : rule.StartsWith("network_", StringComparison.Ordinal) ? "network_field"
        : "other";

    // ---- the reading of the JSON the way the rules see it (a missing, null, false, 0, empty value is "nothing")

    private static JsonElement? Get(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v : null;

    private static bool Truthy(JsonElement? e) => e is { } v && v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.String => v.GetString()!.Length > 0,
        JsonValueKind.Number => v.GetDouble() != 0,
        JsonValueKind.Array => v.GetArrayLength() > 0,
        JsonValueKind.Object => v.EnumerateObject().Any(),
        _ => false,
    };

    private static string Text(JsonElement? e) => e is not { } v ? "" : v.ValueKind switch { JsonValueKind.String => v.GetString()!, JsonValueKind.Null or JsonValueKind.Undefined => "", _ => v.GetRawText() };

    private static IEnumerable<JsonProperty> Props(JsonElement? e) => e is { ValueKind: JsonValueKind.Object } o ? o.EnumerateObject() : [];

    private static IEnumerable<JsonElement> Items(JsonElement? e) => e is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    private static readonly string[] SocketPaths = ["/var/run/docker.sock", "/run/docker.sock"];

    [GeneratedRegex(@"-\d+$")] private static partial Regex LooksLikeContainerName();

    /// <summary>Whether the path is a Docker socket or a folder that holds one (<c>/run</c>, <c>/var/run</c>, <c>/var</c>, <c>/</c>): mounting such a folder hands over the socket as well (GUARD-5).</summary>
    private static bool HoldsSocket(string path) => SocketPaths.Any(s => s == path || s.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal));

    /// <summary>The user id a <c>user</c> value names before the colon: <c>0</c>, <c>00</c> and <c>+0</c> are all root; null when it is a name or not a number.</summary>
    private static int? UserId(string user) => int.TryParse(user.Split(':')[0].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;

    private static string RealName(string key, JsonElement item, string stack) =>
        Truthy(Get(item, "name")) ? Text(Get(item, "name")) : Truthy(Get(item, "external")) ? key : stack + "_" + key;

    /// <summary>The network a <c>network_mode</c> names (not <c>host</c>, <c>bridge</c>, <c>none</c> or another container): Docker joins the network of that very name.</summary>
    private static string? CustomMode(JsonElement service)
    {
        var mode = Text(Get(service, "network_mode"));
        return mode.Length == 0 || mode is "host" or "bridge" or "none" || mode.Contains(':', StringComparison.Ordinal) ? null : mode;
    }

    /// <summary>A <c>network_mode</c> that is a network's name is joined by that very name on the machine, so it counts only when the file declares a network whose key AND real name are that word.</summary>
    private static string? ModeNetwork(JsonElement service, JsonElement? networks)
    {
        var mode = Text(Get(service, "network_mode"));
        if (mode.Length == 0 || mode is "host" or "bridge" or "none") return null;
        return Props(networks).Any(n => n.Name == mode && (Truthy(Get(n.Value, "name")) ? Text(Get(n.Value, "name")) : n.Name) == mode) ? mode : null;
    }

    private static string RealOf(JsonElement? items, string key, string stack) =>
        Props(items).Where(i => i.Name == key).Select(i => RealName(i.Name, i.Value, stack)).FirstOrDefault() ?? key;

    /// <summary>The names and addresses one network entry of a service asks for.</summary>
    private static IEnumerable<string> Attached(JsonElement entry) =>
        Items(Get(entry, "aliases")).Select(a => Text(a)).Concat(new[] { "ipv4_address", "ipv6_address" }.Select(f => Text(Get(entry, f))))
            .Concat(Items(Get(entry, "link_local_ips")).Select(a => Text(a))).Where(w => w.Length > 0);

    /// <summary>The real names a rendered file asks for (what has to be looked up on the machine before <see cref="Run"/>). Throws <see cref="JsonException"/> like <see cref="Run"/>.</summary>
    public static NamedResources Named(string configJson, string stack)
    {
        using var doc = JsonDocument.Parse(configJson);
        var config = doc.RootElement;
        var volumes = Get(config, "volumes");
        var mounted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var service in Props(Get(config, "services")))
            foreach (var vol in Items(Get(service.Value, "volumes")))
                if (vol.ValueKind == JsonValueKind.Object && Text(Get(vol, "type")) == "volume" && Text(Get(vol, "source")) is { Length: > 0 } source)
                    mounted.Add(RealOf(volumes, source, stack));
        var networks = Get(config, "networks");
        var modes = Props(Get(config, "services")).Select(s => CustomMode(s.Value)).OfType<string>().Where(m => Props(networks).Any(n => n.Name == m));
        return new(mounted, Props(networks).Select(n => RealName(n.Name, n.Value, stack)).Concat(modes).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>Adds to <paramref name="into"/> what a rendered file asks for, service by service (the version that runs: what it declares is not new).</summary>
    public static void Declare(string configJson, string stack, Declared into)
    {
        using var doc = JsonDocument.Parse(configJson);
        var config = doc.RootElement;
        var (volumes, networks) = (Get(config, "volumes"), Get(config, "networks"));
        foreach (var service in Props(Get(config, "services")))
        {
            var (name, svc) = (service.Name, service.Value);
            var joined = Props(Get(svc, "networks")).Select(n => (Real: RealOf(networks, n.Name, stack), Entry: n.Value)).ToList();
            // a network_mode with a name joins the network of that very name
            if (CustomMode(svc) is { } mode) joined.Add((mode, default));
            foreach (var (real, entry) in joined)
            {
                into.Network(real);
                foreach (var word in Attached(entry).Append(name).Append(Text(Get(svc, "hostname"))).Append(Text(Get(svc, "container_name"))).Where(w => w.Length > 0)) into.Word(name, real, word);
            }
            if (Text(Get(svc, "container_name")) is { Length: > 0 } fixedName) into.ContainerName(fixedName);
            foreach (var vol in Items(Get(svc, "volumes")))
                if (Text(Get(vol, "type")) == "volume" && Text(Get(vol, "source")) is { Length: > 0 } source) into.Volume(RealOf(volumes, source, stack));
        }
    }

    private static bool ReservedName(string name, IReadOnlySet<string> reserved) => reserved.Any(r => name == r || name.StartsWith(r + "_", StringComparison.Ordinal) || name.StartsWith(r + "-", StringComparison.Ordinal));

    /// <summary>A published port or a range as (low, high); null when there is none or the value is no number (then <paramref name="unreadable"/> is set).</summary>
    private static (int Low, int High)? PortRange(JsonElement? value, out bool unreadable)
    {
        unreadable = false;
        var text = Truthy(value) ? Text(value) : "";
        if (text.Length == 0) return null;
        var parts = text.Split('-', 2);
        var high = 0;
        if (int.TryParse(parts[0], out var low) && (parts.Length == 1 ? (high = low) == low : int.TryParse(parts[1], out high))) return (low, high);
        unreadable = true;
        return null;
    }

    /// <summary>
    /// The words of the file as written that must not hide in it: a comment or a value too (better a refusal than a hiding place). A quoted name is read as YAML means it first (<c>"\x65xtends"</c> is <c>extends</c>), and the words are looked
    /// for in what it means as well. A quoted key that needs an escape or a line break to be written is refused (<c>source:quoted_key</c>, <c>line N</c>), and so is a key that is a tag, an alias or a merge (<c>source:key_form</c>). The rendered file is checked as well; this is the second look.
    /// </summary>
    public static IReadOnlyList<Finding> Source(string composeText)
    {
        var scan = ComposeKeys.Read(composeText);
        var words = SourceWords().Matches(composeText).Select(m => m.Groups[1].Value)
            .Concat(scan.Scalars.SelectMany(q => SourceWords().Matches(q.Value).Select(m => m.Groups[1].Value)))
            .Distinct().Order(StringComparer.Ordinal).Select(w => new Finding("file", "source:" + w));
        var keys = scan.Scalars.Where(q => q.IsKey && (q.Escaped || q.Broken)).Select(q => new Finding("line" + q.Line, "source:quoted_key"))
            .Concat(scan.Keys.Select(k => new Finding("line" + k.Line, "source:key_form")));
        return [.. words, .. keys.Distinct()];
    }

    /// <summary>An image reference is pinned when it has a digest, or a tag that is not <c>latest</c>.</summary>
    public static bool Pinned(string reference)
    {
        if (reference.Contains("@sha256:", StringComparison.Ordinal)) return true;
        var last = reference[(reference.LastIndexOf('/') + 1)..];
        return last.Contains(':') && !last.EndsWith(":latest", StringComparison.Ordinal);
    }

    /// <summary>The image of every service that has one, as written.</summary>
    public static IReadOnlyDictionary<string, string> Images(string configJson)
    {
        using var doc = JsonDocument.Parse(configJson);
        return Props(Get(doc.RootElement, "services")).Where(s => Truthy(Get(s.Value, "image"))).ToDictionary(s => s.Name, s => Text(Get(s.Value, "image")));
    }

    public static bool HasDatabase(IEnumerable<string> images) => images.Any(i => DatabaseImage().IsMatch(i));

    /// <summary>
    /// Checks the rendered file. Throws <see cref="JsonException"/> for a text that is no JSON (the caller says <c>compose_unreadable</c>).
    /// </summary>
    public static CheckResult Run(string configJson, ComposeContext ctx)
    {
        using var doc = JsonDocument.Parse(configJson);
        var config = doc.RootElement;
        var grants = ctx.Grants ?? [];
        var link = ctx.PathLink;
        var external = ctx.ExternalAllowed ?? ComposeContext.DefaultExternal;
        var reservedPorts = ctx.ReservedPorts ?? ComposeContext.DefaultReservedPorts;
        var broken = new HashSet<Finding>();
        var warnings = new HashSet<Finding>();
        var allowed = new HashSet<Finding>();

        // false when an exception of the owner covers it (it goes to the list of what is allowed), true when it refuses the file; a refusal that needs nothing grantable cannot be allowed
        // an exception belongs to the image it was given for (decision 180): what a service needs carries the repository of that service's image; OtherImage says the same exception is granted, but for another image
        string? serviceImage = null;
        bool Bad(string where, string rule, StackException? needs = null, bool hard = false)
        {
            if (needs is not null && needs.Image is null && serviceImage is not null) needs = needs with { Image = serviceImage };
            var finding = new Finding(where, rule, needs);
            if (!hard && needs is not null && grants.Any(g => Covers(g, needs, link))) { allowed.Add(finding); return false; }
            if (!hard && needs is not null && grants.Any(g => Covers(g with { Image = needs.Image }, needs, link))) finding = finding with { OtherImage = true };
            broken.Add(finding);
            return true;
        }

        // what a network needs is given for the images of the services that use it: one need for each repository
        void BadNetwork(string key, string rule, StackException? needs, bool hard)
        {
            var users = needs is null ? [] : Props(Get(config, "services")).Where(sv => Props(Get(sv.Value, "networks")).Any(n => n.Name == key) && Truthy(Get(sv.Value, "image"))).Select(sv => ImageRepo.Of(Text(Get(sv.Value, "image")))).Distinct(StringComparer.Ordinal).ToList();
            if (users.Count == 0) { Bad(key, rule, needs, hard); return; }
            foreach (var repo in users) { serviceImage = repo; Bad(key, rule, needs, hard); }
            serviceImage = null;
        }

        // `config` is rendered with --no-env-resolution, so a `$` left in a value that the rules compare as text is resolved only at `up`, from the .env file, after the check (GUARD-1): refused for every value a rule reads as text
        void NoVariable(string where, string? value)
        {
            if (value is not null && value.Contains('$', StringComparison.Ordinal)) Bad(where, "variable_left", hard: true);
        }

        void Labels(string where, JsonElement? item)
        {
            if (Props(Get(item ?? default, "labels")).Any(l => LabelPrefixes.Any(p => l.Name.StartsWith(p, StringComparison.Ordinal)))) Bad(where, "label_reserved", hard: true);
        }

        if (config.ValueKind != JsonValueKind.Object) { broken.Add(new Finding("file", "top_not_an_object")); return Done(broken, warnings, allowed); }
        foreach (var key in Props(config))
            if (key.Name is not ("name" or "services" or "networks" or "volumes" or "secrets" or "configs") && !key.Name.StartsWith("x-", StringComparison.Ordinal)) Bad("file", "top_" + key.Name, hard: true);
        var networks = Get(config, "networks");
        // a network is shared when it is external or, whatever its key, has the name of a listed external one (GUARD-3: `name: proxy` would join the real `proxy`)
        var externalNets = Props(networks).Where(n => Truthy(Get(n.Value, "external")) || external.Contains(Truthy(Get(n.Value, "name")) ? Text(Get(n.Value, "name")) : n.Name)).Select(n => n.Name).ToHashSet();
        // Decision 209. A network is open when it is external, listed or another stack's, and shared when it is open or another stack's container is on it. The new rules never refuse what the stack asks for already
        // (`before`: every version of it that ran, and its containers), unless a reserved name or a protected stack is hit. Networks are meant by their real names here.
        var machine = ctx.Machine;
        var before = ctx.WayBack ? Declared.Everything() : machine?.Before ?? new Declared();
        var realOf = Props(networks).ToDictionary(n => n.Name, n => RealName(n.Name, n.Value, ctx.Stack), StringComparer.Ordinal);
        var modes = Props(Get(config, "services")).Select(s => CustomMode(s.Value)).OfType<string>().Where(realOf.ContainsKey).ToHashSet(StringComparer.Ordinal);
        var found = realOf.Values.Concat(modes).Distinct(StringComparer.Ordinal).ToDictionary(r => r, r => machine?.Networks.GetValueOrDefault(r), StringComparer.Ordinal);
        var openNets = externalNets.Select(k => realOf[k]).Concat(modes.Where(external.Contains))
            .Concat(found.Where(n => ctx.OwnNetworks?.Contains(n.Key) != true && n.Value?.OfAnother(ctx.Stack, before.HasNetwork(n.Key)) == true).Select(n => n.Key)).ToHashSet(StringComparer.Ordinal);
        var sharedNets = openNets.Concat(found.Where(n => n.Value?.UsedByOthers(ctx.Stack) == true).Select(n => n.Key)).ToHashSet(StringComparer.Ordinal);
        var serviceNames = Props(Get(config, "services")).Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // the networks a service is on: its `networks`, and the one a network_mode names when the file declares a network of that key
        IEnumerable<string> Joined(JsonElement svc) => Props(Get(svc, "networks")).Select(n => realOf.GetValueOrDefault(n.Name) ?? n.Name).Concat(CustomMode(svc) is { } m && modes.Contains(m) ? [m] : []);
        bool Reserved(string word) => ReservedName(word.ToLowerInvariant(), ctx.Reserved);
        bool OtherStack(string word) => machine?.Stacks?.Contains(word) == true && !word.Equals(ctx.Stack, StringComparison.OrdinalIgnoreCase);
        IEnumerable<Neighbor> On(string net) => found.GetValueOrDefault(net)?.Neighbors ?? [];
        bool New(string net, string word) => !before.HasWord(net, word);
        // a reserved name hits a protected stack where one can hear it (an open network, or one a protected stack is on); elsewhere only a new one is refused
        bool HitsReserved(string net, string word) =>
            Reserved(word) && (openNets.Contains(net) || On(net).Any(n => n.Stack is not null && ctx.Reserved.Contains(n.Stack)) || New(net, word));
        // a name of this network or of a stack that is another's: refused when new, and always when the other is a protected stack
        bool Anothers(string net, string word) =>
            On(net).Any(n => n.Stack is not null && ctx.Reserved.Contains(n.Stack) && n.Names.Contains(word))
            || New(net, word) && (OtherStack(word) || On(net).Any(n => n.Names.Contains(word)));
        // the same for a service's name, which many stacks share (`app`, `db`): only another's OWN names count, never its service names
        bool TakesName(string net, string service) =>
            On(net).Any(n => n.Stack is not null && ctx.Reserved.Contains(n.Stack) && n.OwnNames.Contains(service))
            || New(net, service) && (OtherStack(service) || On(net).Any(n => n.OwnNames.Contains(service)));

        foreach (var service in Props(Get(config, "services")))
        {
            var (name, svc) = (service.Name, service.Value);
            serviceImage = Truthy(Get(svc, "image")) ? ImageRepo.Of(Text(Get(svc, "image"))) : null;
            foreach (var key in Props(svc))
            {
                if (HardKeys.Contains(key.Name)) Bad(name, key.Name, hard: true);
                else if (!ServiceKeys.Contains(key.Name) && !CheckedKeys.Contains(key.Name) && !key.Name.StartsWith("x-", StringComparison.Ordinal)) Bad(name, "key_" + key.Name);
            }
            Labels(name, svc);
            NoVariable(name, Text(Get(svc, "user")));
            NoVariable(name, Text(Get(svc, "network_mode")));
            NoVariable(name, Text(Get(svc, "container_name")));
            var shared = Joined(svc).Where(sharedNets.Contains).ToList();
            // GUARD-2: on a shared network a service name is an alias that Docker's DNS answers next to the real container `<app>-<service>-1`. On an external network the file asks for, that rule stands as it was
            var looksTaken = ReservedName(name, ctx.Reserved) || !name.StartsWith(ctx.Stack + "-", StringComparison.Ordinal) && LooksLikeContainerName().IsMatch(name);
            if (looksTaken && Props(Get(svc, "networks")).Any(n => externalNets.Contains(n.Name))
                || shared.Any(net => openNets.Contains(net) && looksTaken && New(net, name) || HitsReserved(net, name) || TakesName(net, name)))
                Bad(name, "service_name_shared", hard: true);
            // the host name is a name on the network too: a reserved one never, a new one not when it is another's (or cannot be read)
            if (Truthy(Get(svc, "hostname")) && Text(Get(svc, "hostname")) is var host && !host.Equals(name, StringComparison.OrdinalIgnoreCase)
                && shared.Any(net => HitsReserved(net, host) || host.Contains('$', StringComparison.Ordinal) && New(net, host) || Anothers(net, host)))
                Bad(name, "hostname_shared", hard: true);
            if (Truthy(Get(svc, "privileged"))) Bad(name, "privileged");
            foreach (var field in new[] { "pid", "ipc", "uts", "userns_mode", "cgroup" })
                if (Truthy(Get(svc, field))) Bad(name, field + "_host", hard: Text(Get(svc, field)).StartsWith("container:", StringComparison.Ordinal) || Text(Get(svc, field)).StartsWith("service:", StringComparison.Ordinal));   // every value but "absent": host, a container, a service, even "private"
            if (Truthy(Get(svc, "network_mode")))
            {
                var mode = Text(Get(svc, "network_mode"));
                if (mode.StartsWith("container:", StringComparison.Ordinal) || mode.StartsWith("service:", StringComparison.Ordinal)) Bad(name, "network_mode_container", hard: true);
                else if (mode == "host") Bad(name, "network_mode_host", new StackException("network_mode", "host"));
                else if (mode is not ("bridge" or "none") && ModeNetwork(svc, networks) is null && !(Props(networks).Any(n => n.Name == mode) && !Reserved(mode) && before.Joins(name, mode))) Bad(name, "network_mode_other");
            }
            if (Truthy(Get(svc, "container_name")))
            {
                // grantable (decision 80) unless the name belongs to a protected or core stack or to the app itself: then no exception can allow it
                var fixedName = Text(Get(svc, "container_name"));
                var reserved = Reserved(fixedName);
                Bad(name, "container_name", reserved ? null : new StackException("container_name", fixedName), hard: reserved);
                if (!reserved && !fixedName.Equals(name, StringComparison.OrdinalIgnoreCase) && Joined(svc).Where(sharedNets.Contains).Any(net =>
                        On(net).Any(n => n.Stack is not null && ctx.Reserved.Contains(n.Stack) && n.Names.Contains(fixedName))
                        || !before.HasContainerName(fixedName) && (OtherStack(fixedName) || On(net).Any(n => n.Names.Contains(fixedName)))))
                    Bad(name, "container_name_shared", hard: true);
            }
            foreach (var field in new[] { "device_cgroup_rules", "sysctls", "cgroup_parent" })
                if (Truthy(Get(svc, field))) Bad(name, field);
            if (Truthy(Get(svc, "devices")))
            {
                var devices = Items(Get(svc, "devices")).ToList();
                if (devices.Count == 0) Bad(name, "devices");
                foreach (var d in devices)
                {
                    var source = d.ValueKind == JsonValueKind.Object ? Text(Get(d, "source")) : Text(d).Split(':')[0];
                    NoVariable(name, source);
                    Bad(name, "devices", HostPath.Normalise(source, link) is { } device ? new StackException("device", device) : null);
                }
            }
            // cap_add outside the capabilities a container has anyway: one finding for each
            foreach (var cap in Items(Get(svc, "cap_add")).Select(c => Text(c).ToUpperInvariant().Replace("CAP_", "", StringComparison.Ordinal)).Where(c => !DefaultCaps.Contains(c)).Distinct())
                Bad(name, "cap_add", new StackException("cap_add", cap));
            foreach (var option in Items(Get(svc, "security_opt")).Select(o => Text(o)).Where(o => !NoNewPrivs.Contains(o)).Distinct())
                Bad(name, "security_opt", new StackException("security_opt", option));
            if (Get(svc, "oom_score_adj") is { ValueKind: JsonValueKind.Number } oom && oom.TryGetInt64(out var adj) && adj < 0) Bad(name, "oom_score_adj");
            if (Get(svc, "pids_limit") is { } pids && !(pids.ValueKind == JsonValueKind.Number && pids.TryGetInt64(out var pl) && pl > 0)) Bad(name, "pids_limit");
            var deploy = Get(svc, "deploy");
            foreach (var key in Props(deploy))
                if (!DeployKeys.Contains(key.Name)) Bad(name, "key_deploy_" + key.Name);
            foreach (var kind in Props(Get(deploy ?? default, "resources")))
            {
                if (!ResourceKeys.Contains(kind.Name)) { Bad(name, "key_deploy_resources_" + kind.Name); continue; }
                foreach (var key in Props(kind.Value))
                    if (!ResourceValues.Contains(key.Name)) Bad(name, "key_deploy_" + kind.Name + "_" + key.Name);
            }
            foreach (var net in Props(Get(svc, "networks")))
            {
                var real = realOf.GetValueOrDefault(net.Name) ?? net.Name;
                var asks = Props(net.Value).Any(k => ExternalAttach.Contains(k.Name));
                // on an external network never; on another stack's network what the stack has there already stays
                if (asks && (externalNets.Contains(net.Name) || openNets.Contains(real) && Attached(net.Value).Any(w => Reserved(w) || New(real, w))))
                    Bad(name, "external_network_attach", hard: true);
                else if (sharedNets.Contains(real) && Items(Get(net.Value, "aliases")).Select(a => Text(a)).Any(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase) && (HitsReserved(real, a) || Anothers(real, a))))
                    Bad(name, "alias_shared", hard: true);
            }

            foreach (var port in Items(Get(svc, "ports")))
            {
                if (port.ValueKind != JsonValueKind.Object) { Bad(name, "port_form"); continue; }
                var hostIp = Get(port, "host_ip") is { ValueKind: JsonValueKind.String } h ? h.GetString()! : "";
                var published = Get(port, "published");
                var span = PortRange(published, out var unreadable);
                if (unreadable) Bad(name, "port_unreadable");
                if (hostIp is "" or "0.0.0.0" or "::") { if (span is not null) warnings.Add(new Finding(name, "port_all_interfaces")); }
                else if (hostIp != "127.0.0.1") Bad(name, "host_ip");
                if (span is { } s)
                    foreach (var n in new SortedSet<int>(new[] { s.Low, s.High }.Concat(reservedPorts.Where(r => s.Low <= r && r <= s.High))))
                        if (n < 1024 || reservedPorts.Contains(n)) Bad(name, reservedPorts.Contains(n) ? "port_reserved" : "port_low", new StackException("port", n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            var hasBind = false;
            foreach (var vol in Items(Get(svc, "volumes")))
            {
                var type = vol.ValueKind == JsonValueKind.Object ? Text(Get(vol, "type")) : "";
                if (type is not ("bind" or "volume" or "tmpfs")) { Bad(name, "volume_type"); continue; }
                NoVariable(name, Text(Get(vol, "source")));
                // a named volume that exists and is another stack's (decision 209): what an exception can allow is exactly what a folder of the host needs, this volume's folder at this place
                if (type == "volume" && Text(Get(vol, "source")) is { Length: > 0 } used && machine is { } world)
                {
                    var real = Props(Get(config, "volumes")).Where(v => v.Name == used).Select(v => RealName(v.Name, v.Value, ctx.Stack)).FirstOrDefault() ?? used;
                    if (!external.Contains(real) && !before.HasVolume(real) && world.Volumes.GetValueOrDefault(real) is { } use && use.ForeignTo(ctx.Stack))
                    {
                        var folderOf = HostPath.Normalise(use.Path ?? "/var/lib/docker/volumes/" + real + "/_data", link);
                        var at = HostPath.Lexical(Text(Get(vol, "target")));
                        Bad(used, "volume_foreign", folderOf is null || at is null ? null : new StackException("bind_mount", folderOf, at, Truthy(Get(vol, "read_only"))));
                    }
                }
                if (type != "bind") continue;
                var src = Text(Get(vol, "source"));
                var plain = HostPath.Normalise(src, link);
                var inside = HostPath.Lexical(Text(Get(vol, "target")));
                var readOnly = Truthy(Get(vol, "read_only"));
                // the socket: only the docker app's own stack holds it by itself; in another stack it needs the exception "socket"; any other host path needs the exception "bind_mount" (the folder, its path in the container, read only or not)
                var lexical = HostPath.Lexical(src);
                var named = (plain ?? src).TrimEnd('/').EndsWith("docker.sock", StringComparison.Ordinal) || src.TrimEnd('/').EndsWith("docker.sock", StringComparison.Ordinal);
                var folder = new[] { plain, lexical }.Any(p => p is not null && HoldsSocket(p));
                if (named || folder)
                {
                    // the docker app's own stack holds exactly the socket by itself (GUARD-8); any other path of that name, and any folder that holds the socket (GUARD-5, no grant can allow it), is the socket's refusal
                    var exact = new[] { plain, lexical }.Any(p => p is not null && SocketPaths.Contains(p));
                    if (ctx.Stack == ComposeContext.SelfStack && exact) hasBind = true;
                    else if (Bad(name, "docker_socket", plain is null ? null : new StackException("socket", plain), hard: folder && !exact)) hasBind = true;
                }
                else if (Bad(name, "bind_mount", plain is null || inside is null ? null : new StackException("bind_mount", plain, inside, readOnly))) hasBind = true;
            }
            if (hasBind && (UserId(Text(Get(svc, "user"))) == 0 || Text(Get(svc, "user")).Split(':')[0].Trim() == "root")) Bad(name, "root_with_bind");   // GUARD-6: `00` and `+0` are uid 0 as well

            // warnings: the file may still be deployed
            if (Truthy(Get(svc, "image")) && !Pinned(Text(Get(svc, "image")))) warnings.Add(new Finding(name, "image_unpinned"));
            foreach (var key in InlineSecrets(Get(svc, "environment"))) warnings.Add(new Finding(name + ":" + key, "secret_env"));
        }
        serviceImage = null;

        foreach (var volume in Props(Get(config, "volumes")))
        {
            var (key, item) = (volume.Name, volume.Value);
            foreach (var field in Props(item))
                if (!VolumeKeys.Contains(field.Name)) Bad(key, "volume_" + field.Name, hard: true);
            if (Truthy(Get(item, "driver")) && Text(Get(item, "driver")) != "local") Bad(key, "volume_driver", hard: true);
            var vname = Truthy(Get(item, "name")) ? Text(Get(item, "name")) : key;
            NoVariable(key, vname);
            if (ReservedName(vname, ctx.Reserved)) Bad(key, "volume_of_reserved", hard: true);
            if (Truthy(Get(item, "external")) && !external.Contains(vname)) Bad(key, "external_not_allowed", hard: true);
            Labels(key, item);
        }

        foreach (var network in Props(networks))
        {
            var (key, item) = (network.Name, network.Value);
            foreach (var field in Props(item))
                if (!NetworkKeys.Contains(field.Name)) Bad(key, "network_" + field.Name, hard: true);
            if (Truthy(Get(item, "driver")) && Text(Get(item, "driver")) != "bridge") Bad(key, "network_driver", hard: true);
            var nname = Truthy(Get(item, "name")) ? Text(Get(item, "name")) : key;
            NoVariable(key, nname);
            if (!Truthy(Get(item, "external")) && external.Contains(nname) && !NeverNames.Contains(nname) && !ReservedName(nname, ctx.Reserved)) Bad(key, "network_shared_name", hard: true);
            // Compose renders the stack's own default network as `default` with the name `<project>_default` (seen with Compose 5.8): that one is the stack's, any other use of the words is refused
            var ownDefault = key == "default" && !Truthy(Get(item, "external")) && (nname == "default" || nname == Text(Get(config, "name")) + "_default");
            if ((NeverNames.Contains(nname) || NeverNames.Contains(key)) && !ownDefault) Bad(key, "network_name", hard: true);
            // an external network that is on the list (the shared `proxy`) is joined, not made: it is no way into a protected stack's own network (decision 80)
            var joined = Truthy(Get(item, "external")) && external.Contains(nname);
            // joining a named, existing external network can be granted by a person (decision 118, kind "network"): it lets exactly that one network through. host, none, bridge, default and the docker app's own networks never; an alias or an address on it never (external_network_attach)
            var joinNeed = Truthy(Get(item, "external")) && !NeverNames.Contains(key) && NetworkGrantable(nname) ? new StackException("network", nname) : null;
            var owns = !Truthy(Get(item, "external")) && ctx.OwnNetworks is { } mine && mine.Contains(nname);
            if (!joined && !owns && ReservedName(nname, ctx.Reserved)) BadNetwork(key, "network_of_reserved", joinNeed, joinNeed is null);
            if (Truthy(Get(item, "external")) && !external.Contains(nname)) BadNetwork(key, "external_not_allowed", joinNeed, joinNeed is null);
            // a network that is not said to be external but exists as another stack's (decision 209): the same exception "network" as for an external one (which the rule above already asks of an external one)
            if (!Truthy(Get(item, "external")) && !external.Contains(nname) && !owns && !ReservedName(nname, ctx.Reserved) && !before.HasNetwork(RealName(key, item, ctx.Stack))
                && machine?.Networks.GetValueOrDefault(RealName(key, item, ctx.Stack)) is { } there && there.ForeignTo(ctx.Stack))
            {
                var real = RealName(key, item, ctx.Stack);
                var need = !NeverNames.Contains(key) && NetworkGrantable(real) ? new StackException("network", real) : null;
                BadNetwork(key, "network_foreign", need, need is null);
            }
            Labels(key, item);
        }

        foreach (var section in new[] { "secrets", "configs" })
            foreach (var item in Props(Get(config, section)))
                if (item.Value.ValueKind == JsonValueKind.Object && (Truthy(Get(item.Value, "file")) || Truthy(Get(item.Value, "environment")))) Bad(item.Name, section + "_from_host");

        return Done(broken, warnings, allowed);
    }

    /// <summary>Whether a network of this name may be joined by an exception (decision 118): any named network but host, none, bridge, default, and the docker app's own networks (its project name and what starts with it).</summary>
    public static bool NetworkGrantable(string name) =>
        name.Length > 0 && !NeverNames.Contains(name) && name != ComposeContext.SelfStack
        && !name.StartsWith(ComposeContext.SelfStack + "_", StringComparison.Ordinal) && !name.StartsWith(ComposeContext.SelfStack + "-", StringComparison.Ordinal);

    /// <summary>The reserved name (a core or protected stack, by its name) that a network, volume or container name belongs to, or null: for the question page that names whose network a grant would let a stack join.</summary>
    public static string? ReservedOwner(string name, IReadOnlySet<string> reserved) =>
        reserved.Where(r => name == r || name.StartsWith(r + "_", StringComparison.Ordinal) || name.StartsWith(r + "-", StringComparison.Ordinal)).OrderByDescending(r => r.Length).FirstOrDefault();

    private static CheckResult Done(HashSet<Finding> broken, HashSet<Finding> warnings, HashSet<Finding> allowed) =>
        new([.. broken.OrderBy(f => f.Code, StringComparer.Ordinal).ThenBy(f => f.Needs?.Short, StringComparer.Ordinal)], [.. warnings.OrderBy(f => f.Code, StringComparer.Ordinal)],
            [.. allowed.OrderBy(f => f.Code, StringComparer.Ordinal).ThenBy(f => f.Needs?.Short, StringComparer.Ordinal)]);

    /// <summary>
    /// Does this grant cover this use? Exactly, never by a prefix: a folder is covered by the same folder (both made plain, links followed as far as <paramref name="link"/> sees them) with the same path in the container, or, when the owner said
    /// "and below", by a folder inside it (any path in the container); a read-write use is not covered by a read-only grant, a read-only use is covered by either. Any other kind is covered by the same value. Always only for the same image repository (decision 180): a grant for another repository, or for none, covers nothing.
    /// </summary>
    public static bool Covers(StackException grant, StackException need, Func<string, string?>? link = null)
    {
        if (grant.Kind != need.Kind || !string.Equals(grant.Image, need.Image, StringComparison.Ordinal)) return false;
        switch (need.Kind)
        {
            case "bind_mount":
                if (grant.ReadOnly && !need.ReadOnly) return false;
                if (HostPath.Normalise(grant.Value, link) is not { } held || HostPath.Normalise(need.Value, link) is not { } used) return false;
                if (grant.Below) return held != "/" && (used == held || used.StartsWith(held + "/", StringComparison.Ordinal));
                return used == held && grant.Target is { } t && need.Target is { } n && HostPath.Lexical(t) is { } gt && HostPath.Lexical(n) == gt;
            case "device":
            case "socket":
                return HostPath.Normalise(grant.Value, link) is { } g && g == HostPath.Normalise(need.Value, link);
            case "cap_add":
                return string.Equals(grant.Value, need.Value, StringComparison.Ordinal);
            default:
                return grant.Value == need.Value;
        }
    }

    /// <summary>The names in <c>environment</c> that look like a secret and carry a value written into the file (not a reference like <c>${NAME}</c> to the .env file, not a name ending <c>_FILE</c>).</summary>
    private static IEnumerable<string> InlineSecrets(JsonElement? env)
    {
        IEnumerable<(string Key, string? Value)> pairs = env is { ValueKind: JsonValueKind.Object } o
            ? o.EnumerateObject().Select(p => (p.Name, p.Value.ValueKind == JsonValueKind.Null ? null : Text(p.Value)))
            : Items(env).Select(e => Text(e)).Select(t => t.Split('=', 2)).Select(p => (p[0], p.Length > 1 ? p[1] : null));
        return pairs.Where(p => SecretName().IsMatch(p.Key) && !p.Key.EndsWith("_FILE", StringComparison.Ordinal) && p.Value is { Length: > 0 } v && !v.StartsWith('$')).Select(p => p.Key).Distinct();
    }
}
