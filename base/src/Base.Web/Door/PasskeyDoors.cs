using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web.Door;

/// <summary>
/// The doors of the passkey ceremony (AUTH-17): JSON that the script of the page (<c>b-passkey</c>) sends and reads, because the browser's WebAuthn API is script. They are not pages, so they carry the proof of a JSON request instead of the form token (SEC-04):
/// the own <c>Origin</c> and the header <c>X-Base: 1</c> (a foreign page cannot send it without a preflight, and the app allows none), and for the three that belong to a signed-in person also the session. Sign-in has no session yet: its proof is the own origin,
/// the throttle per address and the lock after wrong answers. Every door only reads, calls its service through the request scope (permission, step-up and counting as for a page) and writes the answer; the rules are <see cref="PasskeyService"/>'s.
/// <list type="bullet">
/// <item><c>login/begin</c>, <c>login/finish</c>: sign in without a user name (the options with an empty list, then the answer). The answer sets the session cookie.</item>
/// <item><c>register/begin</c>, <c>register/finish</c>: add a passkey. <c>begin</c> asks for a fresh proof (<c>stepup.needed</c> with the purpose <c>passkey.add</c>, which the script leads to the confirm page).</item>
/// <item><c>confirm/begin</c>, <c>confirm/finish</c>: confirm a step with a passkey instead of the password (AUTH-15).</item>
/// </list>
/// The body of a finish is a few KiB (the attestation has no certificate chain: attestation is <c>none</c>); anything over <see cref="MaxBody"/> is refused before it is read.
/// </summary>
internal static class PasskeyDoors
{
    public const int MaxBody = 16 * 1024;

    private static readonly Error Refused = Error.Forbidden("request.refused", "Request refused.");
    private static readonly Error TooLarge = new(ErrorKind.TooLarge, "too_large", "The request is too large.");
    private static readonly Error NotValid = Error.Invalid("invalid", "The input is not valid JSON of the expected shape.");

    public static void MapPasskeyDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(PasskeyPaths.LoginBegin, ctx => Begin<BeginPasskeyLogin>(ctx, person: false)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.LoginFinish, ctx => Handle(ctx, person: false, ctx.RequestServices.GetRequiredService<FinishPasskeyLogin>(), SignedIn)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.RegisterBegin, ctx => Begin<BeginPasskeyRegistration>(ctx, person: true)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.RegisterFinish, ctx => Handle(ctx, person: true, ctx.RequestServices.GetRequiredService<FinishPasskeyRegistration>(), Added)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.ConfirmBegin, ctx => Begin<BeginPasskeyConfirm>(ctx, person: true)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.ConfirmFinish, ctx => Handle(ctx, person: true, ctx.RequestServices.GetRequiredService<FinishPasskeyConfirm>(), Confirmed)).ExcludeFromDescription();
    }

    // ---- the answers ----

    private static Task Begin<TService>(HttpContext ctx, bool person) where TService : Service<None, PasskeyOptions> =>
        // the options are the library's JSON as it is: the script turns the base64url members into bytes
        Handle(ctx, person, ctx.RequestServices.GetRequiredService<TService>(), (c, _, options) => Json(c, options.Json));

    private static Task SignedIn(HttpContext ctx, PasskeyAnswer answer, SignedIn done)
    {
        ctx.Response.Cookies.Append(Cookies.SessionName(ctx.RequestServices.GetRequiredService<AppId>(), ctx.Request.IsHttps), done.Token, Cookies.Options(ctx.Request, TimeSpan.FromDays(Cookies.SessionDays)));
        return Json(ctx, JsonSerializer.Serialize(new { next = RequestChecks.LocalOrNull(answer.Next) ?? "/" }));
    }

    private static Task Added(HttpContext ctx, PasskeyAnswer _, PasskeyAdded added) => Json(ctx, JsonSerializer.Serialize(new { id = added.Id, name = added.Name }));

    private static Task Confirmed(HttpContext ctx, PasskeyAnswer _, PasskeyConfirmed done) => Json(ctx, JsonSerializer.Serialize(new { until = done.Until }));

    private static Task Json(HttpContext ctx, string json)
    {
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        return ctx.Response.WriteAsync(json, ctx.RequestAborted);
    }

    // ---- the one way a request is guarded ----

    private static Task Handle<TOut>(HttpContext ctx, bool person, Service<None, TOut> service, Func<HttpContext, PasskeyAnswer, TOut, Task> write) =>
        Run(ctx, person, service, reads: false, write);

    private static Task Handle<TOut>(HttpContext ctx, bool person, Service<PasskeyAnswer, TOut> service, Func<HttpContext, PasskeyAnswer, TOut, Task> write) =>
        Run(ctx, person, service, reads: true, write);

    private static async Task Run<TIn, TOut>(HttpContext ctx, bool person, Service<TIn, TOut> service, bool reads, Func<HttpContext, PasskeyAnswer, TOut, Task> write)
    {
        var request = ctx.Request;
        ctx.Response.Headers.CacheControl = "no-store";
        // SEC-04 by headers alone, before the body is touched and before the database is asked
        if (request.Headers[RequestChecks.Header] != "1" || !RequestChecks.SameOrigin(request) || !RequestChecks.FetchSiteOk(request)) { await HttpErrors.WriteAsync(ctx, Refused); return; }
        if (request.ContentLength > MaxBody) { await HttpErrors.WriteAsync(ctx, TooLarge); return; }
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxBody;
        request.Body = new LimitedBody(request.Body, MaxBody);

        var ct = ctx.RequestAborted;
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        scope.SetClient(ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx));
        if (person)
        {
            var app = ctx.RequestServices.GetRequiredService<AppId>();
            var caller = await scope.ResolveCallerAsync(request.Cookies[Cookies.SessionName(app, request.IsHttps)], ct);
            if (scope.NewSessionToken is { } fresh) ctx.Response.Cookies.Append(Cookies.SessionName(app, request.IsHttps), fresh, Cookies.Options(request, TimeSpan.FromDays(Cookies.SessionDays)));
            if (caller is null) { await HttpErrors.WriteAsync(ctx, Error.Unauthorized()); return; }
        }

        PasskeyAnswer answer = new("");
        if (reads)
        {
            try { answer = await ReadAnswerAsync(request, ct); }
            catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { await HttpErrors.WriteAsync(ctx, TooLarge); return; }
            catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidDataException) { await HttpErrors.WriteAsync(ctx, NotValid); return; }
        }

        var result = await scope.Run(service, reads ? (TIn)(object)answer : default!, ct);
        if (!result.Ok) await HttpErrors.WriteAsync(ctx, result.Error!);
        else await write(ctx, answer, result.Value);
    }

    /// <summary>The body: <c>{"credential": {…}, "name": "…", "next": "/…"}</c>. The credential is the browser's answer as JSON, kept as text for the library; a missing or wrong shape is not valid (400).</summary>
    private static async Task<PasskeyAnswer> ReadAnswerAsync(HttpRequest request, CancellationToken ct)
    {
        using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("credential", out var credential) || credential.ValueKind != JsonValueKind.Object) throw new InvalidDataException("No credential.");
        return new PasskeyAnswer(credential.GetRawText(), Text(root, "name", 200), Text(root, "next", 2000));
    }

    private static string? Text(JsonElement root, string name, int max) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Length <= max ? s : null;
}
