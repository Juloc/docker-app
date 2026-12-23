using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Data;
using Base.Service;
using Npgsql;

namespace Base.Web;

/// <summary>The two paths of the connect of an outside account (listed with their proofs in <see cref="RawDoors.Outside"/>). Outside <c>/api</c> on purpose: the callback is a navigation from the provider, and an own door under <c>/api</c> reads no session.</summary>
public static class OutsidePaths
{
    public const string ConnectPattern = "/outside/{provider}/connect", CallbackPattern = "/outside/{provider}/callback";

    public static string Connect(string provider) => $"/outside/{provider}/connect";

    /// <summary>The address the person's browser comes back to, which an administrator also enters at the provider as the redirect address of the client.</summary>
    public static string Callback(string provider) => $"/outside/{provider}/callback";

    /// <summary>The guide page of an administrator for a provider that has one (<see cref="OutsideProvider.HasGuide"/>), under the page of the clients: a page of the settings, not a door.</summary>
    public static string Guide(string provider) => $"/settings/outside/{provider}/setup";

    /// <summary>Where the guide's drop posts the provider's client file.</summary>
    public static string ClientUpload(string provider) => $"/settings/outside/{provider}/client";
}

/// <summary>
/// Who the outside account is: a label that is the same for the same account every time and different for another (an account id, an address). The app's hook reads it after the exchange; the base keeps it unique per provider (one person per account)
/// and never shows it in a log. It is the label of the account, not a secret, but it may be personal: it never enters an address or a history line.
/// </summary>
public sealed record OutsideIdentity(string Label);

/// <summary>
/// What the app's hook gets when a connection of a person ends (<see cref="OutsideProvider.OnDisconnect"/>): the transaction the connection is deleted in, the person and the number of the account (<see cref="OutsideAccountView.Id"/>).
/// </summary>
public sealed record OutsideDisconnected(SqlTx Tx, Guid UserId, string Provider, Guid Account);

/// <summary>What the app's hook gets to tell which account a fresh grant is for: the access token, once, and the base's own client of the network (no redirect, a time limit). The hook must not keep or log the token.</summary>
public sealed record OutsideAccountRequest(string Provider, string AccessToken, HttpClient Http);

/// <summary>
/// One outside provider an app connects people to (OAuth 2, authorization code with PKCE S256; decision 367): where to send the person, where the base exchanges and revokes, what it asks for and where the person lands afterwards.
/// An app names its providers in <see cref="BaseAppOptions.Outside"/>; without one nothing of this is mapped. The scopes are the app's own and must come back exactly as asked (a grant with more or less is refused and revoked).
/// </summary>
/// <param name="Name">Lower case letters, digits and dash, starting with a letter, at most 40: it is in the paths (<see cref="OutsidePaths"/>), the tables and the names of the cookie.</param>
/// <param name="AuthorizeUrl">The provider's authorization address (the person's browser goes there). Https; http only to this machine in Development.</param>
/// <param name="TokenUrl">Where the server exchanges a code and refreshes a token.</param>
/// <param name="RevokeUrl">Where the server revokes a token (RFC 7009).</param>
/// <param name="Scopes">What the app asks for, each a plain token without space.</param>
/// <param name="ReturnPath">A path of this app (local, checked at start) where the person lands after the callback, with <c>?outside=&lt;provider&gt;&amp;result=ready|denied|failed|noclient</c>. The app's page there finishes the connect (<c>FinishOutsideConnect</c>) and says what happened.</param>
public sealed partial record OutsideProvider(string Name, string AuthorizeUrl, string TokenUrl, string RevokeUrl, IReadOnlyList<string> Scopes, string ReturnPath)
{
    /// <summary>Extra fields of the authorization address (Google: <c>access_type=offline</c>). Never one of the fields the base writes itself.</summary>
    public IReadOnlyDictionary<string, string> AuthorizeParams { get; init; } = new Dictionary<string, string>();

    /// <summary>The most accounts of this provider an app may let one person connect.</summary>
    public const int MaxAccountsLimit = 5;

    /// <summary>
    /// How many accounts of this provider ONE person may connect (decision 912), 1 to <see cref="MaxAccountsLimit"/>. 1 (the default): one account, and another one replaces it. More: the app opts in; a start adds an account beside the ones there are, and
    /// each has its own id, tokens, state and disconnect (<see cref="OutsideStore.ListAsync"/>).
    /// </summary>
    public int MaxAccounts { get; init; } = 1;

    /// <summary>
    /// Larger sets of permissions a person may give ONE connected account later, each under a plain name (<c>["write"] = [...]</c>). A start names one (<see cref="OutsideAsk.ScopeSet"/>, form field <c>more</c>); only a name from here is taken, never a scope
    /// from a request. What is asked then is <see cref="Scopes"/>, the sets the account holds already and the named one, and the grant must be exactly that.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ScopeSets { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>What a flow asks: <see cref="Scopes"/>, the declared sets <paramref name="held"/> (the account's scopes) holds in full, and the set <paramref name="more"/>. Null when <paramref name="more"/> is not a set of this provider.</summary>
    internal IReadOnlyList<string>? AskedScopes(IEnumerable<string> held, string? more)
    {
        if (more is not null && !ScopeSets.ContainsKey(more)) return null;
        var has = held.ToHashSet(StringComparer.Ordinal);
        var sets = ScopeSets.Where(x => x.Key == more || x.Value.All(has.Contains)).OrderBy(x => x.Key, StringComparer.Ordinal);
        return [.. Scopes.Concat(sets.SelectMany(x => x.Value)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The permission a person needs to connect (default: any signed-in person). An app that sends a person's data out names the permission to change it.</summary>
    public string Permission { get; init; } = Permissions.Session;

    /// <summary>
    /// How the app tells which account a grant is for: called once with the fresh access token, before anything is kept. Null or an exception is "account unknown": nothing is kept and the grant is revoked (one account per person and one person per account
    /// cannot be checked otherwise). Required.
    /// </summary>
    public Func<OutsideAccountRequest, CancellationToken, Task<OutsideIdentity?>>? ReadAccount { get; init; }

    /// <summary>
    /// Where the app forgets what it keeps for one account (decision 912): called once for every connection the base ends, INSIDE the transaction that deletes it (<see cref="OutsideDisconnected.Tx"/>), so both happen or neither: a disconnect, another account that
    /// replaced the one of an app with one account, the removal of the client, the hub's order to end its grant. Not for a person who is deleted (the app's rows reference <c>users</c> with <c>on delete cascade</c>). Only statements on the given transaction, no call
    /// over the network; a hook that throws keeps the connection.
    /// </summary>
    public Func<OutsideDisconnected, CancellationToken, Task>? OnDisconnect { get; init; }

    /// <summary>Tells the app's hook inside <paramref name="tx"/>. A failing statement of the hook is not taken for one of the base (a unique value there is not "account in use").</summary>
    internal async Task ForgottenAsync(SqlTx tx, Guid userId, Guid account, CancellationToken ct)
    {
        if (OnDisconnect is null) return;
        try { await OnDisconnect(new OutsideDisconnected(tx, userId, Name, account), ct); }
        catch (PostgresException e) { throw new InvalidOperationException($"The disconnect hook of the outside provider '{Name}' failed.", e); }
    }

    /// <summary>
    /// The APIs the guide page tells the administrator to turn on in the provider's console (their host names, <c>tasks.googleapis.com</c>), one link each. <see cref="OutsideProviders.Google"/> fills it from the scopes; an app that asks for scopes
    /// the base does not know names the APIs itself.
    /// </summary>
    public IReadOnlyList<string> GuideApis { get; init; } = [];

    /// <summary>Whether the base has a step-by-step guide for this provider (<see cref="OutsidePaths.Guide"/>): today Google only.</summary>
    public bool HasGuide => Name == OutsideProviders.GoogleName;

    public string ConnectPath => OutsidePaths.Connect(Name);
    public string CallbackPath => OutsidePaths.Callback(Name);

    public string ScopeText => string.Join(' ', Scopes);

    /// <summary>The host of the authorization address: the only host the connect door sends a person to (<see cref="Base.Ui.OutRedirect"/>).</summary>
    public string AuthorizeHost => new Uri(AuthorizeUrl).IdnHost;

    private static readonly string[] Reserved = ["response_type", "client_id", "redirect_uri", "scope", "state", "code_challenge", "code_challenge_method"];

    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex NameShape();

    public static bool NameOk(string? name) => name is not null && NameShape().IsMatch(name);

    /// <summary>What is wrong with this provider, or null. <paramref name="development"/>: an address of this machine over http is allowed (the stand-in).</summary>
    public string? Problem(bool development)
    {
        if (!NameOk(Name)) return $"the name '{Name}' is not lower case letters, digits and dashes (at most 40).";
        if (Name.EndsWith("-hub", StringComparison.Ordinal)) return $"the name '{Name}' ends in -hub, which is how the base names the copy of a hub's client.";
        foreach (var (what, url) in new[] { ("AuthorizeUrl", AuthorizeUrl), ("TokenUrl", TokenUrl), ("RevokeUrl", RevokeUrl) })
        {
            if (ConnectRules.UriProblem(url) is { } p) return $"{what}: {p}";
            if (url.StartsWith("http:", StringComparison.OrdinalIgnoreCase) && !development) return $"{what}: http is only for this machine in Development.";
        }
        static bool BadScopes(IReadOnlyList<string> scopes) => scopes.Count is 0 or > 20 || scopes.Any(s => string.IsNullOrEmpty(s) || s.Length > 200 || s.Any(c => c <= ' ' || c == 0x7f));
        if (BadScopes(Scopes)) return "Scopes: one to twenty names without space or control character.";
        if (ScopeSets.Count > 10 || ScopeSets.Any(x => !NameOk(x.Key) || BadScopes(x.Value))) return "ScopeSets: at most ten sets, each with a plain name (as a provider's) and one to twenty names without space or control character.";
        if (MaxAccounts is < 1 or > MaxAccountsLimit) return $"MaxAccounts: 1 to {MaxAccountsLimit}.";
        if (!RequestChecks.IsLocalPath(ReturnPath) || ReturnPath.Length > 200) return "ReturnPath: a path of this app (starts with one slash).";
        if (AuthorizeParams.Keys.Any(k => Reserved.Contains(k, StringComparer.OrdinalIgnoreCase) || k.Length is 0 or > 60 || k.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))) return "AuthorizeParams: a name that is not plain or one the base writes itself.";
        if (AuthorizeParams.Values.Any(v => v.Length > 200 || v.Any(char.IsControl))) return "AuthorizeParams: a value that is too long or holds a control character.";
        if (string.IsNullOrWhiteSpace(Permission)) return "Permission is empty.";
        if (ReadAccount is null) return "ReadAccount: say how the account is told (one account per person and one person per account cannot be checked without it).";
        return null;
    }

    /// <summary>
    /// The address the person lands on after the callback: the app's return path with the provider and a result word (<c>ready</c>, <c>denied</c>, <c>failed</c>, <c>noclient</c>). Built only from the local path the app named and a fixed set of words,
    /// never from anything the provider sent.
    /// </summary>
    public string LandingFor(string result)
    {
        if (result is not ("ready" or "denied" or "failed" or "noclient")) throw new ArgumentOutOfRangeException(nameof(result));
        return ConnectRules.WithQuery(ReturnPath, ("outside", Name), ("result", result));
    }
}

/// <summary>The providers the base has a configuration for. A provider is the app's call (<see cref="OutsideProviders.Google"/> gives the first config); the app adds its scopes, its return path and its hook.</summary>
public static class OutsideProviders
{
    public const string GoogleName = "google";

    /// <summary>
    /// Google (read 2026-12-04 on developers.google.com/identity/protocols/oauth2/web-server: the addresses, <c>access_type=offline</c> for a refresh token, <c>prompt</c> with <c>consent</c> and <c>select_account</c>). Asks for a refresh token
    /// (<c>access_type=offline</c>), shows the consent every time and lets the person choose the account (<c>prompt=consent select_account</c>), and does not widen the grant by what the person gave this client before
    /// (<c>include_granted_scopes=false</c>), so the scopes that come back are the ones asked for.
    /// </summary>
    public static OutsideProvider Google(IEnumerable<string> scopes, string returnPath, Func<OutsideAccountRequest, CancellationToken, Task<OutsideIdentity?>> readAccount, string permission = Permissions.Session, IEnumerable<string>? guideApis = null)
    {
        var asked = scopes.ToArray();
        return new(GoogleName, "https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token", "https://oauth2.googleapis.com/revoke", asked, returnPath)
        {
            GuideApis = guideApis is null ? GoogleApis(asked) : [.. guideApis],
            AuthorizeParams = new Dictionary<string, string> { ["access_type"] = "offline", ["prompt"] = "consent select_account", ["include_granted_scopes"] = "false" },
            ReadAccount = readAccount,
            Permission = permission,
        };
    }

    private const string GoogleScopePrefix = "https://www.googleapis.com/auth/";

    /// <summary>The APIs of the Google scopes the base knows (<c>…/auth/tasks*</c> is <c>tasks.googleapis.com</c>, <c>…/auth/calendar*</c> is <c>calendar-json.googleapis.com</c>, <c>…/auth/drive*</c> is <c>drive.googleapis.com</c>); a scope it does not know adds nothing.</summary>
    internal static IReadOnlyList<string> GoogleApis(IEnumerable<string> scopes) =>
        [.. scopes.Where(s => s.StartsWith(GoogleScopePrefix, StringComparison.Ordinal)).Select(s => s[GoogleScopePrefix.Length..])
            .Select(name => name.StartsWith("tasks", StringComparison.Ordinal) ? "tasks.googleapis.com" : name.StartsWith("calendar", StringComparison.Ordinal) ? "calendar-json.googleapis.com" : name.StartsWith("drive", StringComparison.Ordinal) ? "drive.googleapis.com" : null)
            .OfType<string>().Distinct()];
}

/// <summary>What an app says about outside accounts (<see cref="BaseAppOptions.Outside"/>): its providers. Without a provider nothing is mapped (no door, no worker).</summary>
public sealed record OutsideOptions(IReadOnlyList<OutsideProvider> Providers)
{
    public bool Enabled => Providers.Count > 0;

    public static OutsideOptions Off { get; } = new([]);

    public const int MaxProviders = 10;

    /// <summary>Stops the start for a provider that cannot be used.</summary>
    public void Check(bool development)
    {
        if (Providers.Count > MaxProviders) throw new InvalidOperationException($"Outside accounts: at most {MaxProviders} providers.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in Providers)
        {
            if (p.Problem(development) is { } problem) throw new InvalidOperationException($"Outside accounts: provider '{p.Name}': {problem}");
            if (!seen.Add(p.Name)) throw new InvalidOperationException($"Outside accounts: the provider '{p.Name}' is named twice.");
        }
    }
}

/// <summary>The providers of this app by name (the configuration the app gave, with the stand-in's addresses in place of the real ones while the stand-in is on).</summary>
public sealed class OutsideRegistry(IReadOnlyList<OutsideProvider> providers)
{
    public IReadOnlyList<OutsideProvider> All => providers;

    public bool Enabled => providers.Count > 0;

    public OutsideProvider? Find(string? name) => name is null ? null : providers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));
}
