using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace Base.Service;

/// <summary>
/// The mark of a device (decision 391): a random value of 16 bytes (22 characters of base64 url) in a long-lived cookie the base sets when a desktop page is first shown. It is NOT a secret and opens nothing: it only says which device of a
/// person is asking, so each device keeps its own open windows (<c>desk.windows</c>). It is read from the cookie, checked for its shape and used for nothing but that key; a value of any other shape is no mark. The cookie is HttpOnly and
/// SameSite=Lax (not Strict: a desktop opened by a link from another site must still know its device), over https Secure with the prefix <c>__Host-</c> like every cookie of the app (AUTH-02).
/// </summary>
public static class DeviceMark
{
    public const int Length = 22;
    public const int Days = 400;

    public static string New() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool IsValid(string? mark)
    {
        if (mark is null || mark.Length != Length) return false;
        foreach (var c in mark) if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_')) return false;
        return true;
    }

    public static string CookieName(AppId app, bool https) => Cookies.Name(app, "dev", https);

    /// <summary>The mark the request carries, or null (no cookie, or a value of the wrong shape).</summary>
    public static string? Read(HttpRequest request, AppId app) => request.Cookies[CookieName(app, request.IsHttps)] is { } v && IsValid(v) ? v : null;

    public static CookieOptions Options(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = TimeSpan.FromDays(Days),
        IsEssential = true,
    };
}
