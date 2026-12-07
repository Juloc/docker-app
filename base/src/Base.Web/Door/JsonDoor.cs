using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web.Door;

/// <summary>
/// What every JSON door of a script has in common (SEC-04, SEC-07; the passkey ceremony and the phone push): the proof by headers alone, BEFORE the body is touched and before the database is asked (the own <c>Origin</c>, the header
/// <c>X-Base: 1</c> that a foreign page cannot send without a preflight, a fetch that is not cross-site), the body limit, and, for a door of a signed-in person, the session. Written once so no door guards itself a little differently.
/// </summary>
internal static class JsonDoor
{
    public static readonly Error Refused = Error.Forbidden("request.refused", "Request refused.");
    public static readonly Error TooLarge = new(ErrorKind.TooLarge, "too_large", "The request is too large.");
    public static readonly Error NotValid = Error.Invalid("invalid", "The input is not valid JSON of the expected shape.");

    /// <summary>
    /// Checks the headers and the length, limits the body, enters the request scope and, when <paramref name="person"/> is set, resolves the caller from the session cookie (and renews the cookie when the scope made a new token). Returns the scope when the
    /// door may go on; otherwise the refusal is written and null is returned.
    /// </summary>
    public static async Task<RequestScope?> EnterAsync(HttpContext ctx, bool person, int maxBody)
    {
        var request = ctx.Request;
        ctx.Response.Headers.CacheControl = "no-store";
        if (request.Headers[RequestChecks.Header] != "1" || !RequestChecks.SameOrigin(request) || !RequestChecks.FetchSiteOk(request)) { await HttpErrors.WriteAsync(ctx, Refused); return null; }
        if (request.ContentLength > maxBody) { await HttpErrors.WriteAsync(ctx, TooLarge); return null; }
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = maxBody;
        request.Body = new LimitedBody(request.Body, maxBody);

        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        scope.SetClient(ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx));
        if (!person) return scope;
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        var caller = await scope.ResolveCallerAsync(request.Cookies[Cookies.SessionName(app, request.IsHttps)], ctx.RequestAborted);
        if (scope.NewSessionToken is { } fresh) ctx.Response.Cookies.Append(Cookies.SessionName(app, request.IsHttps), fresh, Cookies.Options(request, TimeSpan.FromDays(Cookies.SessionDays)));
        if (caller is null) { await HttpErrors.WriteAsync(ctx, Error.Unauthorized()); return null; }
        return scope;
    }

    public static Task Json(HttpContext ctx, string json)
    {
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        return ctx.Response.WriteAsync(json, ctx.RequestAborted);
    }
}
