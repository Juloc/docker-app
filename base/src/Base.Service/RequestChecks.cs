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
