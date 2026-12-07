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

    public bool Enabled => Scopes.Count > 0;

    /// <summary>The value of an app that does not offer connect.</summary>
    public static ConnectOptions Off { get; } = new();

    public const int MaxScopes = 20;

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
    }
}

/// <summary>
/// What an asking app proposes at <c>GET /connect</c>, after the checks. <see cref="Return"/> is the canonical return address (host in punycode), <see cref="Origin"/> its origin, <see cref="GivenName"/> the app's claim, <see cref="ClientId"/> the id the app
/// says the hub knows it by (optional, <c>client_id</c>; the tool door compares the hub's <c>azp</c> with it). <see cref="NewKey"/> is <c>newKey=1</c>: the asking app wants the key of its origin renewed; without it a live key is kept (decision 369).
/// </summary>
public sealed record ConnectRequest(string? GivenName, string Return, string Origin, string State, string Challenge, string[] Want, string? ClientId = null, bool NewKey = false)
{
    public string Name => GivenName ?? (Uri.TryCreate(Origin, UriKind.Absolute, out var u) ? u.Authority : Origin);
}

/// <summary>A connected app: the origin it came from, the name it gave, the rights it holds, whether its key was revoked, and the id it gave for the hub (<see cref="ClientId"/>, null when it gave none), and the address of THIS app the grant named (<see cref="BaseUrl"/>, in the one form of an origin: what the hub's statement must name as its audience; null for an app connected before 1.3, which then cannot use a statement). Never the key, not even its hash.</summary>
public sealed record ConnectedApp(Guid Id, string Origin, string Name, string ReturnUri, string[] Scopes, DateTimeOffset LinkedAt, DateTimeOffset? RevokedAt, string? ClientId = null, string? BaseUrl = null);

/// <summary>What the person allowed: the request, the scopes ticked, whether a changed return address is accepted, and this app's public address as the browser used it (the <c>iss</c>).</summary>
public sealed record ConnectGrantInput(ConnectRequest Request, string[] Scopes, bool ReplaceReturn, string Iss);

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
public sealed record ConnectRedeemed(Guid AppId, string[] Scopes, string? Key, string Base, ConnectedApp App)
{
    public bool KeyKept => Key is null;
}
