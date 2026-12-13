using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>
/// The origins a desktop may show in its windows (SEC-02, decision 390): what the host (the hub) holds of the apps it knows, from <c>DeskOptions.AppOrigins</c>, never from a request. A Desktop page's content policy gets <c>frame-src</c> with exactly
/// these origins, so a window can show a program of the list and nothing else. An origin is <c>https</c> (<c>http</c> only for this machine: <c>localhost</c>, <c>127.0.0.1</c>, <c>[::1]</c>), in origin form (scheme, host, port; no path, query, fragment or user)
/// and made of plain characters, so it can be written into the policy; anything else is dropped. A program whose origin is not on the list, or that refuses to be framed, opens in its own tab as a link.
/// </summary>
public sealed partial class DeskFrames(Func<IReadOnlyList<string>>? source, bool framesOwnSignIn = false, bool ownPlaces = false)
{
    /// <summary>The app opted in to showing its own places as windows of its desk (<c>DeskOptions.OwnPlaces</c>, decision 502): its pages may be framed by their own origin, a top-level visit to one leads to the desk with that window (decision 503). Set by the host, never from a request.</summary>
    public bool OwnPlaces { get; } = ownPlaces;

    private volatile string? _deskPath;

    /// <summary>The route of the app's desktop page (decision 503), noted by <c>MapPages</c> as the pages are mapped (the base's pages and the app's may be mapped by different calls): <c>/</c> first, else the shortest. None: the app has no desk page.</summary>
    public string? DeskPath => _deskPath;

    internal void NoteDeskPath(string route)
    {
        var have = _deskPath;
        if (have is null || (route == "/" && have != "/") || (have != "/" && route.Length < have.Length)) _deskPath = route;
    }

    /// <summary>The host is itself the sign-in centre of its apps (<c>DeskOptions.FramesOwnSignIn</c>, decision 464): the app in a window goes to this origin's <c>/oidc/authorize</c>, so a desktop page also lists <c>'self'</c> in <c>frame-src</c>. Set by the host, never from a request.</summary>
    public bool FramesOwnSignIn { get; } = framesOwnSignIn;

    public const int MaxOrigins = 50;

    [GeneratedRegex(@"^https?://[a-z0-9.\-\[\]:]+$")]
    private static partial Regex Plain();

    /// <summary>The origins of the list, each checked (<see cref="Normalize"/>), none twice, the first <see cref="MaxOrigins"/>. Read when a desktop page is written, so a program that appears or goes is seen at once.</summary>
    public IReadOnlyList<string> Origins() => Clean(source?.Invoke() ?? []);

    internal static IReadOnlyList<string> Clean(IEnumerable<string?> given)
    {
        var list = new List<string>();
        foreach (var g in given)
        {
            if (Normalize(g) is { } origin && !list.Contains(origin)) list.Add(origin);
            if (list.Count == MaxOrigins) break;
        }
        return list;
    }

    private static bool IsThisMachine(string host) => host is "localhost" or "127.0.0.1" or "[::1]" || host.EndsWith(".localhost", StringComparison.Ordinal);

    /// <summary>The origin as the policy writes it (lower case, the default port left out), or null when <paramref name="origin"/> is not an origin in the form above.</summary>
    public static string? Normalize(string? origin)
    {
        if (string.IsNullOrEmpty(origin) || origin.Length > 255 || origin.Any(c => c <= ' ' || c == ';' || c == ',' || c == '\'' || c == '"' || c == '\\' || c == '*' || c == '?' || c == '#' || c == '@')) return null;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return null;
        // origin form: nothing after the authority (a Uri turns "https://a.example" into the path "/", so the text decides)
        var rest = origin[(uri.Scheme.Length + 3)..];
        if (rest.Contains('/')) return null;
        return Make(uri);
    }

    /// <summary>The origin of the address an app opens at (a path and a query are allowed here), or null: a path of this server, a scheme that is not https (or http on this machine) or an address with a user.</summary>
    public static string? OriginOf(string? href)
    {
        if (string.IsNullOrEmpty(href) || href.Length > 2000 || href.Any(c => c <= ' ') || !Uri.TryCreate(href, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0) return null;
        return Make(uri);
    }

    private static string? Make(Uri uri)
    {
        if (uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0 || uri.Host.Length == 0) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        if (uri.Scheme == "http" && !IsThisMachine(host)) return null;
        var text = uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Plain().IsMatch(text) ? text : null;
    }

    /// <summary>Whether a window may show this address: its origin is on the list (<paramref name="origins"/>, already checked).</summary>
    internal static bool Framable(string href, IReadOnlyCollection<string> origins) => OriginOf(href) is { } o && origins.Contains(o);
}
