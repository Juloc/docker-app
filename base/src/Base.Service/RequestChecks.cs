using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Base.Service;

/// <summary>
/// The id of the app (kebab-case). The names of the cookies carry it: cookies do not know ports, and two apps on one host must not overwrite each other.
/// </summary>
public sealed record AppId(string Value);

/// <summary>The cookies of the page pipeline: the rules of AUTH-02 (HttpOnly, SameSite=Strict, over https Secure with the prefix <c>__Host-</c>) in one place.</summary>
public static class Cookies
{
    public const int SessionDays = 30;

    /// <summary>The name of a cookie of the app. Over https the prefix <c>__Host-</c> pins it to this exact host (no domain cookie).</summary>
    public static string Name(AppId app, string kind, bool https) => https ? $"__Host-{app.Value}_{kind}" : $"{app.Value}_{kind}";

    public static string SessionName(AppId app, bool https) => Name(app, "sid", https);
    public static string HintName(AppId app, bool https) => Name(app, "hint", https);

    public static CookieOptions Options(HttpRequest request, TimeSpan maxAge) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        MaxAge = maxAge,
        IsEssential = true,
    };
}

/// <summary>The checks of SEC-04 that need no session, and the one check of an address a request may name as its next stop.</summary>
public static class RequestChecks
{
    public const string Header = "X-Base";
    public const string TokenField = "_token";

    /// <summary>The Origin header names this host. A missing or foreign Origin is refused (a browser always sends it on a changing request).</summary>
    public static bool SameOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0 || !Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        return string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The origin check for a form the browser sends itself. Under <c>Referrer-Policy: no-referrer</c> (SEC-01) a browser sends <c>Origin: null</c> with the form of the page's own address (found by the walkthrough in
    /// a real Chromium; <see cref="SameOrigin"/> alone refused every form). That is accepted only when the browser also says <c>Sec-Fetch-Site: same-origin</c>, a header a page cannot set or forge and
    /// that a form from another site or a sandboxed frame never carries with that value. Any other <c>null</c> is refused, as is a foreign origin.
    /// </summary>
    public static bool SameOriginForm(HttpRequest request) =>
        SameOrigin(request) || (request.Headers.Origin.ToString() == "null" && request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() == "same-origin");

    /// <summary>When the browser sent <c>Sec-Fetch-Site</c>, it says <c>same-origin</c>. A browser that does not send it passes here and is held to the Origin check.</summary>
    public static bool FetchSiteOk(HttpRequest request) =>
        !request.Headers.TryGetValue("Sec-Fetch-Site", out var site) || site.ToString() == "same-origin";

    /// <summary>The form token equals the session's, compared in constant time.</summary>
    public static bool TokenEquals(string? sent, string expected)
    {
        if (string.IsNullOrEmpty(sent)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(expected));
    }

    /// <summary>
    /// Whether an address is a path of this server and nothing else: it starts with one slash, and not with two or a backslash (those name another host),
    /// and holds no control character. Used wherever a request names where to go next (<c>next</c>, a redirect), so none is an open redirect.
    /// </summary>
    public static bool IsLocalPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/') return false;
        if (path.Length > 1 && (path[1] == '/' || path[1] == '\\')) return false;
        foreach (var c in path) if (c < 0x20 || c == 0x7f || c == '\\') return false;
        return true;
    }

    /// <summary>The path if it is local, else null (the caller then drops it).</summary>
    public static string? LocalOrNull(string? path) => IsLocalPath(path) ? path : null;
}
