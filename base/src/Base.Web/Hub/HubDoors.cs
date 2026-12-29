using System.Text;
using System.Text.Encodings.Web;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Auth;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web;

/// <summary>
/// The four doors of the hub's flow in the 1.0 host (AUTH-13, AUTH-14), at the paths of 0.x because the hub knows them (<see cref="HubPaths"/>, listed with their proofs in <see cref="RawDoors"/>). They are thin: the steps of the flow, the token checks and the key
/// store are <see cref="HubSignIn"/> and its stores, unchanged. What is new here is only how a request is guarded and answered, since these are not pages:
/// <list type="bullet">
/// <item><c>POST begin</c>: the form of the sign-in page. Its own origin; nobody needs to be signed in. It answers with a page that moves on to the hub (<see cref="GoOn"/>: a 303 from a form to another server is refused by <c>form-action 'self'</c>), or a 303 back to the sign-in page with the code of what went wrong.</item>
/// <item><c>GET callback</c>: the hub sends the browser here. The state and the cookie of the flow bind it to the browser that began it; a failure signs nobody in.</item>
/// <item><c>GET continue</c>: our own page's next step when a question comes first (<see cref="HubJoins"/>): the cookie of the pending row is the proof; it binds the row to the account a proof names, asks, or signs in.</item>
/// <item><c>POST backchannel-logout</c>: the hub's server. A signed logout token (<c>logout_token</c>) or a signed settings event (<c>settings_token</c>, <see cref="HubSettingsEvent"/>) is the proof; it can carry no origin and no form token.</item>
/// </list>
/// Any other method on these paths is 405, and nothing else under <c>/api</c> is mapped but health and about (a test reads the endpoints of the host).
/// </summary>
internal static class HubDoors
{
    public static void MapHubDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(HubPaths.Begin, BeginAsync).ExcludeFromDescription();
        app.MapGet(HubPaths.Callback, CallbackAsync).ExcludeFromDescription();
        app.MapGet(HubPaths.Continue, ContinueAsync).ExcludeFromDescription();
        app.MapPost(HubPaths.BackChannelLogout, LogoutAsync).ExcludeFromDescription();
        app.MapPost(HubPaths.AiChoice, AiChoiceAsync).ExcludeFromDescription();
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

    /// <summary>The way back of a window a frame of another site's desk opened (decision 759): <c>/sign-in/window?frame=1...</c>. The documents on the way of that window keep the opener (<see cref="SecurityHeaders.KeepOpener"/>); every other keeps <c>same-origin</c>.</summary>
    internal static bool IsFrameWindow(string? back) =>
        back is not null && back.StartsWith(HubWindow.DonePath + "?" + HubFrame.FrameMark, StringComparison.Ordinal);

    // ---- begin ----

    private static async Task<IResult> BeginAsync(HttpContext ctx, HubSignIn hub)
    {
        if (await OwnFormAsync(ctx) is not { } form) return Results.Empty;
        var next = HubSignIn.SafePath(OneOf(form, "next"));
        var begun = await hub.BeginAsync(ctx, next);
        Cookies.ClearSignedOut(ctx.Response, ctx.Request, ctx.RequestServices.GetRequiredService<AppId>());          // a press of the button is a sign-in on purpose (decision 758)
        if (IsFrameWindow(next)) SecurityHeaders.KeepOpener(ctx);
        // a failure goes back to the sign-in page with the code of its text: the own form still works whatever the hub does
        return begun.Ok ? Landing(ctx, begun.Value) : SeeOther(WithQuery("/sign-in", ("hub_error", ShownCode(begun.Error!)), ("next", next)));
    }

    internal static Task Refuse(HttpContext ctx, Caller caller) => ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused."), caller);

    private const string JoinPage = "/sign-in/join";

    // ---- callback ----

    private static async Task<IResult> CallbackAsync(HttpContext ctx, HubSignIn hub)
    {
        var done = await hub.CompleteCoreAsync(ctx);
        var flow = done.Flow;
        var back = HubSignIn.SafePath(flow?.Back);
        if (IsFrameWindow(back))
        {
            SecurityHeaders.KeepOpener(ctx);
            // the server's word that this flow began for a frame: the end page reads it (and spends it) before it makes a code
            if (done.Code is null && !done.Pending) MarkFrameFlow(ctx);
        }
        // a silent try that found nobody signed in at the hub (decision 758) is no failure: the sign-in page, no error text, the hub's button first
        if (done.Code == HubSignIn.NoSession) return SeeOther(WithQuery("/sign-in", ("next", back)));
        if (done.Pending) return Landing(ctx, HubPaths.Continue);
        if (done.Code is null)
        {
            return Landing(ctx, back ?? "/");
        }
        // a "Connect" from the settings that failed goes back there (the person is signed in: the sign-in page would send them on)
        if (flow?.JoinUser is not null) return Landing(ctx, WithQuery("/account/hub", ("hub_error", done.Code)));
        // a failure: back to the sign-in page, which says why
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

    /// <summary>The server's word that a flow that began for a frame is done: the end page reads it (and spends it) before it makes a code (decision 759).</summary>
    internal static void MarkFrameFlow(HttpContext ctx) =>
        ctx.Response.Cookies.Append(Cookies.FrameFlowName(ctx.RequestServices.GetRequiredService<AppId>(), ctx.Request.IsHttps), "1", Cookies.FrameFlowOptions(ctx.Request));

    // ---- continue: the next step of a sign-in that waits ----

    private static async Task<IResult> ContinueAsync(HttpContext ctx, HubJoins joins, HubJoinCookies cookies, HubProof proofs, HubSettingsStore settings, SessionCookie sessionCookie, AccountService accounts, RateLimit limit, BaseAppOptions options)
    {
        var ip = ctx.ClientIp();
        if (!limit.Allow("hub-continue", ip, 30, out _)) return SeeOther(WithQuery("/sign-in", ("hub_error", "hub.failed")));
        var session = await accounts.ResolveSessionAsync(sessionCookie.Read(ctx.Request) ?? "", rotate: false, ctx.RequestAborted);
        var token = cookies.Read(ctx.Request);
        if (!(await settings.GetAsync(ctx.RequestAborted)).Active)
        {
            cookies.Clear(ctx);
            return SeeOther(WithQuery("/sign-in", ("hub_error", "hub.off")));
        }
        var host = await proofs.HostAsync(ctx);
        var look = await joins.LookAsync(token, session?.UserId, host, options.HubAsksFirst, ctx.RequestAborted);
        if (look.Pending?.Back is { } pendingBack && IsFrameWindow(HubSignIn.SafePath(pendingBack))) SecurityHeaders.KeepOpener(ctx);
        switch (look.Step)
        {
            case HubStep.Gone:
                cookies.Clear(ctx);
                return SeeOther(session is null ? WithQuery("/sign-in", ("hub_error", "hub.state")) : "/");
            case HubStep.Refused:
                await joins.RefuseAsync(token, look, ip, ctx.RequestAborted);
                cookies.Clear(ctx);
                return SeeOther(WithQuery(session is null ? "/sign-in" : "/account/hub", ("hub_error", look.Why!.Code)));
            case HubStep.Bind:
                await joins.NameAccountAsync(token!, look.AccountId!.Value, ctx.RequestAborted);
                return SeeOther(JoinPage);
            case HubStep.Question or HubStep.Choice:
                return SeeOther(JoinPage);
            case HubStep.SignInFirst:
                return SeeOther(WithQuery("/sign-in", ("next", HubPaths.Continue), ("local", "1")));
        }
        var signedIn = await joins.FinishAsync(token, session?.UserId ?? host, ip, ctx.Request.Headers.UserAgent, ctx.RequestAborted);
        cookies.Clear(ctx);
        if (!signedIn.Ok) return SeeOther(WithQuery("/sign-in", ("hub_error", HubSignIn.IsShown(signedIn.Error!.Code) ? signedIn.Error.Code : "hub.failed")));
        var back = HubSignIn.SafePath(look.Pending!.Back) ?? "/";
        sessionCookie.Write(ctx, signedIn.Value.Token);
        Cookies.ClearSignedOut(ctx.Response, ctx.Request, ctx.RequestServices.GetRequiredService<AppId>());
        if (IsFrameWindow(back)) MarkFrameFlow(ctx);
        return Landing(ctx, back);
    }

    // ---- back-channel logout ----

    private static async Task<IResult> LogoutAsync(HttpContext ctx, HubSignIn hub, HubSettingsEvent settingsEvent)
    {
        // as 0.x: no origin and no form token, the signed logout token is the proof (SEC-04)
        if (CutOff(ctx) is { } tooLarge) return tooLarge;
        // the second event of the same channel (decision 1138): its own form field and its own token type, so one is never taken for the other
        var done = ctx.Request.HasFormContentType && (await ctx.Request.ReadFormAsync(ctx.RequestAborted)).ContainsKey(HubSettingsEvent.Field)
            ? await settingsEvent.HandleAsync(ctx) : await hub.LogoutAsync(ctx);
        return done.Ok ? Results.StatusCode(200) : done.Error!.ToHttp();
    }

    /// <summary>The hub's server, no cookie and no origin: the signed token is the proof (SEC-04), and the body is cut off while it is read (<see cref="HubAiChoice"/>).</summary>
    private static async Task<IResult> AiChoiceAsync(HttpContext ctx, HubAiChoice choice) => CutOff(ctx) ?? await choice.HandleAsync(ctx);

    /// <summary>A small body for a door the hub's server posts to, cut off while it is read, whatever the server in front does: the answer when it is too large at once, else null.</summary>
    internal static IResult? CutOff(HttpContext ctx)
    {
        var request = ctx.Request;
        if (request.ContentLength > RawDoors.MaxBody) return TooLarge.ToHttp();
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = RawDoors.MaxBody;
        request.Body = new LimitedBody(request.Body, RawDoors.MaxBody);
        return null;
    }
}
