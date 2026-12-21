using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DockerApp.Stacks;

namespace DockerApp.Install;

/// <summary>One variable the entry declares in its <c>x-matos</c> block.</summary>
public sealed record EntryVariable(string Key, string? Label, string? Type, string? Default, string? Help, string? Generate, bool Required, bool Hidden, bool Advanced)
{
    /// <summary>A variable that gets a random secret when nobody gave one.</summary>
    public bool Generated => Generate is { Length: > 0 } g && g != "false";

    /// <summary>One the person is asked for on the install form: required, no default and nothing generated.</summary>
    public bool Asked => Required && Default is null && !Generated;

    public bool Secret => Type == "secret" || Hidden;
}

/// <summary>The paths an entry names for its sign-in (<c>consumes</c> of <c>identity.oidc</c>, params <c>callback</c>, <c>signedOut</c>, <c>backchannel</c>); each null when not named.</summary>
public sealed record OidcPaths(string? Callback, string? SignedOut, string? Backchannel);

/// <summary>What an install needs from the parsed block of an entry.</summary>
public sealed record EntryFields(string Name, string? UiService, int? UiPort, IReadOnlyList<EntryVariable> Variables, bool WantsOidc, OidcPaths Paths)
{
    public IReadOnlyList<EntryVariable> Asked => [.. Variables.Where(v => v.Asked)];
}

/// <summary>What the answer of the hub's sign-in door gives to the app, as the values of the settings.</summary>
public sealed record OidcValues(string Authority, string? InternalUrl, string ClientId, string ClientSecret, string? NotifyUrl, string? NotifyToken);

/// <summary>The Compose text and the settings of an install of an entry.</summary>
public sealed record EntryBuilt(string Compose, string Env);

/// <summary>
/// What an install of an entry of a source (decision 184) does to its file, pure: reads the fields, finds what the form must ask, makes the settings (the declared variables, the words the platform gives, the sign-in client) and changes the Compose text of the
/// entry line by line (the reverse of what the store's export does): the ui service joins the proxy network and gets the settings it reads in its environment. The services keep their images.
/// </summary>
public static partial class StoreEntryRules
{
    public const string OidcCapability = "identity.oidc";
    /// <summary>What the parser writes for the older key <c>identity:</c> of an entry (decision 182); it asks for the sign-in client like <see cref="OidcCapability"/> (decision 197).</summary>
    public const string LegacyIdentity = "identity";
    public const int MaxValue = 500;

    /// <summary>The names of the settings the install writes for the app (the sign-in ones only with the sign-in client).</summary>
    public static readonly string[] OidcNames = ["MATIDENTITY_AUTHORITY", "MATIDENTITY_INTERNAL_URL", "MATIDENTITY_CLIENT_ID", "MATIDENTITY_CLIENT_SECRET", "MATOS_NOTIFY_URL", "MATOS_NOTIFY_TOKEN"];
    public const string ClientIdName = "MATIDENTITY_CLIENT_ID";

    [GeneratedRegex(@"^/[A-Za-z0-9._~/-]{0,198}\z")] private static partial Regex PathPattern();

    public static EntryFields? Read(string fieldsJson)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(fieldsJson); } catch (System.Text.Json.JsonException) { return null; }
        if (root is not JsonObject o) return null;
        string? S(JsonNode? n, string k) => n is JsonObject m && m[k] is JsonValue v && v.TryGetValue<string>(out var t) ? t : null;
        bool B(JsonNode? n, string k) => n is JsonObject m && m[k] is JsonValue v && v.TryGetValue<bool>(out var t) && t;
        var vars = new List<EntryVariable>();
        if (o["variables"] is JsonArray arr)
            foreach (var item in arr)
                if (S(item, "key") is { } key) vars.Add(new EntryVariable(key, S(item, "label"), S(item, "type"), S(item, "default"), S(item, "help"), S(item, "generate"), B(item, "required"), B(item, "hidden"), B(item, "advanced")));
        var wants = false;
        OidcPaths paths = new(null, null, null);
        if (o["consumes"] is JsonArray cons)
            foreach (var c in cons)
            {
                // the older word identity: {} counts as identity.oidc with the default paths (decision 197); an explicit identity.oidc keeps its params, whatever the order
                if (S(c, "capability") == LegacyIdentity) wants = true;
                else if (S(c, "capability") == OidcCapability)
                {
                    wants = true;
                    var p = c is JsonObject co ? co["params"] : null;
                    string? Path(string k) => S(p, k) is { } t && PathPattern().IsMatch(t) && !t.Contains("..", StringComparison.Ordinal) ? t : null;
                    paths = new OidcPaths(Path("callback"), Path("signedOut"), Path("backchannel"));
                }
            }
        int? port = o["ui"] is JsonObject ui && ui["port"] is JsonValue pv && pv.TryGetValue<int>(out var pn) ? pn : null;
        return new EntryFields(S(o, "name") ?? "", S(o["ui"], "service"), port, vars, wants, paths);
    }

    /// <summary>The origin (scheme and host) of an address, or null.</summary>
    public static string? OriginOf(string? url) => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.GetLeftPart(UriPartial.Authority) : null;

    /// <summary>The keys of the variables that must be given and are not (the form's required inputs), and the keys that are no variable of the entry.</summary>
    public static (IReadOnlyList<string> Missing, IReadOnlyList<string> Unknown, IReadOnlyList<string> Invalid) Check(EntryFields f, IReadOnlyDictionary<string, string>? given, IReadOnlyDictionary<string, string>? kept = null)
    {
        given ??= new Dictionary<string, string>();
        var missing = f.Asked.Where(v => !(given.TryGetValue(v.Key, out var g) && g.Trim().Length > 0) && !(kept?.ContainsKey(v.Key) ?? false)).Select(v => v.Key).ToList();
        var unknown = given.Keys.Where(k => f.Variables.All(v => v.Key != k)).ToList();
        var invalid = given.Where(g => f.Variables.Any(v => v.Key == g.Key) && (g.Value.Length > MaxValue || !EnvFile.ValidValue(g.Value))).Select(g => g.Key).ToList();
        return (missing, unknown, invalid);
    }

    public static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <summary>
    /// The settings of the app, in this order: the declared variables (given, else the ones already kept, else generated, else the default), <c>MAT_PUBLIC_URL</c> (with an address), <c>MAT_INTERNAL_URL</c>, <c>MAT_FRAME_ANCESTORS</c> (the hub's origin, else only the app itself),
    /// <c>MAT_API_KEY</c> (kept, else generated) and, with the sign-in client, the <c>MATIDENTITY_*</c> and <c>MATOS_*</c> ones. Returns the text and the names that the ui service reads from it.
    /// </summary>
    public static (string Env, IReadOnlyList<string> UiNames) Env(EntryFields f, IReadOnlyDictionary<string, string>? given, IReadOnlyDictionary<string, string> kept, string? host, string? hubOrigin, OidcValues? oidc, Func<string>? secret = null)
    {
        secret ??= NewSecret;
        var sb = new StringBuilder();
        var names = new List<string>();
        void Put(string name, string value, bool ui) { sb.Append(EnvFile.Encode(name, value)).Append('\n'); if (ui) names.Add(name); }
        foreach (var v in f.Variables)
        {
            var value = given is not null && given.TryGetValue(v.Key, out var g) && g.Trim().Length > 0 ? g : kept.TryGetValue(v.Key, out var k) ? k : v.Generated ? secret() : v.Default ?? "";
            Put(v.Key, value, false);
        }
        if (host is not null) { Put("MAT_PUBLIC_URL", "https://" + host, true); }
        if (f.UiService is not null && f.UiPort is { } port) Put("MAT_INTERNAL_URL", "http://" + f.UiService + ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture), false);
        Put("MAT_FRAME_ANCESTORS", hubOrigin ?? "'self'", true);
        Put("MAT_API_KEY", kept.TryGetValue("MAT_API_KEY", out var key) ? key : secret(), true);
        if (oidc is not null)
        {
            Put("MATIDENTITY_AUTHORITY", oidc.Authority, true);
            if (oidc.InternalUrl is not null) Put("MATIDENTITY_INTERNAL_URL", oidc.InternalUrl, true);
            Put(ClientIdName, oidc.ClientId, true);
            Put("MATIDENTITY_CLIENT_SECRET", oidc.ClientSecret, true);
            if (oidc.NotifyUrl is not null && oidc.NotifyToken is not null) { Put("MATOS_NOTIFY_URL", oidc.NotifyUrl, true); Put("MATOS_NOTIFY_TOKEN", oidc.NotifyToken, true); }
        }
        return (sb.ToString(), names);
    }

    /// <summary>The sign-in client that an earlier install of the app kept in its settings, or null when none is there.</summary>
    public static OidcValues? KeptOidc(IReadOnlyDictionary<string, string> kept) =>
        kept.TryGetValue("MATIDENTITY_AUTHORITY", out var a) && kept.TryGetValue(ClientIdName, out var id) && kept.TryGetValue("MATIDENTITY_CLIENT_SECRET", out var s)
            ? new OidcValues(a, kept.GetValueOrDefault("MATIDENTITY_INTERNAL_URL"), id, s, kept.GetValueOrDefault("MATOS_NOTIFY_URL"), kept.GetValueOrDefault("MATOS_NOTIFY_TOKEN")) : null;

    /// <summary>
    /// The entry's Compose text for this machine: the ui service joins the external network <c>proxy</c> (and keeps its own, or the default one, so it still reaches its other services) and reads <paramref name="uiNames"/> from the settings in its environment (an entry of the
    /// same name that the file already has is replaced). Null when the file's shape cannot be changed safely (no such service, a flow-style <c>environment</c> or <c>networks</c>, a <c>proxy</c> network of its own).
    /// </summary>
    public static string? Compose(string compose, string uiService, IReadOnlyList<string> uiNames)
    {
        var lines = compose.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\t", "  ", StringComparison.Ordinal).Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        var servicesAt = lines.FindIndex(l => l.TrimEnd() == "services:");
        if (servicesAt < 0) return null;
        var unit = Math.Max(StoreExport.ChildIndent(lines, servicesAt), 2);
        (string Name, int Start, int End) Svc() => StoreExport.Services(lines).FirstOrDefault(s => s.Name == uiService);
        if (Svc().Name is null) return null;

        // the environment
        var s0 = Svc();
        var inner = Math.Max(StoreExport.ChildIndent(lines, s0.Start), 1);
        var envAt = StoreExport.FindKey(lines, s0.Start, s0.End, inner, "environment");
        if (envAt >= 0 && lines[envAt].Trim() != "environment:") return null;
        if (envAt < 0)
        {
            lines.Insert(s0.Start + 1, new string(' ', inner) + "environment:");
            envAt = s0.Start + 1;
        }
        var end = StoreExport.BlockEnd(lines, envAt);
        var first = Enumerable.Range(envAt + 1, Math.Max(end - envAt - 1, 0)).Select(i => lines[i]).FirstOrDefault(l => !StoreExport.Blank(l));
        var list = first is null || first.TrimStart().StartsWith('-');
        var pad = new string(' ', first is null ? inner + unit : StoreExport.Indent(first));
        for (var i = end - 1; i > envAt; i--)
        {
            var t = lines[i].Trim().TrimStart('-').Trim().Trim('"', '\'');
            var key = t.Split('=', ':')[0].Trim();
            if (uiNames.Contains(key)) lines.RemoveAt(i);
        }
        lines.InsertRange(envAt + 1, uiNames.Select(n => list ? pad + "- " + n + "=${" + n + "}" : pad + n + ": ${" + n + "}"));

        // the proxy network
        var s1 = Svc();
        var netAt = StoreExport.FindKey(lines, s1.Start, s1.End, inner, "networks");
        if (netAt >= 0)
        {
            if (lines[netAt].Trim() != "networks:") return null;
            var nEnd = StoreExport.BlockEnd(lines, netAt);
            var firstNet = Enumerable.Range(netAt + 1, Math.Max(nEnd - netAt - 1, 0)).Select(i => lines[i]).FirstOrDefault(l => !StoreExport.Blank(l));
            var netList = firstNet is null || firstNet.TrimStart().StartsWith('-');
            var netPad = new string(' ', firstNet is null ? inner + unit : StoreExport.Indent(firstNet));
            if (!Enumerable.Range(netAt + 1, Math.Max(nEnd - netAt - 1, 0)).Any(i => lines[i].Trim().TrimStart('-').Trim().TrimEnd(':') == "proxy"))
                lines.Insert(netAt + 1, netList ? netPad + "- proxy" : netPad + "proxy:");
        }
        else
            lines.InsertRange(s1.Start + 1, [new string(' ', inner) + "networks:", new string(' ', inner + unit) + "- default", new string(' ', inner + unit) + "- proxy"]);
        if (StoreExport.TopBlock(lines, "networks") is { } top)
        {
            var child = StoreExport.Children(lines, top.Start, top.End).FirstOrDefault(c => c.Name == "proxy");
            if (child.Name is null) lines.InsertRange(top.Start + 1, [new string(' ', unit) + "proxy:", new string(' ', unit * 2) + "external: true"]);
            else if (!lines.Skip(child.Start).Take(child.End - child.Start).Any(l => l.Trim() == "external: true")) return null;
        }
        else lines.AddRange(["networks:", new string(' ', unit) + "proxy:", new string(' ', unit * 2) + "external: true"]);
        var made = string.Join('\n', lines) + "\n";
        // an entry that declares BASE_DATA on its ui service is a base app: it is told which proxy to believe (decision 198)
        return InstallRules.ServiceHasEnv(made, uiService, "BASE_DATA") ? InstallRules.WithProxyTrusted(made, uiService) : made;
    }
}
