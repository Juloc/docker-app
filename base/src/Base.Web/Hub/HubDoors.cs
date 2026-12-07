using System.Text;
using System.Text.Encodings.Web;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web;

/// <summary>
/// The four doors of the hub's flow in the 1.0 host (AUTH-13, AUTH-14), at the paths of 0.x because the hub knows them (<see cref="HubPaths"/>, listed with their proofs in <see cref="RawDoors"/>). They are thin: the steps of the flow, the token checks and the key
/// store are <see cref="HubSignIn"/> and its stores, unchanged. What is new here is only how a request is guarded and answered, since these are not pages:
/// <list type="bullet">
/// <item><c>POST begin</c>: the form of the sign-in page. Its own origin; nobody needs to be signed in. It answers with a page that moves on to the hub (<see cref="GoOn"/>: a 303 from a form to another server is refused by <c>form-action 'self'</c>), or a 303 back to the sign-in page with the code of what went wrong.</item>
/// <item><c>POST confirm</c>: the form of the confirm page of a person of the hub (AUTH-15). The origin, the session and the session's form token, as a page's post; the same page to the hub with <c>prompt=login</c>.</item>
/// <item><c>GET callback</c>: the hub sends the browser here. The state and the cookie of the flow bind it to the browser that began it; a failure signs nobody in.</item>
/// <item><c>POST backchannel-logout</c>: the hub's server. A signed logout token is the proof; it can carry no origin and no form token.</item>
/// </list>
/// Any other method on these paths is 405, and nothing else under <c>/api</c> is mapped but health and about (a test reads the endpoints of the host).
/// </summary>
internal static class HubDoors
{
    public static void MapHubDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(HubPaths.Begin, BeginAsync).ExcludeFromDescription();
        app.MapPost(HubPaths.Confirm, ConfirmAsync).ExcludeFromDescription();
        app.MapGet(HubPaths.Callback, CallbackAsync).ExcludeFromDescription();
        app.MapPost(HubPaths.BackChannelLogout, LogoutAsync).ExcludeFromDescription();
    }

    // ---- shared steps ----

    private static readonly Error TooLarge = new(ErrorKind.TooLarge, "too_large", "The request is too large.");

    internal static Task Refuse(HttpContext ctx) => ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused."));

    /// <summary>The form of the own page: from this host by headers alone, small, and read once. Null when the request was already answered (refused, too large, unreadable).</summary>
    internal static async Task<IFormCollection?> OwnFormAsync(HttpContext ctx)
    {
        var request = ctx.Request;
        var errors = ctx.RequestServices.GetRequiredService<ErrorPages>();
        if (!RequestChecks.SameOriginForm(request) || !RequestChecks.FetchSiteOk(request)) { await Refuse(ctx); return null; }
        if (request.ContentLength > RawDoors.MaxBody) { await errors.WriteAsync(ctx, TooLarge); return null; }
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = RawDoors.MaxBody;
        request.Body = new LimitedBody(request.Body, RawDoors.MaxBody);
        if (!request.HasFormContentType) { await errors.WriteAsync(ctx, Error.Invalid("invalid", "The form could not be read.")); return null; }
        try { return await request.ReadFormAsync(ctx.RequestAborted); }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { await errors.WriteAsync(ctx, TooLarge); return null; }
        catch (Exception e) when (e is BadHttpRequestException or InvalidDataException) { await errors.WriteAsync(ctx, Error.Invalid("invalid", "The form could not be read.")); return null; }
    }

    internal static string OneOf(IFormCollection form, string name) => form[name].Count == 1 ? form[name][0] ?? "" : "";

    private static IResult SeeOther(string to) => new Redirect(to);

    /// <summary>A 303 to an address, with the headers of a page answer. The address is a path of this server or the hub's authorization endpoint the flow itself made.</summary>
    private sealed class Redirect(string to) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx)
        {
            ctx.Response.StatusCode = StatusCodes.Status303SeeOther;
            ctx.Response.Headers.Location = to;
            ctx.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        }
    }

    /// <summary>The code a failed begin goes back to the page with: one of the texts the page has, else the general one.</summary>
    private static string ShownCode(Error error) => HubSignIn.IsShown(error.Code) ? error.Code : "hub.failed";

    private static string WithQuery(string path, params (string Name, string? Value)[] query)
    {
        var parts = query.Where(q => q.Value is not null).Select(q => q.Name + "=" + Uri.EscapeDataString(q.Value!)).ToArray();
        return parts.Length == 0 ? path : path + (path.Contains('?') ? "&" : "?") + string.Join('&', parts);
    }

    // ---- begin ----

    private static async Task<IResult> BeginAsync(HttpContext ctx, HubSignIn hub)
    {
        if (await OwnFormAsync(ctx) is not { } form) return Results.Empty;
        var next = HubSignIn.SafePath(OneOf(form, "next"));
        var begun = await hub.BeginAsync(ctx, null, next);
        // a failure goes back to the sign-in page with the code of its text: the own form still works whatever the hub does
        return begun.Ok ? Landing(ctx, begun.Value) : SeeOther(WithQuery("/sign-in", ("hub_error", ShownCode(begun.Error!)), ("next", next)));
    }

    // ---- confirm ----

    private static async Task<IResult> ConfirmAsync(HttpContext ctx, HubSignIn hub, ReadStepUp stepUp)
    {
        if (await OwnFormAsync(ctx) is not { } form) return Results.Empty;
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        scope.SetClient(ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx));
        var cookie = ctx.Request.Cookies[Cookies.SessionName(ctx.RequestServices.GetRequiredService<AppId>(), ctx.Request.IsHttps)];
        var caller = await scope.ResolveCallerAsync(cookie, ctx.RequestAborted);
        if (caller is null) { await ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, Error.Unauthorized()); return Results.Empty; }
        // SEC-04 (c): the session's token in the form
        if (!RequestChecks.TokenEquals(OneOf(form, RequestChecks.TokenField), caller.FormToken)) { await Refuse(ctx, caller); return Results.Empty; }

        var back = HubSignIn.SafePath(OneOf(form, "next")) ?? "/";
        var purpose = new string([.. OneOf(form, "purpose").Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-').Take(60)]);
        var confirmPath = WithQuery(StepUpRule.ConfirmPath, ("purpose", purpose.Length == 0 ? null : purpose), ("next", back));
        // only a person who confirms at the hub (no authenticator here) is sent there; anybody else confirms with a password or a code
        var way = await scope.Run(stepUp, default, ctx.RequestAborted);
        if (!way.Ok || way.Value.Way != StepUpWays.Hub) return SeeOther(confirmPath);
        var begun = await hub.BeginAsync(ctx, new HubConfirm(caller.UserId, caller.SessionId, purpose.Length == 0 ? null : purpose), back);
        return begun.Ok ? Landing(ctx, begun.Value) : SeeOther(WithQuery(confirmPath, ("hub_error", ShownCode(begun.Error!))));
    }

    internal static Task Refuse(HttpContext ctx, Caller caller) => ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused."), caller);

    // ---- callback ----

    private static async Task<IResult> CallbackAsync(HttpContext ctx, HubSignIn hub)
    {
        var done = await hub.CompleteCoreAsync(ctx);
        var flow = done.Flow;
        var back = HubSignIn.SafePath(flow?.Back);
        if (done.Code is null)
        {
            var confirmed = flow!.Confirm is not null;
            if (confirmed) ctx.Response.Cookies.Append(Cookies.HintName(ctx.RequestServices.GetRequiredService<AppId>(), ctx.Request.IsHttps), "stepup.done", Cookies.Options(ctx.Request, TimeSpan.FromSeconds(30)));
            return Landing(ctx, back ?? "/");
        }
        // a failure: a person who only confirms is still signed in as before and goes back to the confirm page, which says why; anybody else to the sign-in page
        if (flow?.Confirm is { } confirm)
            return Landing(ctx, WithQuery(StepUpRule.ConfirmPath, ("purpose", confirm.Purpose), ("next", back ?? "/"), ("hub_error", done.Code)));
        return SeeOther(WithQuery("/sign-in", ("hub_error", done.Code), ("next", back)));
    }

    /// <summary>
    /// The page the person lands on once the hub has sent them here with a session (or a session they still have): a tiny page that goes on to <paramref name="to"/> at once, not a redirect. The browser counts a redirect that follows a visit
    /// from another site as still coming from that site and then withholds the session cookie, which is <c>SameSite=Strict</c> (AUTH-02); a page of ours that moves on by itself is the app's own, so the cookie comes with the next request.
    /// It needs no script (a plain <c>refresh</c>, and a link for a browser that does not follow it), so the content policy stays as it is.
    /// </summary>
    private static IResult Landing(HttpContext ctx, string to) => new GoOnResult(to);

    /// <summary>The answer of a door that sends the person on (to the hub, or on into the app): <see cref="GoOn"/>, a page that moves on by itself.</summary>
    private sealed class GoOnResult(string to) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx) =>
            GoOn.WriteAsync(ctx, ctx.RequestServices.GetRequiredService<TextCatalog>().For(null, ctx.Request.Headers.AcceptLanguage), to);
    }

    // ---- back-channel logout ----

    private static async Task<IResult> LogoutAsync(HttpContext ctx, HubSignIn hub)
    {
        var request = ctx.Request;
        // as 0.x: a small body, cut off while it is read, whatever the server in front does; no origin and no form token, the signed logout token is the proof (SEC-04)
        if (request.ContentLength > RawDoors.MaxBody) return TooLarge.ToHttp();
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = RawDoors.MaxBody;
        request.Body = new LimitedBody(request.Body, RawDoors.MaxBody);
        var done = await hub.LogoutAsync(ctx);
        return done.Ok ? Results.StatusCode(200) : done.Error!.ToHttp();
    }
}
