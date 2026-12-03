using System.Text.Json.Nodes;

namespace Base.Accounts;

/// <summary>One right an app may grant to a connected app (CONTRACT-03): its name (the scope the asking app puts in <c>want</c>) and the key of the text the consent page shows for it, in German and English.</summary>
public sealed record ConnectScope(string Key, string TextKey)
{
    /// <summary>The scope of the tool door (1.3): the hub's <c>ai</c> app asks for it, and an app that grants it is reachable through the hub's statements (TOOL-02). An app that wants to be reachable that way lists it in <see cref="ConnectOptions.Scopes"/>.</summary>
    public const string ToolsKey = "tools";

    /// <summary>The scope <see cref="ToolsKey"/> with the base's own text for the consent page.</summary>
    public static ConnectScope Tools { get; } = new(ToolsKey, "connect.scope.tools");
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
/// says the hub knows it by (optional, <c>client_id</c>; the tool door compares the hub's <c>azp</c> with it).
/// </summary>
public sealed record ConnectRequest(string? GivenName, string Return, string Origin, string State, string Challenge, string[] Want, string? ClientId = null)
{
    public string Name => GivenName ?? (Uri.TryCreate(Origin, UriKind.Absolute, out var u) ? u.Authority : Origin);
}

/// <summary>A connected app: the origin it came from, the name it gave, the rights it holds, whether its key was revoked, and the id it gave for the hub (<see cref="ClientId"/>, null when it gave none), and the address of THIS app the grant named (<see cref="BaseUrl"/>, in the one form of an origin: what the hub's statement must name as its audience; null for an app connected before 1.3, which then cannot use a statement). Never the key, not even its hash.</summary>
public sealed record ConnectedApp(Guid Id, string Origin, string Name, string ReturnUri, string[] Scopes, DateTimeOffset LinkedAt, DateTimeOffset? RevokedAt, string? ClientId = null, string? BaseUrl = null);

/// <summary>What the person allowed: the request, the scopes ticked, whether a changed return address is accepted, and this app's public address as the browser used it (the <c>iss</c>).</summary>
public sealed record ConnectGrantInput(ConnectRequest Request, string[] Scopes, bool ReplaceReturn, string Iss);

/// <summary>The one-time code of a grant, and whether the origin was connected before.</summary>
public sealed record ConnectGranted(string Code, bool Reconnect);

/// <summary>What the exchange of a code needs: the code, the verifier and the return address, as the asking app's server sends them.</summary>
public sealed record ConnectRedeemInput(string Code, string Verifier, string Return);

/// <summary>What the exchange gives, once: the key is in here and nowhere else (the database keeps only its hash).</summary>
public sealed record ConnectRedeemed(Guid AppId, string[] Scopes, string Key, string Base, ConnectedApp App);
