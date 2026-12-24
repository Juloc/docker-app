using System.Text;
using System.Text.RegularExpressions;
using DockerApp.Actions;
using DockerApp.Machine;
using DockerApp.Networks;

namespace DockerApp.Install;

/// <summary>
/// The rules of an install, pure (decision 73): what text a catalog entry becomes, which settings the app gets, which address words are allowed, which steps there are and in which order a rollback undoes what the job made. Nothing here
/// touches the machine, the database or the network.
/// </summary>
public static partial class InstallRules
{
    public static readonly string[] CatalogSteps = ["catalog", "database", "stack", "check", "start", "address"];
    public static readonly string[] ReinstallSteps = ["catalog", "stack", "start", "address"];
    public static readonly string[] ForeignSteps = ["stack", "check", "start"];
    public static readonly string[] SourceSteps = ["entry", "oidc", "stack", "check", "start", "address"];
    public static readonly string[] SourceReinstallSteps = ["entry", "oidc", "stack", "start", "address"];
    public static readonly string[] ConnectSteps = ["address", "link", "restart"];
    public static readonly string[] UninstallSteps = ["address", "stop", "forget"];

    /// <summary>The codes a page of an install may show as a reason: each has a text <c>err.&lt;code&gt;</c>. Any other word (a refusal of Caddy in its own words) is shown as <c>install_failed</c>: a text key that does not exist would stop the page.</summary>
    public static readonly string[] KnownCodes =
    [
        "exists", "data_left", "no_version", "own_changes", "not_newer", "database_major", "not_confirmed", "catalog_unavailable", "install_busy", "install_audit", "no_question", "not_found", "not_installed", "no_backup_dir", "link_failed", "link_no_place", "failed", "unreachable", "caddy_not_connected", "caddy_unreachable", "caddy_unauthorized", "caddy_rate_limited",
        "caddy_bad_answer", "caddy_failed", "caddy_refused", "install_failed", "compose_unavailable", "compose_unreadable", "deploy_busy", "deploy_audit", "deploy_failed", "protected", "no_baseline", "unpinned", "not_healthy",
        "no_space", "nothing_to_do", "unsafe_compose", "no_health", "tool_failed", "not_running", "self_update_by_core_program", "db_exists", "db_failed", "db_not_configured", "db_setting", "person_only", "invalid", "too_many", "ai_off", "ai_unavailable",
        "ai_limit", "ai_used_up", "ai_failed", "timeout", "system_app", "no_address_range",
        // taking a running stack into the store (decision 117)
        "net_unknown", "self", "not_in_catalog", "unreachable_file", "already_store", "database_take_over", "volume_missing", "env_missing", "failed_way_back", "confirm_take_over", "copy_failed", "disk_full", "self_stop", "docker_unavailable", "stop_failed", "host_taken",
        // the install of an entry of a source (decision 184)
        "needs_hub_link", "needs_address", "needs_input", "entry_unfit", "hub_unreachable", "hub_bad_answer",
        // the hub's sign-in door refuses with its own word (decision 186)
        "link_unauthorized", "link_request_too_large", "link_bad_request", "link_bad_origin", "link_not_in_catalog", "link_not_foreign", "link_own_origin", "link_taken_origin", "link_taken_app", "link_install_off", "link_too_many", "link_origin_changed",
    ];

    public static string ErrKey(string? code) => "err." + (code is not null && KnownCodes.Contains(code) ? code : "install_failed");

    /// <summary>The place the image's name stands in the entry's Compose text.</summary>
    public const string ImageWord = "{{image}}";

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?){1,6}\z")] private static partial Regex HostPattern();

    /// <summary>A full host name in lower case, with at least one dot, no port, no wildcard, at most 253 characters (what Caddy takes as a name).</summary>
    public static bool IsHost(string? host) => host is { Length: <= 253 } && HostPattern().IsMatch(host);

    /// <summary>A form field left empty (no field is shown when Caddy is not connected) means no answer: null, never the empty word that the check refuses (F29).</summary>
    public static string? Asked(string? field) => string.IsNullOrWhiteSpace(field) ? null : field.Trim();

    /// <summary>The way an app is reached: what the job is asked for, else what the stack keeps (decision 190), else the catalog entry's.</summary>
    public static string Reach(string? asked, string? stored, CatalogInstall entry) => asked is "home" or "internet" ? asked : stored is "home" or "internet" ? stored : entry.Reach;

    /// <summary>Protection by the proxy's sign-in is for an address on the internet only; a home address is never protected.</summary>
    public static bool IsProtected(bool? asked, string reach, CatalogInstall entry) => reach == "internet" && (asked ?? entry.Protected);

    [GeneratedRegex(@"\{\{image:([a-z][a-z0-9-]{0,31})\}\}")] private static partial Regex NamedImage();
    [GeneratedRegex(@"\{\{net:([a-z0-9][a-z0-9_.-]{0,62}):(subnet|ip_range|address:([a-z][a-z0-9_-]{0,62}))\}\}")] private static partial Regex NetWord();
    [GeneratedRegex(@"^((25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(/(3[0-2]|[12]?\d))?\z")] private static partial Regex Ipv4Text();

    /// <summary>
    /// Whether the Compose text holds only the words the store fills: <c>{{image}}</c>, <c>{{image:name}}</c> for a name in <paramref name="imageNames"/> and the <c>{{net:...}}</c> words. Any other double brace is not a word of ours (the catalog is refused).
    /// </summary>
    public static bool WordsOk(string compose, IReadOnlyCollection<string> imageNames)
    {
        var rest = compose.Replace(ImageWord, "");
        foreach (Match m in NamedImage().Matches(rest)) if (!imageNames.Contains(m.Groups[1].Value)) return false;
        rest = NamedImage().Replace(rest, "");
        rest = NetWord().Replace(rest, "");
        return !rest.Contains("{{", StringComparison.Ordinal);
    }

    /// <summary>One <c>{{net:...}}</c> word of a Compose text: <see cref="What"/> is <c>subnet</c>, <c>ip_range</c> or <c>address</c> (then <see cref="Service"/> says whose).</summary>
    public sealed record NetNeed(string Network, string What, string? Service)
    {
        public string Word => "{{net:" + Network + ":" + (Service is null ? What : "address:" + Service) + "}}";
    }

    /// <summary>The distinct net words of a Compose text, in the order they first stand.</summary>
    public static IReadOnlyList<NetNeed> NetNeeds(string compose) =>
        [.. NetWord().Matches(compose).Select(m => m.Groups[3].Success ? new NetNeed(m.Groups[1].Value, "address", m.Groups[3].Value) : new NetNeed(m.Groups[1].Value, m.Groups[2].Value, null)).DistinctBy(n => n.Word)];

    /// <summary>The values of the net words (<see cref="NetNeed.Word"/> to the text), or the plain reason (never a value of the machine beyond the network's name) why they cannot be filled.</summary>
    public sealed record NetFill(IReadOnlyDictionary<string, string>? Values, string? Reason);

    /// <summary>
    /// Fills the net words from what Docker says now (pure): the network of that name must exist and hold the value (its first address range; its <c>IPRange</c>); an address is the IPv4 address of the running container of the stack's service <c>service</c> on that network.
    /// The first thing missing refuses (<c>net_unknown</c> by the caller): nothing is guessed, and a value that is no IPv4 text never goes into a file.
    /// </summary>
    public static NetFill FillNet(IReadOnlyList<NetNeed> needs, IReadOnlyList<NetworkFacts> networks, IReadOnlyList<ContainerFacts> containers, string stack)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var need in needs)
        {
            var net = networks.FirstOrDefault(n => n.Name == need.Network);
            if (net is null) return new(null, "The network " + need.Network + " does not exist on this machine.");
            string? value;
            switch (need.What)
            {
                case "subnet": value = net.Subnet; break;
                case "ip_range": value = net.IpRange; break;
                default:
                    var box = containers.FirstOrDefault(c => c.Stack == stack && c.Service == need.Service && c.Running && net.Members.Any(m => m.Name == c.Name));
                    value = box is null ? null : net.Members.First(m => m.Name == box.Name).Address?.Split('/')[0];
                    break;
            }
            if (value is null) return new(null, need.What == "address" ? "No running container of the service " + need.Service + " of " + stack + " is on the network " + need.Network + "." : "The network " + need.Network + " has no " + need.What + ".");
            if (!Ipv4Text().IsMatch(value) || (need.What == "address") == value.Contains('/')) return new(null, "The " + need.What + " of the network " + need.Network + " is not an IPv4 value.");
            values[need.Word] = value;
        }
        return new(values, null);
    }

    /// <summary>The name of the first extra image of the entry that the version has no fingerprint for (null: all are pinned). An image is only ever run by its fingerprint (DESIGN T4).</summary>
    public static string? UnpinnedImage(CatalogInstall entry, CatalogVersion version) =>
        entry.Images.Keys.Where(n => entry.Compose.Contains("{{image:" + n + "}}", StringComparison.Ordinal)).FirstOrDefault(n => version.Images is null || !version.Images.ContainsKey(n));

    /// <summary>
    /// The Compose text of an install: the entry's text with the image written as its name and the fingerprint of the version (an image is only ever run by its fingerprint, DESIGN T4); <c>{{image:name}}</c> the same for a further image with
    /// its own fingerprint in <paramref name="images"/>; <c>{{net:...}}</c> from <paramref name="net"/> (<see cref="FillNet"/>).
    /// </summary>
    public static string Render(CatalogInstall entry, string fingerprint, IReadOnlyDictionary<string, string>? images = null, IReadOnlyDictionary<string, string>? net = null, string? trusted = null)
    {
        var text = entry.Compose;
        // A fingerprint never changes, so an image that is already on the machine is never pulled again: `pull_policy: missing` after the image line (a private image that is there must not fail on a registry that refuses a pull). A text that sets a pull policy itself is left as it is.
        if (!text.Contains("pull_policy", StringComparison.Ordinal))
            text = ImageLine().Replace(text, "$0\n$1pull_policy: missing");
        text = text.Replace(ImageWord, entry.Image + "@" + fingerprint);
        foreach (var (name, image) in entry.Images)
            if (images is not null && images.TryGetValue(name, out var print)) text = text.Replace("{{image:" + name + "}}", image + "@" + print);
        if (net is not null) foreach (var (word, value) in net) text = text.Replace(word, value);
        // a catalog app is a base app; its service behind the proxy is told which proxy to believe (decision 198)
        // an own value of the file that is replaced is carried over, never changed
        return JoinsProxy(text, entry.Service) ? WithProxyTrusted(text, entry.Service, trusted ?? ProxyTrustedValue) : text;
    }

    [GeneratedRegex(@"^([ \t]+)image:[ \t]*[""']?\{\{image(:[a-z][a-z0-9-]{0,31})?\}\}[""']?[ \t]*(?=\r?$)", RegexOptions.Multiline)] private static partial Regex ImageLine();

    /// <summary>
    /// What the proxy is told: the container Compose makes for the service (<c>&lt;project&gt;-&lt;service&gt;-1</c>; the project is the app's name) and the port. A bare service name is not unique on the shared proxy network, where many stacks have a service of the same name.
    /// </summary>
    public static string Upstream(string app, CatalogInstall entry) => app + "-" + entry.Service + "-1:" + entry.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The settings an app gets for its database, the .env text of version 1 (sealed by the store). The Compose text of the entry refers to them as <c>${DB_CONNECTION}</c> and the like. Values are plain words (a generated password is hexadecimal), so no
    /// quoting is needed.
    /// </summary>
    public static string EnvText(string host, int port, string database, string user, string password, int poolSize) =>
        new StringBuilder()
            .Append("DB_HOST=").Append(host).Append('\n')
            .Append("DB_PORT=").Append(port.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n')
            .Append("DB_NAME=").Append(database).Append('\n')
            .Append("DB_USER=").Append(user).Append('\n')
            .Append("DB_PASSWORD=").Append(password).Append('\n')
            .Append("DB_CONNECTION=Host=").Append(host).Append(";Port=").Append(port.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(";Database=").Append(database).Append(";Username=").Append(user).Append(";Password=").Append(password).Append(";Maximum Pool Size=").Append(poolSize.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n')
            .ToString();

    /// <summary>
    /// The settings text with <c>;Maximum Pool Size=&lt;size&gt;</c> added to the <c>DB_CONNECTION</c> line when that line has no pool size (key <c>Maximum Pool Size</c> or <c>MaxPoolSize</c>, any case, spaces around the sign allowed); a value that is there is kept, other lines and
    /// line ends are untouched, and a text without a <c>DB_CONNECTION</c> line comes back as it was. For a stack installed before the pool size was told (decision 155).
    /// </summary>
    public static string WithPoolSize(string env, int size) =>
        PoolLine().Replace(env, m => HasPoolSize(m.Groups["v"].Value) ? m.Value : m.Value.TrimEnd(';') + ";Maximum Pool Size=" + size.ToString(System.Globalization.CultureInfo.InvariantCulture), 1);

    /// <summary>
    /// The settings text with the pool size of the <c>DB_CONNECTION</c> line set to <paramref name="size"/>: a value that is there (<c>Maximum Pool Size</c> or <c>MaxPoolSize</c>, any case) is replaced and keeps its key, else <c>;Maximum Pool Size=&lt;size&gt;</c> is added; other lines
    /// and line ends are untouched, and a text without a <c>DB_CONNECTION</c> line comes back as it was. For a changed connection limit of the app's role.
    /// </summary>
    public static string SetPoolSize(string env, int size)
    {
        var number = size.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return PoolLine().Replace(env, m => HasPoolSize(m.Groups["v"].Value)
            ? m.Groups["k"].Value + PoolValue().Replace(m.Groups["v"].Value, x => x.Groups["key"].Value + number)
            : m.Value.TrimEnd(';') + ";Maximum Pool Size=" + number, 1);
    }

    /// <summary>Whether the settings text has a <c>DB_CONNECTION</c> line that lacks a pool size (the reinstall adds one).</summary>
    public static bool LacksPoolSize(string env) => PoolLine().Match(env) is { Success: true } m && !HasPoolSize(m.Groups["v"].Value);

    /// <summary>Whether the settings text has a <c>DB_CONNECTION</c> line.</summary>
    public static bool HasConnection(string env) => PoolLine().IsMatch(env);

    private static bool HasPoolSize(string value) => PoolKey().IsMatch(value);

    [GeneratedRegex(@"^(?<k>[ \t]*(?:export[ \t]+)?DB_CONNECTION[ \t]*=)(?<v>[^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex PoolLine();

    [GeneratedRegex(@"(?<key>(?:^|;)\s*(?:Maximum[ _]?Pool[ _]?Size|MaxPoolSize)\s*=\s*)[^;]*", RegexOptions.IgnoreCase)]
    private static partial Regex PoolValue();

    [GeneratedRegex(@"(?:^|;)\s*(?:Maximum[ _]?Pool[ _]?Size|MaxPoolSize)\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex PoolKey();

    /// <summary>The list of an app's blockers for the catalog page: what stops an install now (the first one), null when nothing does.</summary>
    public static string? Blocker(CatalogData catalog, CatalogInstall entry, bool installed, bool databaseConfigured, DateTimeOffset now) =>
        installed ? "installed"
        : catalog.InstallVersion(entry.AppId, now) is null ? "no_version"
        : entry.Database && !databaseConfigured ? "no_database"
        : null;

    /// <summary>The steps of a job, all waiting. An install that carries a link to the hub has one more, <c>link</c>, before the start; a reinstall has its own short list.</summary>
    public static IReadOnlyList<StepView> NewSteps(string kind, bool foreign, bool link = false, bool replace = false, bool sourced = false)
    {
        if (kind == "address") return [new StepView("address", StepState.Wait, "")];
        if (kind == "connect") return [.. ConnectSteps.Select(k => new StepView(k, StepState.Wait, ""))];
        var keys = kind == "take_over" ? TakeIntoStoreRules.Steps : kind == "uninstall" ? UninstallSteps : foreign ? ForeignSteps : sourced ? (replace ? SourceReinstallSteps : SourceSteps) : replace ? ReinstallSteps : CatalogSteps;
        if (link) keys = [.. keys.TakeWhile(k => k != "start"), LinkStep, .. keys.SkipWhile(k => k != "start")];
        return [.. keys.Select(k => new StepView(k, StepState.Wait, ""))];
    }

    public const string LinkStep = "link", LinkFile = "install.json", LinkPrefix = "jos_inst_";

    /// <summary>
    /// What is wrong with a link to the hub, as a fixed word (never a value): the forms the BASE reads (<c>install.json</c> of the base, decision 370): the hub and the origin are lowercase https origins (scheme and host, no path, query, user or fragment) that
    /// differ, the code is <c>jos_inst_</c> and a plain alphabet of 20 to 200 characters. The origin is the address the app will have, so the link needs a host.
    /// </summary>
    public static string? LinkProblem(HubLink? link, string? host)
    {
        if (link is null) return null;
        if (host is null || !IsHost(host)) return "needs_host";
        if (!PlainOrigin(link.Hub)) return "hub";
        if (link.Hub == OriginOf(host)) return "hub";
        if (link.HubInner is not null && !InnerOk(link.HubInner, link.Hub, OriginOf(host))) return "hub_inner";
        var code = link.Code;
        return code is { Length: >= 20 and <= 200 } && code.StartsWith(LinkPrefix, StringComparison.Ordinal) && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? null : "code";
    }

    /// <summary>
    /// The inner address of the hub as the base reads it (decision 406, <c>InstallLink.InnerOk</c>): lowercase ASCII, the form of <c>HubKeys.NormalizeInnerUrl</c> (https to any host, or plain http to this machine, a private address or a name without a dot; an origin only),
    /// and neither the hub's public address nor the app's own.
    /// </summary>
    public static bool InnerOk(string s, string hub, string origin)
    {
        if (s.Length is 0 or > 200 || !s.All(c => c is > ' ' and < '\u007f') || s != s.ToLowerInvariant() || s == hub || s == origin) return false;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || u.UserInfo.Length > 0 || u.Query.Length > 0 || u.Fragment.Length > 0 || u.AbsolutePath != "/" || u.Host.Length == 0 || s != u.GetLeftPart(UriPartial.Authority)) return false;
        if (u.Scheme == "https") return true;
        if (u.Scheme != "http") return false;
        var host = u.Host.Trim('[', ']');
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)) return true;
        if (!System.Net.IPAddress.TryParse(host, out var ip)) return !host.Contains('.');
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (System.Net.IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (ip.IsIPv6Multicast || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any)) return false;
        return b.Length == 4 ? b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) : (b[0] & 0xfe) == 0xfc && !(b[0] == 0xfd && b[1] == 0x00 && b[2] == 0x0e && b[3] == 0xc2);
    }

    public static string OriginOf(string host) => "https://" + host;

    private static bool PlainOrigin(string? s) =>
        s is { Length: > 8 and <= 200 } && s.All(c => c is > ' ' and < '\u007f') && s == s.ToLowerInvariant() && s.StartsWith("https://", StringComparison.Ordinal)
        && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0 && s == u.GetLeftPart(UriPartial.Authority) && IsHost(u.Host);

    /// <summary>
    /// The folder inside a volume where the base reads <c>install.json</c> (decision 152): the base looks in its <c>BASE_DATA</c>, which lies at or under the place the volume is mounted in the container (<paramref name="mountTarget"/>), and the mount may itself show
    /// only a folder of the volume (<paramref name="subpath"/>). The answer is that folder without a leading or trailing slash ("" for the root of the volume), or null when <paramref name="baseData"/> is not at or under the mount or when a part is unsafe: a
    /// segment <c>.</c> or <c>..</c>, or one with a character outside letters, digits, <c>.</c>, <c>_</c> and <c>-</c>. Empty segments (a double or trailing slash) are dropped. The folder goes to the helper as an argument, never into its shell text.
    /// </summary>
    public static string? LinkFolder(string mountTarget, string? subpath, string baseData)
    {
        if (!mountTarget.StartsWith('/') || !baseData.StartsWith('/')) return null;
        var target = FolderParts(mountTarget);
        var data = FolderParts(baseData);
        var sub = subpath is null ? [] : FolderParts(subpath);
        if (target is null || data is null || sub is null || data.Length < target.Length || !data.Take(target.Length).SequenceEqual(target)) return null;
        return string.Join('/', sub.Concat(data.Skip(target.Length)));
    }

    private static string[]? FolderParts(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.All(p => p is not ("." or "..") && p.Length <= 100 && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')) ? parts : null;
    }

    /// <summary>Where the base's data folder is as the image's process sees it: the value of <c>BASE_DATA</c> (a relative one starts at the working folder), or <c>data</c> under the working folder when none is set. An empty working folder is the root.</summary>
    public static string BaseDataPath(string? value, string? workingDir)
    {
        var dir = string.IsNullOrEmpty(workingDir) ? "/" : workingDir;
        var data = string.IsNullOrEmpty(value) ? "data" : value;
        return data.StartsWith('/') ? data : dir.TrimEnd('/') + "/" + data;
    }

    /// <summary>The value of a name in a list of <c>NAME=value</c> lines (the last one wins, as in an image's environment); null when it is not there.</summary>
    public static string? EnvValue(IEnumerable<string> lines, string name) =>
        lines.Where(l => l.StartsWith(name + "=", StringComparison.Ordinal)).Select(l => l[(name.Length + 1)..]).LastOrDefault();

    /// <summary>The text of <c>install.json</c>: <c>{hub, origin, code}</c>, and <c>hubInner</c> only when it was given.</summary>
    public static string LinkText(HubLink link, string host) => link.HubInner is null
        ? System.Text.Json.JsonSerializer.Serialize(new { hub = link.Hub, origin = OriginOf(host), code = link.Code })
        : System.Text.Json.JsonSerializer.Serialize(new { hub = link.Hub, origin = OriginOf(host), code = link.Code, hubInner = link.HubInner });

    /// <summary>
    /// What a failed install takes back, in the order it does (the last made goes first): the containers if the roll-out started, the database if this job made it and it holds no table (the rest of the plan decides that by looking, see
    /// <see cref="MayDropDatabase"/>), then the stack's row, its settings and its files. A database that may not be dropped stays, and the page says so: nothing deletes data on a guess.
    /// </summary>
    public sealed record Rollback(bool Down, bool RemoveDatabase, bool Forget);

    public static Rollback Undo(bool started, bool stackMade, bool databaseMade) => new(started, databaseMade, stackMade);

    /// <summary>
    /// Whether a database that this job made may be removed again. When the app was never started it may, without a count: only this job knew the app's password and nothing ran with it, so there is nothing in it to lose (and the count, which logs in as the app's role, may
    /// not even reach the server from here). After a start it may only when it holds no table, sequence, view or other relation of its own (the count is zero); a count that could not be taken (null) is "unsure", and unsure keeps it.
    /// </summary>
    public static bool MayDropDatabase(long? relations, bool started) => !started || relations == 0;
}
