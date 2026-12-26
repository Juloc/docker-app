using Base.Ui;

namespace Base.Web;

/// <summary>What a request to an endpoint that is not a page proves, instead of the session and the form token a page's post carries (SEC-03, SEC-04).</summary>
public enum DoorProof
{
    /// <summary>Nothing: the answer says nothing private (health, about).</summary>
    None,

    /// <summary>The form of the app's own page: an Origin of this host (or <c>null</c> with <c>Sec-Fetch-Site: same-origin</c>), no session needed. The JSON doors of a script (the passkey sign-in) take the Origin of this host and the header <c>X-Base: 1</c> instead of a form.</summary>
    Origin,

    /// <summary>The form of the app's own page of a signed-in person: the same Origin, the session, and the session's form token. The JSON doors of a script (the passkey ceremony) send the header <c>X-Base: 1</c> in place of the form token (SEC-04).</summary>
    Session,

    /// <summary>The state of a flow this browser began and the cookie that binds it: a GET that signs somebody in, because the hub sends the browser there.</summary>
    State,

    /// <summary>A signed token of the hub, checked against its keys: a POST from the hub's server, which cannot carry an Origin or a form token.</summary>
    Signature,

    /// <summary>A one-time code of a grant with its verifier (PKCE S256) and the return address it was bound to: the exchange of the connect protocol, a POST from the asking app's server. Wrong tries are counted per address before anything is compared (CONTRACT-03).</summary>
    Code,

    /// <summary>The key of the hosting platform (<c>MAT_API_KEY</c>) in the header <c>X-Api-Key</c>, compared in constant time; without that variable every such door answers 401 (decision 782, CONTRACT-05). Wrong tries are counted per address.</summary>
    Platform,

    /// <summary>The key of a connected app as a Bearer token: the app unlinks itself. Wrong keys are counted per address before the key is compared (CONTRACT-03).</summary>
    Key,

    /// <summary>An access token of a person as a Bearer token: the tool door. The session cookie is never read; wrong tokens are counted per address before anything else (TOOL-02, SEC-07).</summary>
    Bearer,

    /// <summary>The token of a link in the address (the public door of a shared file, FILE-04): no session, no Origin (it is a plain GET from anywhere). The token is shape-checked, then looked up by its hash; wrong tries are counted per address, and everything that does not open is one 404.</summary>
    Link,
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

    /// <summary>The description for a hosting platform (<c>GET /api</c>, anonymous) and the doors that need its key (decision 782): the state, the connections and the buttons.</summary>
    public const string Platform = "/api", PlatformState = "/api/state", PlatformStateKey = "/api/state/{key}", PlatformConnections = "/api/connections", PlatformAction = "/api/actions/{id}", PlatformConfigure = "/api/configure";

    public static readonly IReadOnlyList<RawDoor> All =
    [
        new("GET", Health, DoorProof.None),
        new("GET", About, DoorProof.None),
        new("GET", Platform, DoorProof.None),
        new("GET", PlatformState, DoorProof.Platform),
        new("GET", PlatformStateKey, DoorProof.Platform),
        new("GET", PlatformConnections, DoorProof.Platform),
        new("POST", PlatformAction, DoorProof.Platform),
        new("POST", HubPaths.Begin, DoorProof.Origin),
        new("GET", HubPaths.Callback, DoorProof.State),
        new("GET", HubPaths.Continue, DoorProof.State),        // the cookie of a sign-in of the hub that waits for its next step: join, or start new
        new("POST", HubPaths.BackChannelLogout, DoorProof.Signature),
        new("POST", HubPaths.AiChoice, DoorProof.Signature),           // the hub reads and sets a person's two AI switches (decision 1064)
        new("POST", OidcPaths.Begin, DoorProof.Origin),
        new("GET", OidcPaths.Callback, DoorProof.State),
        new("GET", OidcPaths.SignedOut, DoorProof.None),
        new("POST", OidcPaths.BackChannelLogout, DoorProof.Signature),
        new("POST", ToolPaths.Mcp, DoorProof.Bearer),
        new("GET", JobPaths.Events, DoorProof.Key),
        new("POST", PasskeyPaths.LoginBegin, DoorProof.Origin),
        new("POST", PasskeyPaths.LoginFinish, DoorProof.Origin),
        new("POST", PasskeyPaths.InviteBegin, DoorProof.Origin),
        new("POST", PasskeyPaths.SetupBegin, DoorProof.Origin),
        new("POST", PasskeyPaths.RegisterBegin, DoorProof.Session),
        new("POST", PasskeyPaths.RegisterFinish, DoorProof.Session),
        new("POST", PushPaths.Key, DoorProof.Session),
        new("POST", PushPaths.Subscribe, DoorProof.Session),
        new("POST", PushPaths.Unsubscribe, DoorProof.Session),
    ];

    /// <summary>The two doors of the settings the platform may change (decision 782), mapped only while the app declares <c>PlatformOptions.Configure</c>; without entries they are not there. Their paths are reserved either way.</summary>
    public static readonly IReadOnlyList<RawDoor> PlatformSettings =
    [
        new("GET", PlatformConfigure, DoorProof.Platform),
        new("PUT", PlatformConfigure, DoorProof.Platform),
    ];

    /// <summary>The two endpoints of the connect protocol, mapped only while the app offers connect (<c>BaseAppOptions.Connect</c>, CONTRACT-03); without it they are not there. Their paths are reserved either way (no own door may lie on them).</summary>
    public static readonly IReadOnlyList<RawDoor> Connect =
    [
        new("POST", ConnectPaths.Token, DoorProof.Code),
        new("DELETE", ConnectPaths.Me, DoorProof.Key),
    ];

    /// <summary>
    /// The two doors of the connect of an outside account (decision 367) and the hub's door about its Google grant (decision 892), mapped only while the app names a provider (<c>BaseAppOptions.Outside</c>); without one they are not there. The first two lie OUTSIDE <c>/api</c>: the callback is a navigation from the provider,
    /// and the session cookie is <c>SameSite=Strict</c>. The path holds the provider's name as a route value; an unknown name is a 404.
    /// </summary>
    public static readonly IReadOnlyList<RawDoor> Outside =
    [
        new("POST", OutsidePaths.ConnectPattern, DoorProof.Session),
        new("GET", OutsidePaths.CallbackPattern, DoorProof.State),
        new("POST", HubPaths.GoogleGrant, DoorProof.Signature),        // the hub asks about its Google grant or ends it (decision 892)
    ];

    /// <summary>
    /// The doors of the file part (decision 407, FILE-01 to FILE-04), mapped only while the app sets <c>BaseAppOptions.Files</c>; the public door only with <c>FilesOptions.Share</c>. They lie outside <c>/api</c>: the upload and the download are navigations of the person's browser (the
    /// session cookie is <c>SameSite=Strict</c>), and the public address is a link people send each other.
    /// </summary>
    public static IReadOnlyList<RawDoor> Files(FilesOptions options) =>
    [
        new("POST", FilePaths.Upload, DoorProof.Session),
        new("GET", FilePaths.DownloadPattern, DoorProof.Session),
        new("GET", FilePaths.ThumbPattern, DoorProof.Session),
        .. (options.Share ? [new RawDoor("GET", FilePaths.PublicPattern, DoorProof.Link)] : Array.Empty<RawDoor>()),
    ];

    /// <summary>The doors of the file pick (decision 888), mapped only while the app sets <c>BaseAppOptions.FilePick</c>: the save in Files (the session and the session's form token).</summary>
    public static IReadOnlyList<RawDoor> FilePickDoors(FilePickOptions options) =>
    [
        new("POST", Base.Ui.FilePick.SavePath, DoorProof.Session),
    ];

    /// <summary>The icon door of the desk (decision 414), mapped only while the host sets <c>DeskOptions.AppIcons</c>. An image for the person's own page: the session, nothing else.</summary>
    public static IReadOnlyList<RawDoor> Desk(Base.Web.Desk.DeskOptions options) =>
        options.AppIcons is null ? [] : [new("GET", Base.Web.Desk.DeskPaths.IconPattern, DoorProof.Session)];

    /// <summary>
    /// The raw doors this app maps: always the first list, the connect doors only with <c>BaseAppOptions.Connect</c>, the doors of the outside accounts only with a provider in <c>BaseAppOptions.Outside</c>, and last the doors the app declares itself
    /// (<c>BaseAppOptions.RawDoors</c>, decision 400): the one list a test of the host compares with the endpoints it really maps.
    /// </summary>
    public static IReadOnlyList<RawDoor> Of(BaseAppOptions options) =>
        [.. All, .. (options.Platform is { Configure.Count: > 0 } ? PlatformSettings : []), .. (options.Connect is { Enabled: true } ? Connect : []), .. (options.Outside is { Enabled: true } ? Outside : []), .. (options.Files is { } files ? Files(files) : []), .. (options.FilePick is { } pick ? FilePickDoors(pick) : []), .. (options.Desk is { } desk ? Desk(desk) : []), .. options.RawDoors];

    /// <summary>Every path the base may serve below /api: what no own door and no declared endpoint may lie on, whether the app offers connect or not.</summary>
    public static IEnumerable<string> Reserved => All.Concat(Connect).Concat(PlatformSettings).Select(d => d.Path).Append(HubPaths.GoogleGrant);

    /// <summary>The same and the paths of the app's own raw doors: an own door of SEC-07 skips the session, so it must not cover one of them (the start is refused).</summary>
    public static IEnumerable<string> ReservedFor(BaseAppOptions options) => Reserved.Concat(options.RawDoors.Select(d => d.Path)).Distinct(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE"];

    /// <summary>
    /// Stops the start when an own raw door of the app is not allowed (decision 400): a method of <c>GET POST PUT PATCH DELETE</c> in capitals, a plain path of this server (it starts with <c>/</c>, segments of letters, digits, dash, underscore, dot, a route
    /// value as a whole segment <c>{name}</c>, no query, no fragment, no space, no empty segment, no trailing slash), and not one the base lists (or one the app lists twice), whatever the case. A door the app maps but does not list is found by the test of the host.
    /// </summary>
    public static void Check(BaseAppOptions options)
    {
        var taken = All.Concat(Connect).Concat(PlatformSettings).Concat(Outside).Concat(Files(new FilesOptions())).Concat(Desk(new Base.Web.Desk.DeskOptions { AppIcons = _ => null })).Select(d => d.Method + " " + RouteBinding.Shape(d.Path).ToLowerInvariant()).ToHashSet();
        foreach (var d in options.RawDoors)
        {
            if (!Methods.Contains(d.Method, StringComparer.Ordinal)) throw new InvalidOperationException($"The raw door '{d.Method} {d.Path}': the method is one of {string.Join(", ", Methods)}, in capitals.");
            if (d.Path is not { Length: > 1 } path || path[0] != '/' || path.EndsWith('/') || path.Contains("//") || path.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.' or '{' or '}')))
                throw new InvalidOperationException($"The raw door '{d.Method} {d.Path}': the path is a plain path of this server (it starts with /, segments of letters, digits, dash, underscore and dot, a route value is a whole segment {{name}}, no query, no fragment).");
            if (!taken.Add(d.Method + " " + RouteBinding.Shape(path).ToLowerInvariant())) throw new InvalidOperationException($"The raw door '{d.Method} {d.Path}' is already on the list (the base's, or declared twice).");
        }
    }

    /// <summary>The largest body any of these takes (a form of a few short fields, or one signed token), as for the sign-in.</summary>
    public const int MaxBody = 4096;
}
