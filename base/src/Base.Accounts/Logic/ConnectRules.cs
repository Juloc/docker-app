using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Base.Accounts;

/// <summary>
/// The pure rules of the connect protocol (CONTRACT-03): the checks of what an asking app proposes (one origin, https, no fragment, a state, a challenge), the canonical form of an address, the code, the key and the verifier (RFC 7636, S256).
/// No database, no network. Random values come from <see cref="RandomNumberGenerator"/> and hashes from <see cref="SHA256"/>, nothing of our own (CODE-03).
/// </summary>
public static partial class ConnectRules
{
    /// <summary>How long a code lives.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromSeconds(60);

    /// <summary>How long the row of a code stays after it ran out, so that a second presentation is still recognised as a replay.</summary>
    public static readonly TimeSpan CodeRetention = TimeSpan.FromMinutes(10);

    public const string KeyPrefix = "cak_";

    /// <summary>The one path every app of base answers on (the asking half builds its return address with it). A known origin whose new return address has exactly this path (no query, nothing after it) needs no tick at the consent page (decision 1055).</summary>
    public const string OwnReturnPath = "/connect/back";

    /// <summary>The longest return address: the one given and, since non-ASCII is percent-encoded, the canonical form that is stored and checked again at Allow.</summary>
    public const int MaxReturn = 300;

    [GeneratedRegex("^[A-Za-z0-9_-]{43}$", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex ChallengeShape();

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>A one-time code: 256 random bits.</summary>
    public static string NewCode() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The state of an ask this app starts: 256 random bits, base64url (43 characters).</summary>
    public static string NewState() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The code verifier of an ask this app starts (RFC 7636): 256 random bits, base64url, 43 characters (the rule allows 43 to 128).</summary>
    public static string NewVerifier() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>A key of a connected app: 256 random bits with a prefix that says what it is. Shown to the app once, kept only as a hash.</summary>
    public static string NewKey() => KeyPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>SHA-256 as hex, for codes and keys: they hold 256 bits of randomness, so a fast hash is enough.</summary>
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string S256(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static bool ChallengeOk(string? challenge) => challenge is not null && ChallengeShape().IsMatch(challenge);

    /// <summary>The id an asking app says the hub knows it by (<c>client_id</c> of the connect request): the plain id of an app (kebab-case, C-18), at most 64 characters. A claim only, see <see cref="ConnectedApp.ClientId"/>.</summary>
    public static bool ClientIdOk(string? id) => id is { Length: >= 1 and <= 64 } && id[0] != '-' && id[^1] != '-' && !id.Contains("--", StringComparison.Ordinal) && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    /// <summary>The shape of the code of a right that could not be given (decision 1057): a to z, digits and underscore, at most 40. The asking app reads nothing else.</summary>
    public static bool MissingCodeOk(string? code) => code is { Length: >= 1 and <= 40 } && code.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    public static bool ScopeNameOk(string? name) => name is { Length: >= 1 and <= 40 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    public static bool TokenShape(string? s) => s is { Length: >= 22 and <= 128 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '-');

    /// <summary>The state: base64url or base64 is accepted (22 to 128 characters).</summary>
    public static bool StateShape(string? s) => s is { Length: >= 22 and <= 128 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '+' or '/' or '=' or '-');

    /// <summary>Does the verifier belong to the challenge (S256 only)? The shape is checked, the comparison runs in constant time.</summary>
    public static bool VerifierMatches(string? verifier, string challenge)
    {
        if (!TokenShape(verifier)) return false;
        var a = Encoding.ASCII.GetBytes(S256(verifier!));
        var b = Encoding.ASCII.GetBytes(challenge);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static bool IsLoopbackName(string host) => host is "localhost" or "127.0.0.1" or "[::1]" or "::1";

    /// <summary>
    /// What is wrong with an address something is sent to, or null: absolute, https (http only to localhost, 127.0.0.1 or ::1), no user and password, no fragment, no wildcard, no backslash, no white space or control character, at most 300 characters.
    /// </summary>
    public static string? UriProblem(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxReturn || value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\')) return "the address is missing, too long or holds a character that is not allowed.";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return "not a valid address.";
        if (uri.Scheme is not ("https" or "http")) return "only https (or http to localhost).";
        if (uri.Scheme == "http" && !IsLoopbackName(uri.Host.ToLowerInvariant())) return "http only to localhost, else https.";
        if (uri.UserInfo.Length > 0) return "without user and password.";
        // what .NET accepts and a browser does not (or reads as another origin): a name with a final dot, a zone id of an IPv6 address, a name of digits and dots that is no IPv4 address (five parts, a part over 255)
        if (uri.Host.EndsWith('.') || uri.Host.Contains('%') || (uri.HostNameType == UriHostNameType.IPv6 && value.Contains('%'))) return "no final dot and no zone id in the host.";
        if (uri.HostNameType == UriHostNameType.Dns && uri.Host.All(c => char.IsAsciiDigit(c) || c == '.')) return "the host is neither a name nor an IPv4 address.";
        if (uri.Fragment.Length > 0 || value.Contains('#')) return "without a fragment (#).";
        if (value.Contains('*')) return "no wildcards.";
        return null;
    }

    /// <summary>
    /// scheme, host and port ("scheme://host:port") of a checked address, lower case, the default port left out, the host in punycode (<see cref="Uri.IdnHost"/>): a look-alike letter stands as <c>xn--…</c> and never equals the Latin one. Null when it is no absolute address.
    /// </summary>
    public static string? OriginOf(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Host.Length == 0) return null;
        var host = u.HostNameType == UriHostNameType.IPv6 ? "[" + u.IdnHost.Trim('[', ']') + "]" : u.IdnHost;
        return $"{u.Scheme}://{host}{(u.IsDefaultPort ? "" : ":" + u.Port)}".ToLowerInvariant();
    }

    /// <summary>
    /// The one form of a checked return address that is shown, stored, compared and gone to: the origin of <see cref="OriginOf"/> and the path and query as the parser understood them. Never the string the request carried, so a trick of spelling
    /// (a backslash, an encoded host) cannot make what is shown differ from where the browser goes.
    /// </summary>
    public static string? Canonical(string? uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u) && OriginOf(uri) is { } origin ? origin + u.PathAndQuery : null;

    /// <summary>Path and query of a canonical return address (shown under the origin).</summary>
    public static string ReturnPath(string canonical) => Uri.TryCreate(canonical, UriKind.Absolute, out var u) ? u.PathAndQuery : "";

    /// <summary>A stored return address that differs from the one of this request needs the person's tick, unless the new one is the family's own fixed path (<see cref="OwnReturnPath"/>, compared exactly).</summary>
    public static bool ReturnNeedsTick(string stored, string now) => stored != now && !string.Equals(ReturnPath(now), OwnReturnPath, StringComparison.Ordinal);

    /// <summary>The name an app gives itself: 1 to 60 characters, no control character and none that reorders or hides text (Unicode format characters such as U+202E and U+200B, line and paragraph separators).</summary>
    public static string? NameProblem(string? name) => string.IsNullOrWhiteSpace(name) || name.Trim().Length > 60 || name.Any(IsHidden) ? "app: 1 to 60 characters, no control or format character." : null;

    private static bool IsHidden(char c) => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator;

    /// <summary>
    /// What is wrong with this app's own public origin (<c>iss</c>, and the <c>base</c> the app is given): it must be https, unless the host is this machine. Behind a proxy that is not trusted the scheme of a request is http, and an asking app that
    /// believed such an address would send its key in clear.
    /// </summary>
    public static string? IssProblem(string? iss) =>
        OriginOf(iss) != iss || !Uri.TryCreate(iss, UriKind.Absolute, out var u) ? "the address of this app is not valid."
        : u.Scheme == "https" || (u.Scheme == "http" && IsLoopbackName(u.Host.ToLowerInvariant())) ? null : "this app is reached over plain http; connect needs https.";

    /// <summary>Whether a request that came back from a form or a service is exactly what <see cref="Check"/> makes of its own fields (origin and return belong together, the return is canonical, the want is known). The app declares no extras.</summary>
    public static bool IsConsistent(ConnectRequest r, IReadOnlyList<ConnectScope> declared) => IsConsistent(r, new ConnectOptions { Scopes = declared });

    /// <summary>As above, with the extras of the options (decision 405): the request's extras are exactly what the rules make of their own values, none is undeclared, and the granter's own check accepts them.</summary>
    public static bool IsConsistent(ConnectRequest r, ConnectOptions options)
    {
        if (Check(r.GivenName, r.Return, string.Join(",", r.Want), r.State, r.Challenge, "S256", options.Scopes, r.ClientId, r.NewKey ? "1" : null).Request is not { } rebuilt
            || !(rebuilt.GivenName == r.GivenName && rebuilt.ClientId == r.ClientId && rebuilt.NewKey == r.NewKey && rebuilt.Return == r.Return && rebuilt.Origin == r.Origin && rebuilt.State == r.State && rebuilt.Challenge == r.Challenge && rebuilt.Want.SequenceEqual(r.Want)))
            return false;
        var (again, problem) = CheckExtras(options.Extras, name => r.ExtraValues.TryGetValue(name, out var v) ? v : null, r.Origin);
        return problem is null && again.Count == r.ExtraValues.Count && again.All(p => r.ExtraValues.TryGetValue(p.Key, out var v) && v == p.Value) && options.CheckExtras?.Invoke(r.Want, again) is null;
    }

    // ---- the extras of the request (decision 405) ----

    private static readonly string[] ProtocolNames = ["app", "return", "want", "state", "code_challenge", "code_challenge_method", "client_id", "newkey", "keykeep", "code", "code_verifier", "grant", "origin", "iss", "error"];

    /// <summary>The name of an extra parameter: lower case letters, digits and underscore, starting with a letter, at most 40, and none the protocol itself uses.</summary>
    public static bool ExtraNameOk(string? name) =>
        name is { Length: >= 1 and <= 40 } && char.IsAsciiLetterLower(name[0]) && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_') && !ProtocolNames.Contains(name, StringComparer.Ordinal);

    /// <summary>The key of a role in a list of roles: the rule of <see cref="AppRoles"/> (a to z, digits, dash, underscore; at most 24; a letter first).</summary>
    public static bool RoleKeyOk(string? key) => key is { Length: >= 1 and <= 24 } && char.IsAsciiLetterLower(key[0]) && key.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-');

    public const int MaxRolesInExtra = 8;

    /// <summary>
    /// Checks the declared extras of a request by their kind and gives their canonical values (decision 405). <paramref name="given"/> reads a parameter (null or empty: not given; a parameter that is not declared is never read). An address passes
    /// <see cref="UriProblem"/> and must have the origin <paramref name="sameOriginAs"/> (the origin of <c>return</c>), and is kept in its <see cref="Canonical"/> form; roles are a comma list of distinct role keys, at most eight. The first fault is the text
    /// (English, for the error page of the granter); the values read so far are returned beside it.
    /// </summary>
    public static (IReadOnlyDictionary<string, string> Values, string? Error) CheckExtras(IReadOnlyList<ConnectExtra> declared, Func<string, string?> given, string sameOriginAs)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var extra in declared)
        {
            var raw = given(extra.Name);
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var (value, problem) = extra.Kind == ConnectExtraKind.Address ? AddressExtra(raw, sameOriginAs) : RolesExtra(raw);
            if (problem is not null) return (values, $"{extra.Name}: {problem}");
            values[extra.Name] = value!;
        }
        return (values, null);
    }

    private static (string? Value, string? Problem) AddressExtra(string raw, string sameOriginAs)
    {
        if (UriProblem(raw) is { } p) return (null, p);
        if (OriginOf(raw) != sameOriginAs) return (null, "the same origin as return, nothing else.");
        var canonical = Canonical(raw)!;
        return canonical.Length > MaxReturn ? (null, "the address is too long.") : (canonical, null);
    }

    private static (string? Value, string? Problem) RolesExtra(string raw)
    {
        if (raw.Length > 300) return (null, "too long.");
        var roles = raw.Split(',', StringSplitOptions.TrimEntries);
        if (roles.Length > MaxRolesInExtra || roles.Any(r => !RoleKeyOk(r))) return (null, $"a comma list of at most {MaxRolesInExtra} role keys (a to z, 0-9, dash, underscore; at most 24).");
        return roles.Distinct(StringComparer.Ordinal).Count() != roles.Length ? (null, "a role twice.") : (string.Join(',', roles), null);
    }

    /// <summary>
    /// The whole check of what an asking app proposes at the consent page: <see cref="Check"/>, then the extras the granter declared, then the granter's own check of them (<see cref="ConnectOptions.CheckExtras"/>). <paramref name="one"/> reads a parameter that
    /// was given exactly once. The request carries the checked extras; a text on failure, for the error page.
    /// </summary>
    public static (ConnectRequest? Request, string? Error) CheckRequest(ConnectOptions options, Func<string, string?> one)
    {
        var (request, error) = Check(one("app"), one("return"), one("want"), one("state"), one("code_challenge"), one("code_challenge_method"), options.Scopes, one("client_id"), one("newKey"));
        if (request is null || options.Extras.Count == 0) return (request, error);
        var (values, problem) = CheckExtras(options.Extras, one, request.Origin);
        if (problem is not null) return (null, problem);
        if (options.CheckExtras?.Invoke(request.Want, values) is { } refused) return (null, refused);
        return (request with { Extras = values }, null);
    }

    /// <summary>Appends fields to an address (an existing query stays); the values are encoded and a missing value is left out.</summary>
    public static string WithQuery(string uri, params (string Key, string? Value)[] fields)
    {
        var sb = new StringBuilder(uri);
        sb.Append(uri.Contains('?') ? '&' : '?');
        var first = true;
        foreach (var (k, v) in fields)
        {
            if (v is null) continue;
            if (!first) sb.Append('&');
            first = false;
            sb.Append(Uri.EscapeDataString(k)).Append('=').Append(Uri.EscapeDataString(v));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Checks what the app proposes; the request, or a short text (English, for the error page of the granter, never a redirect). Nothing is fetched. <c>want</c>: at least one scope the app declared; unknown ones are passed over, so a granter and an asker
    /// may know different scopes.
    /// </summary>
    public static (ConnectRequest? Request, string? Error) Check(string? app, string? ret, string? want, string? state, string? challenge, string? challengeMethod, IReadOnlyList<ConnectScope> declared, string? clientId = null, string? newKey = null)
    {
        if (newKey is not null and not "1") return (null, "newKey: 1, or left out.");
        if (clientId is not null && !ClientIdOk(clientId)) return (null, "client_id: kebab-case, 1 to 64 characters: lower case letters, digits and single dashes, not at the start or the end (C-18).");
        var name = string.IsNullOrWhiteSpace(app) ? null : app.Trim();
        if (name is not null && NameProblem(name) is { } np) return (null, np);
        if (ret is null) return (null, "return is missing.");
        if (UriProblem(ret) is { } rp) return (null, "return: " + rp);
        if (!StateShape(state)) return (null, "state: 22 to 128 characters (A-Z a-z 0-9 . _ ~ + / = -).");
        if (!ChallengeOk(challenge)) return (null, "code_challenge: missing or not an S256 challenge (43 characters, base64url).");
        if (challengeMethod != "S256") return (null, "code_challenge_method: S256 only.");
        var known = declared.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var wanted = (want ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(known.Contains).Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length == 0) return (null, "want: at least one of " + string.Join(", ", known) + " is required.");
        var canonical = Canonical(ret)!;
        if (canonical.Length > MaxReturn) return (null, "return: the address is too long.");       // the canonical form is what is stored and checked again at Allow
        return (new ConnectRequest(name, canonical, OriginOf(ret)!, state!, challenge!, wanted, clientId, newKey == "1"), null);
    }
}
