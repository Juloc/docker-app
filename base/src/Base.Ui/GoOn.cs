using System.Text;
using System.Text.Encodings.Web;
using Base.Service;
using Microsoft.AspNetCore.Http;

namespace Base.Ui;

/// <summary>
/// A page that moves on by itself, instead of a redirect (<c>200</c> with a plain <c>refresh</c>, no script, a link for a browser that does not follow it). Two things a redirect cannot do: (1) the content policy has <c>form-action 'self'</c>, and a browser
/// applies it to the redirect that answers a form, so a form that must send the person to the hub (sign-in, sign-out) cannot answer with a 303 to another server; (2) a redirect that follows a visit from another site counts as coming from that site, so the
/// session cookie, <c>SameSite=Strict</c> (AUTH-02), is withheld from it, while a page of ours that moves on is the app's own. The address is a path of this server, or the https address (http for this machine) the server made from its own settings.
/// </summary>
public static class GoOn
{
    /// <summary>
    /// Whether the address may be gone on to: a path of this server, or an absolute https address, or an http address to THIS MACHINE (loopback, or a name below <c>localhost</c>, which test apps use side by side: <c>http://&lt;name&gt;.localhost:5001</c>),
    /// without a control character. A name below localhost must be that whole name (<c>a.localhost</c>, never <c>a.localhost.example</c>) and carry no user and password; any other http host is refused (decision 400).
    /// </summary>
    public static bool Allowed(string url) =>
        RequestChecks.IsLocalPath(url)
        || (Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && (u.IsLoopback || IsBelowLocalhost(u)))) && url.All(c => c >= 0x20 && c != 0x7f));

    /// <summary>A name of the form <c>label.localhost</c> (labels of letters, digits and dashes), no user and password: the host the parser found, lower case, so <c>a.localhost@evil.example</c> and <c>a.localhost.evil.example</c> are no such name.</summary>
    private static bool IsBelowLocalhost(Uri u) =>
        u.UserInfo.Length == 0 && u.HostNameType == UriHostNameType.Dns && u.IdnHost.EndsWith(".localhost", StringComparison.Ordinal)
        && u.IdnHost[..^".localhost".Length].Split('.').All(l => l.Length > 0 && l.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));

    public static Task WriteAsync(HttpContext ctx, TextSet set, string url)
    {
        var href = HtmlEncoder.Default.Encode(Allowed(url) ? url : "/");
        var html = new StringBuilder(512)
            .Append("<!doctype html><html lang=\"").Append(set.Language).Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><meta name=\"color-scheme\" content=\"light dark\">")
            .Append("<meta http-equiv=\"refresh\" content=\"0;url=").Append(href).Append("\"><title>").Append(Encoding.UTF8.GetString(set.Get("goon.title"))).Append("</title></head><body><p><a href=\"").Append(href).Append("\">")
            .Append(Encoding.UTF8.GetString(set.Get("goon.go"))).Append("</a></p></body></html>").ToString();
        // a hub's page on the way of a popup that an app in a cross-site frame opened keeps the opener (decision 759, BaseAppOptions.OpenerPaths): only for a target that is a local path on one of the paths the app named
        if (Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<OpenerPaths>(ctx.RequestServices) is { } opener && opener.Matches(url)) SecurityHeaders.KeepOpener(ctx);
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        return ctx.Response.WriteAsync(html, ctx.RequestAborted);
    }
}
