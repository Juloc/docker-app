namespace Base.Web;

/// <summary>What a request to an endpoint that is not a page proves, instead of the session and the form token a page's post carries (SEC-03, SEC-04).</summary>
public enum DoorProof
{
    /// <summary>Nothing: the answer says nothing private (health, about).</summary>
    None,

    /// <summary>The form of the app's own page: an Origin of this host (or <c>null</c> with <c>Sec-Fetch-Site: same-origin</c>), no session needed.</summary>
    Origin,

    /// <summary>The form of the app's own page of a signed-in person: the same Origin, the session, and the session's form token.</summary>
    Session,

    /// <summary>The state of a flow this browser began and the cookie that binds it: a GET that signs somebody in, because the hub sends the browser there.</summary>
    State,

    /// <summary>A signed token of the hub, checked against its keys: a POST from the hub's server, which cannot carry an Origin or a form token.</summary>
    Signature,

    /// <summary>A one-time code of a grant with its verifier (PKCE S256) and the return address it was bound to: the exchange of the connect protocol, a POST from the asking app's server. Wrong tries are counted per address before anything is compared (CONTRACT-03).</summary>
    Code,

    /// <summary>The key of a connected app as a Bearer token: the app unlinks itself. Wrong keys are counted per address before the key is compared (CONTRACT-03).</summary>
    Key,

    /// <summary>An access token of a person as a Bearer token: the tool door. The session cookie is never read; wrong tokens are counted per address before anything else (TOOL-02, SEC-07).</summary>
    Bearer,
}

/// <summary>One endpoint of the 1.0 host that is not a page.</summary>
public sealed record RawDoor(string Method, string Path, DoorProof Proof);

/// <summary>
/// The endpoints of the 1.0 host that are not pages, ALL of them, in ONE place (SEC-03). A page guards itself in the pipeline (session, permission, origin, form token); these
/// answer without it, each by the proof its kind names: a path is here with its method, and a test reads the endpoints the host really maps and fails for one that is not on this list (or is on it and not mapped). The paths of the hub are the
/// same as in 0.x, because the hub knows them (<see cref="HubPaths"/>).
/// </summary>
public static class RawDoors
{
    public const string Health = "/api/health", About = "/api/about";

    public static readonly IReadOnlyList<RawDoor> All =
    [
        new("GET", Health, DoorProof.None),
        new("GET", About, DoorProof.None),
        new("POST", HubPaths.Begin, DoorProof.Origin),
        new("GET", HubPaths.Callback, DoorProof.State),
        new("POST", HubPaths.BackChannelLogout, DoorProof.Signature),
        new("POST", HubPaths.Confirm, DoorProof.Session),
        new("POST", ToolPaths.Mcp, DoorProof.Bearer),
    ];

    /// <summary>The two endpoints of the connect protocol, mapped only while the app offers connect (<c>BaseAppOptions.Connect</c>, CONTRACT-03); without it they are not there. Their paths are reserved either way (no own door may lie on them).</summary>
    public static readonly IReadOnlyList<RawDoor> Connect =
    [
        new("POST", ConnectPaths.Token, DoorProof.Code),
        new("DELETE", ConnectPaths.Me, DoorProof.Key),
    ];

    /// <summary>The raw doors this app maps: always the first list, the connect doors only with <c>BaseAppOptions.Connect</c>.</summary>
    public static IReadOnlyList<RawDoor> Of(BaseAppOptions options) => options.Connect is { Enabled: true } ? [.. All, .. Connect] : All;

    /// <summary>Every path the base may serve below /api: what no own door and no declared endpoint may lie on, whether the app offers connect or not.</summary>
    public static IEnumerable<string> Reserved => All.Concat(Connect).Select(d => d.Path);

    /// <summary>The largest body any of these takes (a form of a few short fields, or one signed token), as for the sign-in.</summary>
    public const int MaxBody = 4096;
}
