using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web;

/// <summary>The two paths of the connect protocol's API (listed with their proofs in <see cref="RawDoors.Connect"/>). The consent page is the page <c>/connect</c>.</summary>
public static class ConnectPaths
{
    public const string Token = "/api/connect/token";
    public const string Me = "/api/connect/me";
}

/// <summary>The body of the exchange: names follow OAuth (snake case). Anything else in the body is ignored. <c>grant: "install"</c> with <c>code</c> and <c>origin</c> is the install grant (decision 405).</summary>
internal sealed record ConnectTokenBody(string? Code, [property: JsonPropertyName("code_verifier")] string? CodeVerifier, string? Return, JsonElement? KeyKeep = null, JsonElement? Grant = null, string? Origin = null)
{
    /// <summary>
    /// The compatibility marker <c>keyKeep=1</c> (decision 369): the asking app knows that a granter may keep its key and sends the key it holds as Bearer. Absent (or null) is no marker; <c>"1"</c> or <c>1</c> is the marker; anything else is not a valid request.
    /// </summary>
    public (bool Valid, bool Marker) Keep => KeyKeep is not { } k || k.ValueKind == JsonValueKind.Null ? (true, false)
        : k.ValueKind == JsonValueKind.String && k.GetString() == "1" || k.ValueKind == JsonValueKind.Number && k.GetRawText() == "1" ? (true, true) : (false, false);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConnectTokenBody))]
internal sealed partial class ConnectJson : JsonSerializerContext;

/// <summary>
/// The two doors of the connect protocol that answer without a session (CONTRACT-03, SEC-03), mapped only for an app that offers connect (<c>BaseAppOptions.Connect</c>), both from the server of another app, so no Origin, no form token and no cookie:
/// <list type="bullet">
/// <item><c>POST /api/connect/token</c>: the exchange. The one-time code, its verifier (PKCE S256) and the return address it was bound to are the proof. Wrong tries are counted per address and the address is blocked (<c>429 rate_limited</c> with
/// <c>Retry-After</c>) BEFORE anything is compared, so a blocked address does not get through even with the right code. <c>200 {appId, scopes, key, base, signin}</c> once, or <c>{appId, scopes, keyKept: true, base, signin}</c> when the asking app sent the marker <c>keyKeep=1</c> and, as Bearer, the live key of this origin (decision 369: the key is kept and rights are added; any other exchange makes a fresh key); <c>400 invalid_grant</c> for a wrong verifier, a wrong return address, an old or a
/// used code; <c>400 invalid_request</c> for a body that is not one (it does not count against the limit).</item>
/// <item><c>DELETE /api/connect/me</c>: the app unlinks itself with its key as Bearer: <c>204</c>, the key is revoked; <c>401 invalid_key</c> for any other value (counted per address, in the bucket the app's own doors use for wrong keys).</item>
/// </list>
/// Errors have the shape <c>{"error":{"code":…,"message":…}}</c> of the AI gateway; no key, code or verifier is ever written to a log or to the history.
/// </summary>
internal static class ConnectDoors
{
    /// <summary>The exchange takes a body of a few short fields.</summary>
    public const int MaxBody = 4096;

    /// <summary>How many requests of one address may be at the door at the same moment.</summary>
    private const int MaxRunning = 4;

    private static readonly string[] ReservedFields = ["appid", "scopes", "key", "keykept", "base"];

    public static void MapConnectDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(ConnectPaths.Token, TokenAsync).ExcludeFromDescription();
        app.MapDelete(ConnectPaths.Me, MeAsync).ExcludeFromDescription();
    }

    private static Task Problem(HttpContext ctx, int status, string code, string message, int retryAfter = 0)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        if (retryAfter > 0) ctx.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject(); w.WriteStartObject("error"); w.WriteString("code", code); w.WriteString("message", message); w.WriteEndObject(); w.WriteEndObject();
        }
        return ctx.Response.Body.WriteAsync(buffer.ToArray(), ctx.RequestAborted).AsTask();
    }

    private static Task Limited(HttpContext ctx, string key) =>
        Problem(ctx, StatusCodes.Status429TooManyRequests, "rate_limited", "Too many wrong tries. Try again later.", Math.Max(1, ctx.RequestServices.GetRequiredService<LoginLimiter>().WaitSeconds(key)));

    /// <summary>The request scope of a raw door: it counts the database work and carries the client, as for a page.</summary>
    private static RequestScope Scope(HttpContext ctx)
    {
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        scope.SetClient(ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx));
        return scope;
    }

    // ---- the exchange ----

    private static async Task TokenAsync(HttpContext ctx)
    {
        var limiter = ctx.RequestServices.GetRequiredService<LoginLimiter>();
        var key = "ip:connect-token:" + ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx).Address;
        if (limiter.Wait(key) > TimeSpan.Zero) { await Limited(ctx, key); return; }       // BEFORE anything is read or compared
        // a burst at the same moment does not each open a transaction: at most a few exchanges of one address run at once, the rest is told to wait
        if (!limiter.TryBegin(key, MaxRunning)) { await Problem(ctx, StatusCodes.Status429TooManyRequests, "rate_limited", "Too many requests at the same moment. Try again.", 1); return; }
        try { await ExchangeAsync(ctx, limiter, key); }
        finally { limiter.End(key); }
    }

    private static async Task ExchangeAsync(HttpContext ctx, LoginLimiter limiter, string key)
    {
        var request = ctx.Request;
        ConnectTokenBody? body = null;
        if (request.ContentLength is null or <= MaxBody)
        {
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxBody;
            request.Body = new LimitedBody(request.Body, MaxBody);
            try { body = await JsonSerializer.DeserializeAsync(request.Body, ConnectJson.Default.ConnectTokenBody, ctx.RequestAborted); }
            catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidDataException) { body = null; }
        }
        // the install grant has a body of its own: {grant: "install", code, origin}
        if (body is { Grant: { } grantKind } && grantKind.ValueKind != JsonValueKind.Null)
        {
            await InstallAsync(ctx, limiter, key, body);
            return;
        }
        // a broken or incomplete request is a mistake of the app, not a guess at a code: invalid_request, and it does not count against the lock
        if (body is not { Code: not null, CodeVerifier: not null, Return: not null })
        {
            await Problem(ctx, StatusCodes.Status400BadRequest, "invalid_request", "Expected {code, code_verifier, return}.");
            return;
        }
        // a marker that is not exactly 1 is a mistake of the app, like a broken body: invalid_request, nothing is compared, no wrong try is counted
        var (valid, marker) = body.Keep;
        if (!valid)
        {
            await Problem(ctx, StatusCodes.Status400BadRequest, "invalid_request", "keyKeep: 1, or left out.");
            return;
        }
        // the key the app says it holds travels only in Authorization, and only with the marker; the granter keeps its key only when it is the live key of this origin, else it makes a fresh one
        var held = marker ? ConnectedApps.BearerOf(ctx.Request) : null;
        Result<ConnectRedeemed> result;
        try { result = await Scope(ctx).Run(ctx.RequestServices.GetRequiredService<RedeemConnect>(), new ConnectRedeemInput(body.Code, body.CodeVerifier, body.Return, held), ctx.RequestAborted); }
        catch (Exception e) when (!ctx.RequestAborted.IsCancellationRequested)
        {
            // a hook of the granter failed (OnChanged, OnGranted): the exchange was undone, the code is unused, the app may try again
            await FailedAsync(ctx, e);
            return;
        }
        if (!result.Ok)
        {
            if (result.Error!.Code == "invalid_grant")
            {
                limiter.Fail(key);
                await Problem(ctx, StatusCodes.Status400BadRequest, "invalid_grant", "The code is not valid (anymore).");
            }
            else if (result.Error!.Code == "unavailable") await Unavailable(ctx);
            else await Problem(ctx, StatusCodes.Status400BadRequest, "invalid_request", "Expected {code, code_verifier, return}.");
            return;
        }
        await WriteGranted(ctx, result.Value, ctx.RequestServices.GetRequiredService<ConnectOptions>());
    }

    /// <summary>The proof was right and none of the rights can be given now (decision 1057): nothing was made. Not a wrong try.</summary>
    private static Task Unavailable(HttpContext ctx) => Problem(ctx, StatusCodes.Status400BadRequest, "unavailable", "None of the rights can be given now. Try again later.");

    private static Task FailedAsync(HttpContext ctx, Exception e)
    {
        ctx.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("Base.Connect").LogError(e, "An exchange of connect failed and was undone.");
        return Problem(ctx, StatusCodes.Status500InternalServerError, "server_error", "The key could not be made. Try again.");
    }

    // ---- the install grant (decision 405) ----

    private static async Task InstallAsync(HttpContext ctx, LoginLimiter limiter, string key, ConnectTokenBody body)
    {
        var options = ctx.RequestServices.GetRequiredService<ConnectOptions>();
        // not a grant this app takes: a mistake of the caller, nothing is compared and no wrong try is counted
        if (options.Install is null || body.Grant is not { ValueKind: JsonValueKind.String } kind || kind.GetString() != "install")
        {
            await Problem(ctx, StatusCodes.Status400BadRequest, "unsupported_grant_type", "This app takes no such grant.");
            return;
        }
        if (body.Code is null || body.Origin is null)
        {
            await Problem(ctx, StatusCodes.Status400BadRequest, "invalid_request", "Expected {grant, code, origin}.");
            return;
        }
        // this app's own address as the request came to it: the fallback for the address the key is meant for (the hook may name it)
        var requestBase = ConnectRules.OriginOf(ctx.Request.Scheme + "://" + ctx.Request.Host.Value) ?? "";
        Result<ConnectRedeemed> result;
        try { result = await Scope(ctx).Run(ctx.RequestServices.GetRequiredService<InstallConnect>(), new ConnectInstallInput(body.Code, body.Origin, requestBase), ctx.RequestAborted); }
        catch (Exception e) when (!ctx.RequestAborted.IsCancellationRequested)
        {
            await FailedAsync(ctx, e);
            return;
        }
        if (!result.Ok)
        {
            if (result.Error!.Code == "invalid_grant")
            {
                limiter.Fail(key);
                await Problem(ctx, StatusCodes.Status400BadRequest, "invalid_grant", "The code is not valid (anymore).");
            }
            else if (result.Error!.Code == "unavailable") await Unavailable(ctx);
            else await Problem(ctx, StatusCodes.Status400BadRequest, "invalid_request", "Expected {grant, code, origin}.");
            return;
        }
        await WriteGranted(ctx, result.Value, options);
    }

    private static async Task WriteGranted(HttpContext ctx, ConnectRedeemed granted, ConnectOptions options)
    {
        IReadOnlyDictionary<string, JsonNode?>? extra = null;
        try
        {
            extra = options.ExtraForAsync is { } forKeyAsync ? await forKeyAsync(granted.App, !granted.KeyKept, ctx.RequestAborted)
                : options.ExtraFor is { } forKey ? forKey(granted.App, !granted.KeyKept) : options.Extra?.Invoke(granted.App);
        }
        catch (Exception) when (!ctx.RequestAborted.IsCancellationRequested) { extra = null; }       // a hook that fails never loses the key the person just allowed: the answer has the fields of the protocol
        // what OnGranted answered (made inside the transaction, decision 405) wins over what the hooks after the commit gave
        if (granted.Extra is { Count: > 0 } inside) extra = (extra ?? new Dictionary<string, JsonNode?>()).Where(p => !inside.ContainsKey(p.Key)).Concat(inside).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);

        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("appId", granted.AppId);
            w.WriteStartArray("scopes");
            foreach (var s in granted.Scopes) w.WriteStringValue(s);
            w.WriteEndArray();
            // the key only when this exchange made one; a kept key is never sent again (decision 369)
            if (granted.Key is not null) w.WriteString("key", granted.Key); else w.WriteBoolean("keyKept", true);
            w.WriteString("base", granted.Base);
            var signin = extra is not null && extra.TryGetValue("signin", out var given) ? given : null;
            w.WritePropertyName("signin");
            if (signin is null) w.WriteNullValue(); else signin.WriteTo(w);
            if (extra is not null)
                foreach (var (name, value) in extra)
                {
                    if (name.Equals("signin", StringComparison.OrdinalIgnoreCase) || ReservedFields.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                    if (options.CannotGive is not null && name.Equals("missing", StringComparison.OrdinalIgnoreCase)) continue;
                    w.WritePropertyName(name);
                    if (value is null) w.WriteNullValue(); else value.WriteTo(w);
                }
            // the rights asked for that could not be given now (decision 1057): only the right and a short code; left out when there is none, an older app ignores it
            if (granted.Missing is { Count: > 0 } left)
            {
                w.WriteStartArray("missing");
                foreach (var m in left)
                {
                    w.WriteStartObject(); w.WriteString("scope", m.Scope); w.WriteString("code", m.Code); w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        await ctx.Response.Body.WriteAsync(buffer.ToArray(), ctx.RequestAborted);
    }

    // ---- unlink ----

    private static async Task MeAsync(HttpContext ctx)
    {
        var limiter = ctx.RequestServices.GetRequiredService<LoginLimiter>();
        // its own bucket (apart from the exchange's and from every app door's), and a right key is never locked out: the lock refuses what fails, so wrong keys of others from the same address cannot stop an app from unlinking itself
        var key = ConnectedApps.LimitKey(ctx, "me");
        if (!limiter.TryBegin(key, MaxRunning)) { await Problem(ctx, StatusCodes.Status429TooManyRequests, "rate_limited", "Too many requests at the same moment. Try again.", 1); return; }
        try
        {
            Result<ConnectedApp> result;
            try { result = await Scope(ctx).Run(ctx.RequestServices.GetRequiredService<UnlinkConnect>(), ConnectedApps.BearerOf(ctx.Request) ?? "", ctx.RequestAborted); }
            catch (Exception e) when (!ctx.RequestAborted.IsCancellationRequested)
            {
                // the change was undone (a hook of the granter failed): the app is told plainly, and may try again
                ctx.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("Base.Connect").LogError(e, "Unlinking a connected app failed and was undone.");
                await Problem(ctx, StatusCodes.Status500InternalServerError, "server_error", "The key could not be taken back. Try again.");
                return;
            }
            if (!result.Ok)
            {
                if (limiter.Wait(key) > TimeSpan.Zero) { await Limited(ctx, key); return; }
                limiter.Fail(key);
                await Problem(ctx, StatusCodes.Status401Unauthorized, "invalid_key", "The key is not valid.");
                return;
            }
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            ctx.Response.Headers.CacheControl = "no-store";
        }
        finally { limiter.End(key); }
    }
}
