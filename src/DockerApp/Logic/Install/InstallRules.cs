using System.Text;
using System.Text.RegularExpressions;
using DockerApp.Actions;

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
    public static readonly string[] UninstallSteps = ["address", "stop", "forget"];

    /// <summary>The codes a page of an install may show as a reason: each has a text <c>err.&lt;code&gt;</c>. Any other word (a refusal of Caddy in its own words) is shown as <c>install_failed</c>: a text key that does not exist would stop the page.</summary>
    public static readonly string[] KnownCodes =
    [
        "exists", "no_version", "not_confirmed", "catalog_unavailable", "install_busy", "install_audit", "no_question", "not_found", "not_installed", "no_backup_dir", "link_failed", "failed", "unreachable", "caddy_not_connected", "caddy_unreachable", "caddy_unauthorized", "caddy_rate_limited",
        "caddy_bad_answer", "caddy_failed", "caddy_refused", "install_failed", "compose_unavailable", "compose_unreadable", "deploy_busy", "deploy_audit", "deploy_failed", "protected", "use_guarded", "no_baseline", "needs_dump", "unpinned", "not_healthy",
        "no_space", "nothing_to_do", "unsafe_compose", "no_health", "tool_failed", "not_running", "self_update_by_core_program", "db_exists", "db_failed", "db_not_configured", "db_setting", "person_only", "invalid", "too_many", "ai_off", "ai_unavailable",
        "ai_limit", "ai_used_up", "ai_failed", "timeout", "system_app",
        // taking a running stack into the store (decision 117)
        "self", "not_in_catalog", "unreachable_file", "already_store", "database_take_over", "volume_missing", "env_missing", "failed_way_back", "confirm_take_over", "copy_failed", "disk_full", "self_stop", "docker_unavailable", "stop_failed",
    ];

    public static string ErrKey(string? code) => "err." + (code is not null && KnownCodes.Contains(code) ? code : "install_failed");

    /// <summary>The place the image's name stands in the entry's Compose text.</summary>
    public const string ImageWord = "{{image}}";

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?){1,6}\z")] private static partial Regex HostPattern();

    /// <summary>A full host name in lower case, with at least one dot, no port, no wildcard, at most 253 characters (what Caddy takes as a name).</summary>
    public static bool IsHost(string? host) => host is { Length: <= 253 } && HostPattern().IsMatch(host);

    /// <summary>A form field left empty (no field is shown when Caddy is not connected) means no answer: null, never the empty word that the check refuses (F29).</summary>
    public static string? Asked(string? field) => string.IsNullOrWhiteSpace(field) ? null : field.Trim();

    public static string Reach(string? asked, CatalogInstall entry) => asked is "home" or "internet" ? asked : entry.Reach;

    /// <summary>Protection by the proxy's sign-in is for an address on the internet only; a home address is never protected.</summary>
    public static bool IsProtected(bool? asked, string reach, CatalogInstall entry) => reach == "internet" && (asked ?? entry.Protected);

    /// <summary>The Compose text of an install: the entry's text with the image written as its name and the fingerprint of the version (an image is only ever run by its fingerprint, DESIGN T4).</summary>
    public static string Render(CatalogInstall entry, string fingerprint)
    {
        var text = entry.Compose;
        // A fingerprint never changes, so an image that is already on the machine is never pulled again: `pull_policy: missing` after the image line (a private image that is there must not fail on a registry that refuses a pull). A text that sets a pull policy itself is left as it is.
        if (!text.Contains("pull_policy", StringComparison.Ordinal))
            text = ImageLine().Replace(text, "$0\n$1pull_policy: missing");
        return text.Replace(ImageWord, entry.Image + "@" + fingerprint);
    }

    [GeneratedRegex(@"^([ \t]+)image:[ \t]*[""']?\{\{image\}\}[""']?[ \t]*(?=\r?$)", RegexOptions.Multiline)] private static partial Regex ImageLine();

    /// <summary>
    /// What the proxy is told: the container Compose makes for the service (<c>&lt;project&gt;-&lt;service&gt;-1</c>; the project is the app's name) and the port. A bare service name is not unique on the shared proxy network, where many stacks have a service of the same name.
    /// </summary>
    public static string Upstream(string app, CatalogInstall entry) => app + "-" + entry.Service + "-1:" + entry.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The settings an app gets for its database, the .env text of version 1 (sealed by the store). The Compose text of the entry refers to them as <c>${DB_CONNECTION}</c> and the like. Values are plain words (a generated password is hexadecimal), so no
    /// quoting is needed.
    /// </summary>
    public static string EnvText(string host, int port, string database, string user, string password) =>
        new StringBuilder()
            .Append("DB_HOST=").Append(host).Append('\n')
            .Append("DB_PORT=").Append(port.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n')
            .Append("DB_NAME=").Append(database).Append('\n')
            .Append("DB_USER=").Append(user).Append('\n')
            .Append("DB_PASSWORD=").Append(password).Append('\n')
            .Append("DB_CONNECTION=Host=").Append(host).Append(";Port=").Append(port.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(";Database=").Append(database).Append(";Username=").Append(user).Append(";Password=").Append(password).Append('\n')
            .ToString();

    /// <summary>The list of an app's blockers for the catalog page: what stops an install now (the first one), null when nothing does.</summary>
    public static string? Blocker(CatalogData catalog, CatalogInstall entry, bool installed, bool databaseConfigured, DateTimeOffset now) =>
        installed ? "installed"
        : catalog.InstallVersion(entry.AppId, now) is null ? "no_version"
        : entry.Database && !databaseConfigured ? "no_database"
        : null;

    /// <summary>The steps of a job, all waiting. An install that carries a link to the hub has one more, <c>link</c>, before the start; a reinstall has its own short list.</summary>
    public static IReadOnlyList<StepView> NewSteps(string kind, bool foreign, bool link = false, bool replace = false)
    {
        var keys = kind == "take_over" ? TakeIntoStoreRules.Steps : kind == "uninstall" ? UninstallSteps : foreign ? ForeignSteps : replace ? ReinstallSteps : CatalogSteps;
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
        if (link.Inner is not null && !InnerOk(link.Inner, link.Hub, OriginOf(host))) return "hub_inner";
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

    /// <summary>The text of <c>install.json</c>: <c>{hub, origin, code}</c>, and <c>hubInner</c> only when it was given.</summary>
    public static string LinkText(HubLink link, string host) => link.Inner is null
        ? System.Text.Json.JsonSerializer.Serialize(new { hub = link.Hub, origin = OriginOf(host), code = link.Code })
        : System.Text.Json.JsonSerializer.Serialize(new { hub = link.Hub, origin = OriginOf(host), code = link.Code, hubInner = link.Inner });

    /// <summary>
    /// What a failed install takes back, in the order it does (the last made goes first): the containers if the roll-out started, the database if this job made it and it holds no table (the rest of the plan decides that by looking, see
    /// <see cref="MayDropDatabase"/>), then the stack's row, its settings and its files. A database that may not be dropped stays, and the page says so: nothing deletes data on a guess.
    /// </summary>
    public sealed record Rollback(bool Down, bool RemoveDatabase, bool Forget);

    public static Rollback Undo(bool started, bool stackMade, bool databaseMade) => new(started, databaseMade, stackMade);

    /// <summary>Whether a database that this job made may be removed again: it holds no table, sequence, view or other relation of its own (the count is zero). A count that could not be taken (null) is "unsure", and unsure keeps it.</summary>
    public static bool MayDropDatabase(long? relations) => relations == 0;
}
