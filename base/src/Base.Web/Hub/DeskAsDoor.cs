using Base.Accounts;
using Base.Data;
using Base.Service;
using Npgsql;

namespace Base.Web;

/// <summary>
/// The door of an app for a desk with several accounts (decision 1156, AUTH-20). The desk of the hub adds <c>desk_as=&lt;sub&gt;</c> (the hub's subject of the person, no secret) to what it opens. A page or frame load with it: the session belongs to an account
/// with that subject: on to the same address without the word. A session of anybody else, also of the app's own password or passkey: it ends on the server, its cookie goes, and the next load is the silent sign-in (decision 758). No session: as ever.
/// Only while a hub is connected, only a GET that loads a document or a frame, never under <c>/api</c>, and only when the browser says the load comes from this origin, this site or the person (<c>Sec-Fetch-Site</c>): a wrong value can at worst sign this browser out, and
/// another site cannot do even that. An app of every kind has this door; without the word it does nothing.
/// </summary>
internal sealed class DeskAsDoor(RequestDelegate next)
{
    public const string Word = "desk_as";

    public async Task InvokeAsync(HttpContext ctx)
    {
        var request = ctx.Request;
        if (!request.Query.TryGetValue(Word, out var said) || !Counts(request) || ctx.RequestServices.GetRequiredService<HubSettingsStore>().ActiveOrigin is null) { await next(ctx); return; }
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        var read = Cookies.ReadSession(app, request);
        var sessions = ctx.RequestServices.GetRequiredService<SessionStore>();
        if (read.Value is not { } token || said.Count != 1 || said[0] is not { Length: > 0 and <= 100 } sub || await sessions.ResolveAsync(token, rotate: false, ctx.RequestAborted) is not { } session) { await next(ctx); return; }
        var theirs = await ctx.RequestServices.GetRequiredService<NpgsqlDataSource>().ScalarAsync<string>("select hub_sub from users where id = $1", ctx.RequestAborted, session.UserId);
        if (theirs != sub)
        {
            await sessions.DeleteByIdAsync(session.UserId, session.Id, ctx.RequestAborted);
            await ctx.RequestServices.GetRequiredService<AuditStore>().AddAsync(session.UserName, "logout", ctx.Connection.RemoteIpAddress?.ToString() ?? "?", Word, ctx.RequestAborted);
            ctx.Response.Cookies.Append(read.Framed ? Cookies.FramedName(app, request.IsHttps) : Cookies.SessionName(app, request.IsHttps), "", read.Framed ? Cookies.FramedOptions(request, TimeSpan.Zero) : Cookies.Options(request, TimeSpan.Zero));
            // the silent sign-in may try at once: its two minutes are for a hub that says no, not for this
            ctx.Response.Cookies.Append(Cookies.SilentName(app, request.IsHttps), "", Cookies.SilentOptions(request).Expired());
            ctx.Response.Headers["Clear-Site-Data"] = "\"cache\"";          // never "storage": the app's worker and push stay; its keys are cleared by the mark of the person
        }
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.StatusCode = StatusCodes.Status303SeeOther;
        ctx.Response.Headers.Location = Without(request);
    }

    private static bool Counts(HttpRequest request)
    {
        var h = request.Headers;
        return HttpMethods.IsGet(request.Method) && !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && !RequestChecks.IsPrefetch(request)
            && h.TryGetValue("Sec-Fetch-Mode", out var mode) && mode.ToString() == "navigate"
            && h.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() is "document" or "iframe"
            && h.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() is "same-origin" or "same-site" or "none";
    }

    // the same address of this server without the word, the rest of the query as it was written
    private static string Without(HttpRequest request)
    {
        var rest = string.Join('&', (request.QueryString.Value ?? "").TrimStart('?').Split('&').Where(p => p.Length > 0 && p != Word && !p.StartsWith(Word + "=", StringComparison.Ordinal)));
        var path = request.PathBase.ToUriComponent() + request.Path.ToUriComponent();
        return (RequestChecks.IsLocalPath(path) ? path : "/") + (rest.Length > 0 ? "?" + rest : "");
    }
}

internal static class ExpiredCookie
{
    public static CookieOptions Expired(this CookieOptions options) { options.MaxAge = TimeSpan.Zero; return options; }
}
