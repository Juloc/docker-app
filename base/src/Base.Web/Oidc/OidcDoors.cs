using Base.Core;
using Base.Service;
using Base.Ui;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Base.Web;

/// <summary>
/// The doors of the outside sign-in (AUTH-19), outside <c>/api</c> at the paths the providers' own libraries use (<see cref="OidcPaths"/>, listed with their proofs in <see cref="RawDoors.All"/>). They are thin: the steps of the flow are <see cref="OidcSignIn"/>.
/// <list type="bullet">
/// <item><c>POST /signin-oidc/begin</c>: the form of the sign-in page. Its own origin, nobody needs to be signed in. It answers with a page that moves on to the provider (a 303 from a form to another server is refused by <c>form-action 'self'</c>), or a 303 back to the sign-in page with the code of what went wrong.</item>
/// <item><c>GET /signin-oidc</c>: the provider sends the browser here. The state and the cookie of the flow bind it to the browser that began it; a failure signs nobody in.</item>
/// <item><c>GET /signout-callback-oidc</c>: where the provider sends the browser after its own sign-out. Says the person signed out on purpose, so the sign-in page does not start the provider again.</item>
/// <item><c>POST /signout-backchannel</c>: the provider's server. A signed logout token is the proof; it can carry no origin and no form token. Answers 200, or 400 <c>{"error":"invalid_request"}</c>.</item>
/// </list>
/// </summary>
internal static class OidcDoors
{
    public static void MapOidcDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(OidcPaths.Begin, BeginAsync).ExcludeFromDescription();
        app.MapGet(OidcPaths.Callback, CallbackAsync).ExcludeFromDescription();
        app.MapGet(OidcPaths.SignedOut, SignedOut).ExcludeFromDescription();
        app.MapPost(OidcPaths.BackChannelLogout, LogoutAsync).ExcludeFromDescription();
    }

    private static string WithQuery(string path, params (string Name, string? Value)[] query)
    {
        var parts = query.Where(q => q.Value is not null).Select(q => q.Name + "=" + Uri.EscapeDataString(q.Value!)).ToArray();
        return parts.Length == 0 ? path : path + (path.Contains('?') ? "&" : "?") + string.Join('&', parts);
    }

    private sealed class SeeOther(string to) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx)
        {
            ctx.Response.StatusCode = StatusCodes.Status303SeeOther;
            ctx.Response.Headers.Location = to;
            ctx.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        }
    }

    /// <summary>The answer of a door that sends the person on (to the provider, or on into the app): a page that moves on by itself (see <see cref="GoOn"/>; the session cookie is <c>SameSite=Strict</c>, so after the provider's redirect the person must land on a page of ours first).</summary>
    private sealed class GoOnResult(string to) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx) =>
            GoOn.WriteAsync(ctx, ctx.RequestServices.GetRequiredService<TextCatalog>().For(null, ctx.Request.Headers.AcceptLanguage), to);
    }

    // ---- begin ----

    private static async Task<IResult> BeginAsync(HttpContext ctx, OidcSignIn oidc)
    {
        if (await HubDoors.OwnFormAsync(ctx) is not { } form) return Results.Empty;
        var next = HubSignIn.SafePath(HubDoors.OneOf(form, "next"));
        var begun = await oidc.BeginAsync(ctx, next);
        Cookies.ClearSignedOut(ctx.Response, ctx.Request, ctx.RequestServices.GetRequiredService<AppId>());          // a press of the button is a sign-in on purpose
        if (begun.Ok && PageContext.CanSendAway(begun.Value)) return new GoOnResult(begun.Value);
        // a failure goes back to the sign-in page with the code of its text: the own form still works whatever the provider does
        var code = begun.Ok ? "oidc.failed" : OidcSignIn.IsShown(begun.Error!.Code) ? begun.Error.Code : "oidc.failed";
        return new SeeOther(WithQuery("/sign-in", ("oidc_error", code), ("next", next)));
    }

    // ---- callback ----

    private static async Task<IResult> CallbackAsync(HttpContext ctx, OidcSignIn oidc)
    {
        var done = await oidc.CompleteAsync(ctx);
        var back = HubSignIn.SafePath(done.Flow?.Back);
        if (done.Code is null) return new GoOnResult(back ?? "/");
        // a failure: back to the sign-in page, which says why (and does not start the provider again)
        return new SeeOther(WithQuery("/sign-in", ("oidc_error", done.Code), ("next", back)));
    }

    // ---- after the provider's own sign-out ----

    private static IResult SignedOut(HttpContext ctx)
    {
        // the person signed out on purpose: until they sign in on purpose the sign-in page does not send them to the provider by itself
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        ctx.Response.Cookies.Append(Cookies.SignedOutName(app, ctx.Request.IsHttps), "1", Cookies.SignedOutOptions(ctx.Request));
        return new SeeOther("/sign-in");
    }

    // ---- back-channel logout ----

    private static async Task<IResult> LogoutAsync(HttpContext ctx, OidcSignIn oidc)
    {
        var request = ctx.Request;
        // a small body, cut off while it is read, whatever the server in front does; no origin and no form token, the signed logout token is the proof (SEC-04)
        if (request.ContentLength > RawDoors.MaxBody) return Refused();
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = RawDoors.MaxBody;
        request.Body = new LimitedBody(request.Body, RawDoors.MaxBody);
        Result done;
        try { done = await oidc.LogoutAsync(ctx); }
        catch (Exception e) when (e is BadHttpRequestException or InvalidDataException) { return Refused(); }
        ctx.Response.Headers.CacheControl = "no-store";
        if (done.Ok) return Results.StatusCode(200);
        return done.Error!.Kind == ErrorKind.TooMany ? Results.StatusCode(429) : Refused();
    }

    private static IResult Refused() => Results.Json(new { error = "invalid_request" }, statusCode: 400);
}

/// <summary>The services of the outside sign-in in the host.</summary>
internal static class OidcModule
{
    public static IServiceCollection AddBaseOidc(this IServiceCollection services, IConfiguration cfg)
    {
        services.TryAddSingleton(sp => OidcConfig.From(cfg, sp.GetRequiredService<ILoggerFactory>().CreateLogger("Base.Oidc")));      // read once; a test registers its own first
        services.AddSingleton<OidcDirectory>(sp => new OidcDirectory(sp.GetRequiredService<OidcConfig>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<OidcTokens>();
        services.AddSingleton<OidcFlowStore>();
        services.AddSingleton<OidcSignIn>();
        services.AddSingleton<OidcAutoStart>();
        return services;
    }
}
