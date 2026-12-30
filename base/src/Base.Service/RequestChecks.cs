using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Base.Service;

/// <summary>
/// The id of the app (kebab-case). The names of the cookies carry it: cookies do not know ports, and two apps on one host must not overwrite each other.
/// </summary>
public sealed record AppId(string Value);

/// <summary>
/// The cookies of the page pipeline: the rules of AUTH-02 (HttpOnly, SameSite=Strict, over https Secure with the prefix <c>__Host-</c>) in one place. The one exception is the framed session cookie (decision 759): <c>SameSite=None</c> and
/// <c>Partitioned</c>, made only after a hand-over in a window of a desk, read only as <see cref="ReadSession"/> says.
/// </summary>
public static class Cookies
{
    public const int SessionDays = 30;

    /// <summary>The name of a cookie of the app. Over https the prefix <c>__Host-</c> pins it to this exact host (no domain cookie).</summary>
    public static string Name(AppId app, string kind, bool https) => https ? $"__Host-{app.Value}_{kind}" : $"{app.Value}_{kind}";

    public static string SessionName(AppId app, bool https) => Name(app, "sid", https);
    public static string HintName(AppId app, bool https) => Name(app, "hint", https);

    /// <summary>The cookie of a session that was made by a hand-over for an app in a cross-site frame of a desk (decision 759, AUTH-02): the one session cookie that is not <c>SameSite=Strict</c>.</summary>
    public static string FramedName(AppId app, bool https) => Name(app, "fsid", https);

    /// <summary>The cookie of the accounts kept aside on this browser (decision 1156): the raw tokens of their sessions, joined by a dot. Written and read only by an app with several accounts, with the rules of <see cref="Options"/>.</summary>
    public static string KeptName(AppId app, bool https) => Name(app, "kept", https);

    /// <summary>The tokens of the kept cookie: at most five, each of the shape of a token. Anything else is no token.</summary>
    public static string[] ReadKept(AppId app, HttpRequest request) =>
        request.Cookies.TryGetValue(KeptName(app, request.IsHttps), out var raw) && raw is { Length: > 0 and <= 600 }
            ? [.. raw.Split('.').Where(t => t.Length is > 0 and <= 100 && t.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')).Take(5)]
            : [];

    public static void WriteKept(HttpResponse response, HttpRequest request, AppId app, IReadOnlyList<string> tokens) =>
        response.Cookies.Append(KeptName(app, request.IsHttps), string.Join('.', tokens), Options(request, tokens.Count == 0 ? TimeSpan.Zero : TimeSpan.FromDays(SessionDays)));

    /// <summary>The loop guard of the silent sign-in through the hub (decision 758): set when a silent try starts, so a second one does not start inside <see cref="SilentMinutes"/> minutes.</summary>
    public static string SilentName(AppId app, bool https) => Name(app, "hubsilent", https);

    public const int SilentMinutes = 2;

    /// <summary>
    /// The marker of a person who signed out here on purpose (decision 758): while it is there, the sign-in page does not start the hub silently, so a sign-out holds. A cookie of the browser's session (no <c>Max-Age</c>): gone when the browser closes.
    /// An explicit press of the hub's button, a password or passkey sign-in and a hand-over clear it. It holds nothing but its own name.
    /// </summary>
    public static string SignedOutName(AppId app, bool https) => Name(app, "signedout", https);

    /// <summary>HttpOnly, SameSite=Lax (the sign-in page is reached from other sites too), Secure over https, no <c>Max-Age</c>.</summary>
    public static CookieOptions SignedOutOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        IsEssential = true,
    };

    /// <summary>The cookie that says a person came to be on the way of a window a frame opened (decision 759): set by the hub's way back of a flow that began for a frame, read by <c>/sign-in/window?frame=1</c>, which spends it. Lax, 120 seconds.</summary>
    public static string FrameFlowName(AppId app, bool https) => Name(app, "frameflow", https);

    public static CookieOptions FrameFlowOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = TimeSpan.FromSeconds(120),
        IsEssential = true,
    };

    /// <summary>Writes the session cookie of a session: the framed one for a framed session, else the normal one (a renewed value goes back to the cookie it came from, decision 759).</summary>
    public static void WriteSession(HttpResponse response, HttpRequest request, AppId app, string token, bool framed) =>
        response.Cookies.Append(framed ? FramedName(app, request.IsHttps) : SessionName(app, request.IsHttps), token, framed ? FramedOptions(request, TimeSpan.FromDays(SessionDays)) : Options(request, TimeSpan.FromDays(SessionDays)));

    /// <summary>Clears the marker of a sign-out (a person signs in on purpose).</summary>
    public static void ClearSignedOut(HttpResponse response, HttpRequest request, AppId app)
    {
        if (request.Cookies.ContainsKey(SignedOutName(app, request.IsHttps))) response.Cookies.Delete(SignedOutName(app, request.IsHttps), SignedOutOptions(request));
    }

    /// <summary>
    /// The framed session cookie (AUTH-02, decision 759): HttpOnly, over https Secure and with the prefix <c>__Host-</c>, <c>SameSite=None</c> and <c>Partitioned</c>: the browser keeps it apart for each top-level site, so the desk of the hub gets its own and no
    /// other site that frames the app can see it. It is made only by the hand-over (<c>/sign-in/frame</c>) and written again only on a frame navigation.
    /// </summary>
    public static CookieOptions FramedOptions(HttpRequest request, TimeSpan maxAge)
    {
        var options = new CookieOptions
        {
            HttpOnly = true,
            Secure = request.IsHttps,
            SameSite = SameSiteMode.None,
            Path = "/",
            MaxAge = maxAge,
            IsEssential = true,
        };
        options.Extensions.Add("Partitioned");
        return options;
    }

    /// <summary>HttpOnly, SameSite=Lax (the hub's answer is a top-level GET from another site), Secure over https, two minutes: the guard of <see cref="SilentName"/>.</summary>
    public static CookieOptions SilentOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = TimeSpan.FromMinutes(SilentMinutes),
        IsEssential = true,
    };

    /// <summary>Which cookie a request's session came from: the value, and whether it is the framed one.</summary>
    public readonly record struct SessionRead(string? Value, bool Framed);

    /// <summary>
    /// The session cookie of a request (AUTH-02): the normal one first. The framed one only when there is no normal one and the browser says the request is of this origin (<c>Sec-Fetch-Site</c> <c>same-origin</c> or <c>none</c>) or loads a frame
    /// (<c>Sec-Fetch-Dest: iframe</c>); never on a cross-site request that is no frame navigation, and never when the browser says nothing (it could be anything).
    /// </summary>
    public static SessionRead ReadSession(AppId app, HttpRequest request)
    {
        if (request.Cookies.TryGetValue(SessionName(app, request.IsHttps), out var normal) && !string.IsNullOrEmpty(normal)) return new(normal, false);
        if (FramedReadable(request) && request.Cookies.TryGetValue(FramedName(app, request.IsHttps), out var framed) && !string.IsNullOrEmpty(framed)) return new(framed, true);
        return default;
    }

    private static bool FramedReadable(HttpRequest request)
    {
        var h = request.Headers;
        return (h.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() is "same-origin" or "none")
            || (h.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe");
    }

    /// <summary>The cookie of the language the device used last (decision 553): set when signing out, read by the sign-in page that follows, so it speaks the language the person had. It holds only a language of the app (<c>de</c>, <c>en</c>, further ones the app offers), no secret.</summary>
    public static string LanguageName(AppId app, bool https) => Name(app, "lang", https);

    /// <summary>The value of the language cookie, checked: exactly <c>de</c> or <c>en</c>, else null (a cookie is the browser's, never trusted).</summary>
    public static string? LanguageValue(string? raw) => raw is "de" or "en" ? raw : null;

    /// <summary>The same for an app with more languages (decision 561): exactly one of the languages the app offers, else null.</summary>
    public static string? LanguageValue(string? raw, IReadOnlyCollection<string> offered) => raw is not null && offered.Contains(raw) ? raw : null;

    /// <summary>The language cookie: not HttpOnly-sensitive (no secret in it) but still HttpOnly and Secure over https, SameSite=Lax so a return from the hub's sign-out (another site) carries it, 365 days.</summary>
    public static CookieOptions LanguageOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = TimeSpan.FromDays(365),
        IsEssential = true,
    };

    /// <summary>The cookie of the place the person worked in last (decision 859): the "Back" of the swapped side menu under the settings leads there. It holds only the address of a place of the app (no secret); it is checked against the places the person may open before it is used.</summary>
    public static string FromName(AppId app, bool https) => Name(app, "from", https);

    /// <summary>The cookie of the last place: HttpOnly, SameSite=Strict, over https <c>Secure</c> with the prefix; it ends with the browser's session.</summary>
    public static CookieOptions FromOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        IsEssential = true,
    };

    /// <summary>The path the cookie of the pending second step of a sign-in is limited to: it goes to the sign-in pages and nowhere else (decision 417).</summary>
    public const string StepPath = "/sign-in";

    /// <summary>
    /// The cookie of the pending second step of a sign-in (AUTH-06). Its path is not <c>/</c>, so the prefix <c>__Host-</c> is not possible; over https it carries <c>__Secure-</c> (it must be Secure), over plain http (localhost) none.
    /// </summary>
    public static string StepName(AppId app, bool https) => https ? $"__Secure-{app.Value}_step" : $"{app.Value}_step";

    /// <summary>HttpOnly, SameSite=Strict, Secure over https, limited to <see cref="StepPath"/>, at most as old as the step itself.</summary>
    public static CookieOptions StepOptions(HttpRequest request, TimeSpan maxAge) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = StepPath,
        MaxAge = maxAge,
        IsEssential = true,
    };

    /// <summary>
    /// The cookie of a remembered device (AUTH-18, decision 419): the token of a device the person asked the sign-in to remember for <see cref="DeviceDays"/> days. Like the step it is limited to <see cref="StepPath"/> (it is needed by the first step of the sign-in and
    /// goes nowhere else), so the prefix <c>__Host-</c> is not possible; over https it carries <c>__Secure-</c>, over plain http (localhost) none.
    /// </summary>
    public static string DeviceName(AppId app, bool https) => https ? $"__Secure-{app.Value}_device" : $"{app.Value}_device";

    /// <summary>The days a remembered device is valid, counted from the day it was made (not moved by use).</summary>
    public const int DeviceDays = 30;

    /// <summary>HttpOnly, SameSite=Strict, Secure over https, limited to <see cref="StepPath"/>.</summary>
    public static CookieOptions DeviceOptions(HttpRequest request, TimeSpan maxAge) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = StepPath,
        MaxAge = maxAge,
        IsEssential = true,
    };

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

    /// <summary>
    /// Whether the browser says this request is a top-level page load (<c>Sec-Fetch-Mode: navigate</c> and <c>Sec-Fetch-Dest: document</c>): the one request whose answer surely carries a new session cookie to the browser (decision 750).
    /// A browser that sends neither header counts as yes, as before; a frame, a fetch, a stream or a prefetch does not.
    /// </summary>
    public static bool IsTopLevelNavigation(HttpRequest request)
    {
        var h = request.Headers;
        return (!h.TryGetValue("Sec-Fetch-Mode", out var mode) || mode.ToString() == "navigate")
            && (!h.TryGetValue("Sec-Fetch-Dest", out var dest) || dest.ToString() == "document");
    }

    /// <summary>
    /// The browser says itself that this is a plain visit from another site: a GET that loads a top-level document (<c>Sec-Fetch-Mode: navigate</c>, <c>Sec-Fetch-Dest: document</c>, <c>Sec-Fetch-Site: cross-site</c>) and is no speculative load. A link in a mail is one,
    /// and so is the start of an installed app from the home screen of a phone; the session cookie (<c>SameSite=Strict</c>, AUTH-02) is withheld from it (decision 1052). All three headers must be there: a tool that sends none is no such visit.
    /// </summary>
    public static bool IsVisitFromAnotherSite(HttpRequest request)
    {
        var h = request.Headers;
        return HttpMethods.IsGet(request.Method) && !IsPrefetch(request)
            && h.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() == "cross-site"
            && h.TryGetValue("Sec-Fetch-Mode", out var mode) && mode.ToString() == "navigate"
            && h.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "document";
    }

    /// <summary>The browser says this request loads a frame: <c>Sec-Fetch-Mode: navigate</c> and <c>Sec-Fetch-Dest: iframe</c> (decision 759: the one request, besides a top-level page load, that renews the framed cookie).</summary>
    public static bool IsFrameNavigation(HttpRequest request) =>
        request.Headers.TryGetValue("Sec-Fetch-Mode", out var mode) && mode.ToString() == "navigate" && request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe";

    /// <summary>The browser says this request is a speculative load (a prefetch or a prerender), which never starts a sign-in (decision 758).</summary>
    public static bool IsPrefetch(HttpRequest request) =>
        (request.Headers.TryGetValue("Sec-Purpose", out var purpose) && purpose.ToString().Contains("prefetch", StringComparison.OrdinalIgnoreCase))
        || (request.Headers.TryGetValue("Purpose", out var old) && old.ToString().Contains("prefetch", StringComparison.OrdinalIgnoreCase));

    /// <summary>The browser says this GET loads a frame of ANOTHER site (<c>Sec-Fetch-Dest: iframe</c> and <c>Sec-Fetch-Site: cross-site</c>): the page cannot start a flow by itself there (decision 759).</summary>
    public static bool IsCrossSiteFrame(HttpRequest request) =>
        request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe" && request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() == "cross-site";

    /// <summary>
    /// Whether the browser says this GET is one the sign-in may start silently for (decision 758): a top-level document, or a frame of the same site (never a frame of another site, never a fetch, a stream or a prefetch). A browser that says nothing is not asked:
    /// a tool or a link checker must not be sent to the hub.
    /// </summary>
    public static bool IsSilentCandidate(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) || IsPrefetch(request)) return false;
        var h = request.Headers;
        if (!h.TryGetValue("Sec-Fetch-Dest", out var dest)) return false;
        if (h.TryGetValue("Sec-Fetch-Mode", out var mode) && mode.ToString() != "navigate") return false;
        return dest.ToString() == "document" || (dest.ToString() == "iframe" && h.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() != "cross-site");
    }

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

    /// <summary>
    /// A path of THIS server that a picture part may show (KIT-04): a local path (see <see cref="IsLocalPath"/>: one leading slash, no "//", no backslash, no control character), no ".." (also written %2e),
    /// no encoded slash or backslash and no colon before a query, so it cannot climb out of its folder or turn into another address. At most 300 characters.
    /// </summary>
    public static bool IsOwnImagePath(string? path)
    {
        if (!IsLocalPath(path) || path!.Length > 300) return false;
        if (path.Contains("..", StringComparison.Ordinal)) return false;
        var query = path.IndexOfAny(['?', '#']);
        if ((query < 0 ? path : path[..query]).Contains(':')) return false;
        return !(path.Contains("%2e", StringComparison.OrdinalIgnoreCase) || path.Contains("%2f", StringComparison.OrdinalIgnoreCase) || path.Contains("%5c", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The path if it is local, else null (the caller then drops it).</summary>
    public static string? LocalOrNull(string? path) => IsLocalPath(path) ? path : null;
}

/// <summary>
/// The local paths of a hub whose pages a popup of an app's cross-site frame passes (decision 759, <c>BaseAppOptions.OpenerPaths</c>, for example its authorize path): the sign-in page whose <c>next</c> and the page that goes on to a target begin with one of them
/// send <c>Cross-Origin-Opener-Policy: unsafe-none</c> instead of <c>same-origin</c>. Empty for an app that is no hub.
/// </summary>
public sealed class OpenerPaths(IEnumerable<string>? paths)
{
    private readonly string[] _paths = Check(paths);

    private static string[] Check(IEnumerable<string>? paths)
    {
        var list = (paths ?? []).ToArray();
        foreach (var p in list)
            if (!RequestChecks.IsLocalPath(p) || p.Length > 100 || p.Any(c => c is '?' or '#' or ' ' or ';' or ',')) throw new ArgumentException($"OpenerPaths takes plain local paths (\"/oidc/authorize\"), not \"{p}\".", nameof(paths));
        return list;
    }

    public bool Any => _paths.Length > 0;

    /// <summary>The target is a local path that begins with one of the paths (and ends there, or goes on with <c>/</c>, <c>?</c> or <c>#</c>): never an absolute address, never another path that only starts alike.</summary>
    public bool Matches(string? target)
    {
        if (_paths.Length == 0 || !RequestChecks.IsLocalPath(target)) return false;
        foreach (var p in _paths)
            if (target!.StartsWith(p, StringComparison.Ordinal) && (target.Length == p.Length || target[p.Length] is '/' or '?' or '#')) return true;
        return false;
    }
}
