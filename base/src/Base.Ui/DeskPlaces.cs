using Base.Service;
using Microsoft.AspNetCore.Http;

namespace Base.Ui;

/// <summary>
/// The rules of an app whose desk shows its own places as windows (decisions 502 and 503; <c>DeskOptions.OwnPlaces</c>): which request leads to the desk, where it leads, and which address <c>?open=</c> may name. Pure functions of the request, so
/// a test can run them without a server. Nothing here reads a value that a request could use to send a person elsewhere: the target is always a path of THIS server.
/// </summary>
public static class DeskPlaces
{
    /// <summary>The longest path (with its query) that is carried in <c>?open=</c> or a deep link; a longer address is shown as it is, not led to the desk.</summary>
    public const int MaxOpen = 1000;

    /// <summary>The field of the desk page's query that names the place to open (<c>/?open=/hosts</c>).</summary>
    public const string Open = "open";

    // places that are never shown as a window: the doors and the API (they answer files and data, or are the sign-in itself)
    private static readonly string[] Never = ["/api", "/sign-in", "/sign-out", "/account-switch", "/connect", "/oidc", "/.well-known"];

    /// <summary>
    /// Whether a navigation of the person's browser itself, to a page, asks for the document: <c>GET</c> and <c>Sec-Fetch-Dest: document</c>. A page in a window (<c>iframe</c>), a fetch, an image and a request without the header (a tool, an old browser) all get the page.
    /// </summary>
    public static bool IsTopLevelVisit(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "document" && !request.Query.ContainsKey(NoDesk);

    /// <summary>The query field that keeps a visit on its page (<c>?nodesk=1</c>): the desk of a phone does not show a place as a window yet, so it sends the visit on to the page itself with this marker, and a link of a person who wants the page alone can carry it.</summary>
    public const string NoDesk = "nodesk";

    /// <summary>
    /// The place <paramref name="open"/> names, as a path of this server with its query, or null: not a local path (another origin, <c>//host</c>, a backslash, a control character), too long, the desk page itself (a desk never opens inside a window), a door or the API.
    /// </summary>
    public static string? OpenPath(string? open, string deskPath)
    {
        if (!RequestChecks.IsLocalPath(open) || open!.Length > MaxOpen) return null;
        var end = open.AsSpan().IndexOfAny('?', '#');
        var raw = end < 0 ? open : open[..end];
        string path;
        try { path = Uri.UnescapeDataString(raw); } catch (UriFormatException) { return null; }
        if (path.Contains("//", StringComparison.Ordinal) || path.Contains('\\') || path.Any(char.IsControl)) return null;
        path = RemoveDots(path);      // /x/%2e%2e/sign-out is /sign-out, as the browser reads it
        if (string.Equals(path.TrimEnd('/'), deskPath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return null;
        // whole path segments: /connect and /connect/x are doors, /connections is not
        foreach (var never in Never) if (path.Equals(never, StringComparison.OrdinalIgnoreCase) || path.StartsWith(never + "/", StringComparison.OrdinalIgnoreCase)) return null;
        return open;
    }

    /// <summary>The path as a browser resolves it: the segments <c>.</c> and <c>..</c> are removed (a <c>..</c> at the root stays at the root), the trailing slash is kept.</summary>
    internal static string RemoveDots(string path)
    {
        var stack = new List<string>();
        var parts = path.Split('/');
        for (var i = 1; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            if (parts[i] == "." ) { if (last) stack.Add(""); }
            else if (parts[i] == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); if (last) stack.Add(""); }
            else stack.Add(parts[i]);
        }
        return "/" + string.Join('/', stack);
    }

    /// <summary>The address of the desk that opens <paramref name="place"/> (a path of this server with its query), or null when it cannot be carried (not a local path, too long, a place that is never a window).</summary>
    public static string? DeepLink(string deskPath, string place) =>
        OpenPath(place, deskPath) is { } ok ? deskPath + "?" + Open + "=" + Uri.EscapeDataString(ok) : null;

    /// <summary>The route of the desk page among the pages of an app: the page with <c>Workspace.Desktop</c> and a fixed route, <c>/</c> first, else the shortest. None: the app has no desk page.</summary>
    public static string? DeskRoute(IEnumerable<PageAttribute> pages) =>
        pages.Where(p => p.Workspace == Workspace.Desktop && !p.Route.Contains('{') && !p.Route.Contains('*')).Select(p => p.Route).OrderBy(r => r == "/" ? 0 : 1).ThenBy(r => r.Length).FirstOrDefault();
}
