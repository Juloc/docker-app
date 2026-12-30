using System.Text.Json.Nodes;

namespace Base.Accounts;

/// <summary>One right an app may grant to a connected app (CONTRACT-03): its name (the scope the asking app puts in <c>want</c>) and the key of the text the consent page shows for it, in German and English.</summary>
public sealed record ConnectScope(string Key, string TextKey)
{
    /// <summary>The scope of the tool door (1.3): the hub's <c>ai</c> app asks for it, and an app that grants it is reachable through the hub's statements (TOOL-02). An app that wants to be reachable that way lists it in <see cref="ConnectOptions.Scopes"/>.</summary>
    public const string ToolsKey = "tools";

    /// <summary>The scope <see cref="ToolsKey"/> with the base's own text for the consent page.</summary>
    public static ConnectScope Tools { get; } = new(ToolsKey, "connect.scope.tools");

    /// <summary>
    /// The scope <c>notify</c> (decision 399, the seam only): a hub that holds it may read the recent notifications this app has for a person, to show the notifications of all apps in one centre grouped by app. Only the name and its text exist: the door that
    /// answers (a key of this scope and the hub's signed statement for the person, as the tool door has) is not built yet, so an app that lists the scope grants a right nothing uses.
    /// </summary>
    public const string NotifyKey = "notify";

    /// <summary>The scope <see cref="NotifyKey"/> with the base's own text for the consent page.</summary>
    public static ConnectScope Notify { get; } = new(NotifyKey, "connect.scope.notify");

    /// <summary>
    /// The scope <c>jobs</c> (decision 785): a hub that holds it may follow the jobs with steps this app reports (<c>GET /api/jobs/v1</c>, the events of a run and the list of runs), to show an update of this app in its own page. It reads, it never starts or stops a job.
    /// An app that wants to be followed lists it in <see cref="ConnectOptions.Scopes"/>; without it the door answers 401 to everybody.
    /// </summary>
    public const string JobsKey = "jobs";

    /// <summary>The scope <see cref="JobsKey"/> with the base's own text for the consent page.</summary>
    public static ConnectScope Jobs { get; } = new(JobsKey, "connect.scope.jobs");
}

/// <summary>
/// Why a granter cannot give a right NOW (<see cref="ConnectOptions.CannotGive"/>, decision 1057): a short fixed <see cref="Code"/> (a to z, digits, underscore, at most 40) that the asking app is told, and the key of the one sentence the consent page shows under the right
/// (the texts of the granter, German and English). Two common reasons come with the base's own sentences; an app of the base knows their codes and says them in its own words.
/// </summary>
public sealed record ConnectUnavailable(string Code, string TextKey)
{
    /// <summary>No AI app is connected (code <c>no_ai</c>).</summary>
    public static ConnectUnavailable NoAi { get; } = new("no_ai", "connect.off.no_ai");

    /// <summary>The centre has no address yet (code <c>no_address</c>).</summary>
    public static ConnectUnavailable NoAddress { get; } = new("no_address", "connect.off.no_address");
}

/// <summary>A right that was asked for and not given because the granter could not give it (<c>missing</c> of the token answer, decision 1057): the right and the granter's short code, never a text of the granter.</summary>
public sealed record ConnectMissing(string Scope, string Code);

/// <summary>How an extra request parameter of connect is checked (decision 405): an address on the same origin as <c>return</c> (https, http only to this machine, no fragment), or a comma list of role keys.</summary>
public enum ConnectExtraKind { Address, Roles }

/// <summary>
/// One extra parameter of the connect request that a granter declares (decision 405), for example the sign-in addresses of a hub. The base checks it by its <see cref="Kind"/>, shows it on the consent page under <see cref="TextKey"/>, keeps the checked
/// value with the one-time code and gives it to <see cref="ConnectOptions.OnGranted"/> when the code is redeemed. A parameter that is not declared is ignored as before. <see cref="Name"/>: lower case letters, digits and underscore, at most 40.
/// </summary>
public sealed record ConnectExtra(string Name, ConnectExtraKind Kind, string TextKey)
{
    public static ConnectExtra SigninRedirect { get; } = new("signin_redirect", ConnectExtraKind.Address, "connect.extra.signin_redirect");
    public static ConnectExtra SigninPostLogout { get; } = new("signin_post_logout", ConnectExtraKind.Address, "connect.extra.signin_post_logout");
    public static ConnectExtra SigninBackchannelLogout { get; } = new("signin_backchannel_logout", ConnectExtraKind.Address, "connect.extra.signin_backchannel_logout");
    public static ConnectExtra SigninRoles { get; } = new("signin_roles", ConnectExtraKind.Roles, "connect.extra.signin_roles");

    /// <summary>The four extras of the hub's sign-in client (JulOS): <c>signin_redirect</c>, <c>signin_post_logout</c>, <c>signin_backchannel_logout</c> and <c>signin_roles</c>.</summary>
    public static IReadOnlyList<ConnectExtra> Signin { get; } = [SigninRedirect, SigninPostLogout, SigninBackchannelLogout, SigninRoles];
}

/// <summary>
/// What <see cref="ConnectOptions.OnGranted"/> is told, inside the transaction of the exchange: the app as it is after the change, whether this exchange MADE the key (always for an install), how it came (<see cref="Via"/>: <c>consent</c> or <c>install</c>),
/// the person who allowed it (null for an install), and the checked extras (the ones of the request, or the ones the install hook gave).
/// <para>
/// <see cref="ConnectedApp.Scopes"/> of <see cref="App"/> is EVERY right the key holds after this exchange, the kept ones and the asked ones. A hook that guards a right asks all of them, not only what is new: a reconnect that makes a new key
/// (<see cref="KeyMade"/>) hands every one of them to whoever holds the code. <see cref="ScopesBefore"/> and <see cref="GrantedByBefore"/> say what the connection was; a throw refuses the exchange and the old key stays.
/// </para>
/// </summary>
public sealed record ConnectGrant(ConnectedApp App, bool KeyMade, string Via, Guid? GrantedBy, IReadOnlyDictionary<string, string> Extras)
{
    public const string Consent = "consent", Install = "install", Own = "own";

    /// <summary>The rights the live connection of this origin held before this exchange; empty when there was none (a first connect, or its key was taken back).</summary>
    public IReadOnlyList<string> ScopesBefore { get; init; } = [];

    /// <summary>The person who had allowed the live connection before this exchange; null when there was none, it came from an install, or that person is gone.</summary>
    public Guid? GrantedByBefore { get; init; }
}

/// <summary>What the install hook is asked (<see cref="ConnectOptions.Install"/>): the code as the app sent it, the origin the app says it is (a lower case origin and nothing else), the address of the caller, and the live connection of that origin, if there is one.</summary>
public sealed record ConnectInstallCall(string Code, string Origin, string Ip, ConnectedApp? Existing);

/// <summary>
/// What an install code stands for, as the granter's hook decides it: the rights (at least one the app declares; the others are dropped), optionally the name, the id at the hub, this app's own public address (<see cref="Base"/>, else the address the request came
/// to) and the extras (names of <see cref="ConnectOptions.Extras"/> only).
/// </summary>
public sealed record ConnectInstallGrant(IReadOnlyList<string> Scopes, string? Name = null, string? ClientId = null, string? Base = null, IReadOnlyDictionary<string, string>? Extras = null);

/// <summary>
/// The answer of the install hook: a grant, or a refusal. <see cref="Known"/> says the code was one the granter made (so a failed try is worth a line in the history; a code nobody made is not), <see cref="Why"/> a short word for that line, never a value.
/// A refusal is committed with the hook's own writes (it may burn the code); an exception rolls everything back.
/// </summary>
public sealed record ConnectInstallResult(ConnectInstallGrant? Grant, bool Known = false, string? Why = null)
{
    public static ConnectInstallResult Granted(ConnectInstallGrant grant) => new(grant, true);
    public static ConnectInstallResult Refused(bool known = false, string? why = null) => new(null, known, why);
}

/// <summary>
/// What an app says about connect (<c>BaseAppOptions.Connect</c>). Without it, <c>/connect</c> and the API under <c>/api/connect</c> are not there at all. The scopes are the app's own and are declared here once; a request names only these.
/// </summary>
public sealed record ConnectOptions
{
    /// <summary>The rights the app grants, each with the text key of the consent page (the texts of the app, German and English).</summary>
    public IReadOnlyList<ConnectScope> Scopes { get; init; } = [];

    /// <summary>
    /// Extra fields of the answer of the exchange (the granter's own, for example the sign-in client of a hub): called once when a code is redeemed, after the key was made. It must be quick and never throw; its fields may not name
    /// <c>appId</c>, <c>scopes</c>, <c>key</c> or <c>base</c> (they are ignored). Null: the answer has only the fields of the protocol.
    /// </summary>
    public Func<ConnectedApp, IReadOnlyDictionary<string, JsonNode?>?>? Extra { get; init; }

    /// <summary>
    /// Like <see cref="Extra"/>, and it is used instead of it when set, but it also learns whether the key of the app was MADE by this exchange (<c>true</c>) or KEPT (<c>false</c>, a reconnect that only added rights, decision 369). A granter that
    /// hands over a second key of its own (the hub's <c>ai: {base, key}</c>) sends that key only when it made one, and otherwise <c>{base, keyKept: true}</c>: a key is never sent twice.
    /// </summary>
    public Func<ConnectedApp, bool, IReadOnlyDictionary<string, JsonNode?>?>? ExtraFor { get; init; }

    /// <summary>
    /// Like <see cref="ExtraFor"/>, and used before it (and before <see cref="Extra"/>) when set, but it may await: a granter that must read or write something of its own to make its fields (a second key, a client of a hub) does not need a trick around the
    /// synchronous hook. The same rules: a failure never reaches the answer (the key the person allowed is not lost, the answer has the fields of the protocol), and the reserved names are ignored. The token is the request's.
    /// </summary>
    public Func<ConnectedApp, bool, CancellationToken, ValueTask<IReadOnlyDictionary<string, JsonNode?>?>>? ExtraForAsync { get; init; }

    /// <summary>
    /// Runs INSIDE the transaction of every change of a grant that takes rights or the key away or adds rights, after the row changed, so what the granter keeps beside it (a second key, a table of its own) can never differ from the grant:
    /// the administrator takes the key back (<c>scopesAfter</c> empty), the app unlinks itself (<c>DELETE /api/connect/me</c>, <c>scopesAfter</c> empty), an exchange changes the scopes (rights added, or narrowed by a new key). An exchange that
    /// leaves the scopes as they were (a new key with the same rights, a kept key and nothing added) does not call it. It gets the open transaction (<see cref="Base.Data.SqlTx"/>: its statements are part of the change; it is not to be committed or
    /// rolled back by the hook), the app as it is AFTER the change, and the scopes before and after. If it throws, the whole change is undone (the key, the history entry, the proof) and the caller gets the normal error of that door or page.
    /// </summary>
    public Func<Base.Data.SqlTx, ConnectedApp, IReadOnlyList<string>, IReadOnlyList<string>, CancellationToken, ValueTask>? OnChanged { get; init; }

    /// <summary>Extra parameters of the request this granter takes (decision 405). Checked by the base, shown on the consent page, stored with the code. Empty: no extra is taken.</summary>
    public IReadOnlyList<ConnectExtra> Extras { get; init; } = [];

    /// <summary>
    /// The granter's own check of the extras a request carries, after the base's: the scopes asked for and the checked extras. A text (English, shown on the error page of the granter, never a redirect) when they do not fit together, else null;
    /// a hub says here that <c>signin</c> needs <c>signin_redirect</c> and <c>signin_roles</c>. Pure and quick: it runs on the page, at Allow, and for an install.
    /// </summary>
    public Func<IReadOnlyList<string>, IReadOnlyDictionary<string, string>, string?>? CheckExtras { get; init; }

    /// <summary>
    /// Runs INSIDE the transaction of the exchange (a consent's and an install's), at EVERY exchange also one that changes no right, after the key was made and <see cref="OnChanged"/> ran, so what the granter makes beside the key (a sign-in client of a hub) can never differ from the grant. It gets the open
    /// transaction (not to be committed or rolled back), the <see cref="ConnectGrant"/> and may answer fields of the token answer (<c>signin</c>, its own; the reserved names are ignored, they win over the fields of <see cref="ExtraForAsync"/>).
    /// When it throws the whole exchange is undone (no key, the code stays unused) and the app is told <c>server_error</c>.
    /// </summary>
    public Func<Base.Data.SqlTx, ConnectGrant, CancellationToken, ValueTask<IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode?>?>>? OnGranted { get; init; }

    /// <summary>
    /// The install grant (<c>POST /api/connect/token</c> with <c>grant: "install"</c>, no browser): without it the door refuses the grant. The hook checks and spends the install code the granter made (one time, short lived, bound to the origin; the base stores
    /// nothing of it), inside the transaction of the exchange, and says what it stands for. Every other rule of the exchange stays: wrong tries are counted per address, the key is always fresh and shown once, <see cref="OnChanged"/> and <see cref="OnGranted"/> run.
    /// </summary>
    public Func<Base.Data.SqlTx, ConnectInstallCall, CancellationToken, ValueTask<ConnectInstallResult>>? Install { get; init; }

    /// <summary>
    /// Says per right whether it cannot be given NOW (decision 1057): <c>(scope, origin of the asking app, token)</c>, null: it can. Asked for the consent page, at Allow and again inside the exchange (and for an install). A right that cannot be given is written
    /// without a tick and is never granted, whatever a post claims; the exchange leaves it out, names it in <c>missing</c> and gives the rest. It must be quick, must not write and should not throw. A right the key already HOLDS stays on a reconnect (a reconnect
    /// never takes one away): <see cref="OnGranted"/> and the extra hooks then leave out what they cannot make for it instead of throwing. Null: everything as without it.
    /// </summary>
    public Func<string, string, CancellationToken, ValueTask<ConnectUnavailable?>>? CannotGive { get; init; }

    /// <summary>The ones of <paramref name="scopes"/> that cannot be given now to the app of <paramref name="origin"/>, each with why; empty without <see cref="CannotGive"/>. A code that is not of the fixed shape becomes <c>unavailable</c>.</summary>
    public async ValueTask<IReadOnlyDictionary<string, ConnectUnavailable>> UnavailableAsync(IEnumerable<string> scopes, string origin, CancellationToken ct)
    {
        var off = new Dictionary<string, ConnectUnavailable>(StringComparer.Ordinal);
        if (CannotGive is null) return off;
        foreach (var scope in scopes)
            if (await CannotGive(scope, origin, ct) is { } why)
                off[scope] = ConnectRules.MissingCodeOk(why.Code) ? why : why with { Code = "unavailable" };
        return off;
    }

    public bool Enabled => Scopes.Count > 0;

    /// <summary>The value of an app that does not offer connect.</summary>
    public static ConnectOptions Off { get; } = new();

    public const int MaxScopes = 20;
    public const int MaxExtras = 8;

    /// <summary>Stops the start for a scope that cannot be used: a name that is not a plain word, a text key that is empty, a name twice.</summary>
    public void Check()
    {
        if (Scopes.Count > MaxScopes) throw new InvalidOperationException($"Connect: at most {MaxScopes} scopes.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in Scopes)
        {
            if (!ConnectRules.ScopeNameOk(s.Key)) throw new InvalidOperationException($"Connect: the scope '{s.Key}' is not a plain name (letters, digits, dot, dash, underscore; at most 40).");
            if (string.IsNullOrWhiteSpace(s.TextKey)) throw new InvalidOperationException($"Connect: the scope '{s.Key}' has no text key for the consent page.");
            if (!seen.Add(s.Key)) throw new InvalidOperationException($"Connect: the scope '{s.Key}' is declared twice.");
        }
        if (Extras.Count > MaxExtras) throw new InvalidOperationException($"Connect: at most {MaxExtras} extras.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in Extras)
        {
            if (!ConnectRules.ExtraNameOk(e.Name)) throw new InvalidOperationException($"Connect: the extra '{e.Name}' is not a plain name (lower case letters, digits, underscore; at most 40) or is one the protocol uses.");
            if (!Enum.IsDefined(e.Kind)) throw new InvalidOperationException($"Connect: the extra '{e.Name}' has no known kind.");
            if (string.IsNullOrWhiteSpace(e.TextKey)) throw new InvalidOperationException($"Connect: the extra '{e.Name}' has no text key for the consent page.");
            if (!names.Add(e.Name)) throw new InvalidOperationException($"Connect: the extra '{e.Name}' is declared twice.");
        }
    }
}

/// <summary>
/// What an asking app proposes at <c>GET /connect</c>, after the checks. <see cref="Return"/> is the canonical return address (host in punycode), <see cref="Origin"/> its origin, <see cref="GivenName"/> the app's claim, <see cref="ClientId"/> the id the app
/// says the hub knows it by (optional, <c>client_id</c>; the tool door compares the hub's <c>azp</c> with it). <see cref="NewKey"/> is <c>newKey=1</c>: the asking app wants the key of its origin renewed; without it a live key is kept (decision 369).
/// </summary>
public sealed record ConnectRequest(string? GivenName, string Return, string Origin, string State, string Challenge, string[] Want, string? ClientId = null, bool NewKey = false, IReadOnlyDictionary<string, string>? Extras = null)
{
    /// <summary>The checked extras of the request (decision 405): the canonical values of the parameters the granter declared and the app gave; empty when there are none.</summary>
    public IReadOnlyDictionary<string, string> ExtraValues => Extras ?? EmptyExtras;

    private static readonly IReadOnlyDictionary<string, string> EmptyExtras = new Dictionary<string, string>();

    public string Name => GivenName ?? (Uri.TryCreate(Origin, UriKind.Absolute, out var u) ? u.Authority : Origin);
}

/// <summary>A connected app: the origin it came from, the name it gave, the rights it holds, whether its key was revoked, and the id it gave for the hub (<see cref="ClientId"/>, null when it gave none), and the address of THIS app the grant named (<see cref="BaseUrl"/>, in the one form of an origin: what the hub's statement must name as its audience; null for an app connected before 1.3, which then cannot use a statement). Never the key, not even its hash.</summary>
public sealed record ConnectedApp(Guid Id, string Origin, string Name, string ReturnUri, string[] Scopes, DateTimeOffset LinkedAt, DateTimeOffset? RevokedAt, string? ClientId = null, string? BaseUrl = null);

/// <summary>What the person allowed: the request, the scopes ticked, whether a changed return address is accepted, and this app's public address as the browser used it (the <c>iss</c>).</summary>
public sealed record ConnectGrantInput(ConnectRequest Request, string[] Scopes, bool ReplaceReturn, string Iss);

/// <summary>What the install exchange needs: the code the granter made and the origin the app says it is (<c>POST /api/connect/token</c> with <c>grant: "install"</c>), and this app's own address as the request came to it (the fallback of <see cref="ConnectInstallGrant.Base"/>).</summary>
public sealed record ConnectInstallInput(string Code, string Origin, string RequestBase);

/// <summary>The rights a granter adds to a live link (<c>WidenConnect</c>): the origin of the connected app and the rights to add.</summary>
public sealed record ConnectWidenInput(string Origin, string[] Scopes);

/// <summary>The one-time code of a grant, and whether the origin was connected before.</summary>
public sealed record ConnectGranted(string Code, bool Reconnect);

/// <summary>
/// What the exchange of a code needs: the code, the verifier and the return address, as the asking app's server sends them. <see cref="HeldKey"/> is set only when the asking app sent the marker <c>keyKeep=1</c> AND a Bearer key: the key it holds for this
/// granter. The granter keeps its key only when that is the live key of this very origin (decision 369); anything else makes a fresh key.
/// </summary>
public sealed record ConnectRedeemInput(string Code, string Verifier, string Return, string? HeldKey = null);

/// <summary>
/// What the exchange gives. <see cref="Key"/> is the key, once, in here and nowhere else (the database keeps only its hash), when this exchange MADE one; it is null when the app's live key was KEPT (a reconnect, decision 369): a key is never
/// given twice. <see cref="Scopes"/> are all the rights the key holds now (what was kept and what was added).
/// </summary>
public sealed record ConnectRedeemed(Guid AppId, string[] Scopes, string? Key, string Base, ConnectedApp App, IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode?>? Extra = null, IReadOnlyList<ConnectMissing>? Missing = null)
{
    public bool KeyKept => Key is null;
}
