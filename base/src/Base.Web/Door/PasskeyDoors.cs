using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web.Door;

/// <summary>
/// The doors of the passkey ceremony (AUTH-17): JSON that the script of the page (<c>b-passkey</c>) sends and reads, because the browser's WebAuthn API is script. They are not pages, so they carry the proof of a JSON request instead of the form token (SEC-04):
/// the own <c>Origin</c> and the header <c>X-Base: 1</c> (a foreign page cannot send it without a preflight, and the app allows none), and for the two that belong to a signed-in person also the session. Sign-in has no session yet: its proof is the own origin,
/// the throttle per address and the lock after wrong answers. Every door only reads, calls its service through the request scope (permission, step-up and counting as for a page) and writes the answer; the rules are <see cref="PasskeyService"/>'s.
/// <list type="bullet">
/// <item><c>login/begin</c>, <c>login/finish</c>: sign in without a user name (the options with an empty list, then the answer). The answer sets the session cookie.</item>
/// <item><c>invite/begin</c>: the options of the passkey that finishes an invitation (decision 788). No session, the link is the proof: the body names the token. There is no finish door: the invitation page's own post finishes it and shows the recovery codes once.</item>
/// <item><c>setup/begin</c>: the options of the passkey that makes the first account (decision 802). No session, the setup code of the server log is the proof: the body names the code and the name. There is no finish door: the setup page's own post finishes it and shows the recovery codes once.</item>
/// <item><c>register/begin</c>, <c>register/finish</c>: add a passkey: a plain press of the button, nobody is asked to sign in again (decision 762).</item>
/// </list>
/// The body of a finish is a few KiB (the attestation has no certificate chain: attestation is <c>none</c>); anything over <see cref="MaxBody"/> is refused before it is read.
/// </summary>
internal static class PasskeyDoors
{
    public const int MaxBody = 16 * 1024;

    private static readonly Error TooLarge = JsonDoor.TooLarge, NotValid = JsonDoor.NotValid;

    public static void MapPasskeyDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(PasskeyPaths.LoginBegin, ctx => Begin<BeginPasskeyLogin>(ctx, person: false)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.LoginFinish, ctx => Handle(ctx, person: false, ctx.RequestServices.GetRequiredService<FinishPasskeyLogin>(), SignedIn)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.RegisterBegin, ctx => Begin<BeginPasskeyRegistration>(ctx, person: true)).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.InviteBegin, InviteBegin).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.SetupBegin, SetupBegin).ExcludeFromDescription();
        app.MapPost(PasskeyPaths.RegisterFinish, ctx => Handle(ctx, person: true, ctx.RequestServices.GetRequiredService<FinishPasskeyRegistration>(), Added)).ExcludeFromDescription();
    }

    // ---- the answers ----

    private static Task Begin<TService>(HttpContext ctx, bool person) where TService : Service<None, PasskeyOptions> =>
        // the options are the library's JSON as it is: the script turns the base64url members into bytes
        Handle(ctx, person, ctx.RequestServices.GetRequiredService<TService>(), (c, _, options) => Json(c, options.Json));

    private static Task SignedIn(HttpContext ctx, PasskeyAnswer answer, SignedIn done)
    {
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        ctx.Response.Cookies.Append(Cookies.SessionName(app, ctx.Request.IsHttps), done.Token, Cookies.Options(ctx.Request, TimeSpan.FromDays(Cookies.SessionDays)));
        Cookies.ClearSignedOut(ctx.Response, ctx.Request, app);          // a sign-in on purpose (decision 758)
        return Json(ctx, JsonSerializer.Serialize(new { next = RequestChecks.LocalOrNull(answer.Next) ?? "/" }));
    }

    /// <summary>The options for the passkey of an invitation: the body is <c>{"token": "…"}</c>, the answer is the same options JSON as every begin. A dead link is the one dead-link answer (403), as behind the page.</summary>
    private static async Task InviteBegin(HttpContext ctx)
    {
        if (await JsonDoor.EnterAsync(ctx, person: false, MaxBody) is not { } scope) return;
        string? token;
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            token = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { await HttpErrors.WriteAsync(ctx, TooLarge); return; }
        catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidDataException) { await HttpErrors.WriteAsync(ctx, NotValid); return; }
        if (token is null) { await HttpErrors.WriteAsync(ctx, NotValid); return; }
        var result = await scope.Run(ctx.RequestServices.GetRequiredService<BeginInvitePasskey>(), new InviteToken(token), ctx.RequestAborted);
        if (!result.Ok) await HttpErrors.WriteAsync(ctx, result.Error!);
        else await Json(ctx, result.Value.Json);
    }

    /// <summary>The options for the passkey of the first account: the body is <c>{"code": "…", "user": "…"}</c>, the answer is the same options JSON as every begin. A wrong code is the setup's own answer (403, counted per address), a closed setup is 409.</summary>
    private static async Task SetupBegin(HttpContext ctx)
    {
        if (await JsonDoor.EnterAsync(ctx, person: false, MaxBody) is not { } scope) return;
        string? code = null, user = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                code = Text(doc.RootElement, "code", 64);
                user = Text(doc.RootElement, "user", 100);
            }
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { await HttpErrors.WriteAsync(ctx, TooLarge); return; }
        catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidDataException) { await HttpErrors.WriteAsync(ctx, NotValid); return; }
        if (code is null || user is null) { await HttpErrors.WriteAsync(ctx, NotValid); return; }
        var result = await scope.Run(ctx.RequestServices.GetRequiredService<BeginFirstPasskey>(), new FirstPasskeyBegin(code, user), ctx.RequestAborted);
        if (!result.Ok) await HttpErrors.WriteAsync(ctx, result.Error!);
        else await Json(ctx, result.Value.Json);
    }

    private static Task Added(HttpContext ctx, PasskeyAnswer _, PasskeyAdded added) => Json(ctx, JsonSerializer.Serialize(new { id = added.Id, name = added.Name }));

    private static Task Json(HttpContext ctx, string json) => JsonDoor.Json(ctx, json);

    // ---- the one way a request is guarded ----

    private static Task Handle<TOut>(HttpContext ctx, bool person, Service<None, TOut> service, Func<HttpContext, PasskeyAnswer, TOut, Task> write) =>
        Run(ctx, person, service, reads: false, write);

    private static Task Handle<TOut>(HttpContext ctx, bool person, Service<PasskeyAnswer, TOut> service, Func<HttpContext, PasskeyAnswer, TOut, Task> write) =>
        Run(ctx, person, service, reads: true, write);

    private static async Task Run<TIn, TOut>(HttpContext ctx, bool person, Service<TIn, TOut> service, bool reads, Func<HttpContext, PasskeyAnswer, TOut, Task> write)
    {
        if (await JsonDoor.EnterAsync(ctx, person, MaxBody) is not { } scope) return;
        var request = ctx.Request;
        var ct = ctx.RequestAborted;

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
