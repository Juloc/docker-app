using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Push;

namespace Base.Web.Door;

/// <summary>
/// The three doors of the phone push (decision 403) that the script of the page (<c>b-push</c>) reaches, because the browser's <c>PushManager</c> is script. They are no pages, so each carries the proof of a JSON request, the own <c>Origin</c> and the header
/// <c>X-Base: 1</c> and the session of the person (<see cref="DoorProof.Session"/>, listed in <c>RawDoors</c>); the guard is the one of <see cref="JsonDoor"/>. A door only reads, calls its service through the request scope (permission, counting) and writes the answer.
/// <list type="bullet">
/// <item><c>key</c>: the public key of the app's VAPID pair (made at the first call), which the browser needs to make a subscription.</item>
/// <item><c>subscribe</c>: stores the subscription of this device: <c>{"endpoint", "p256dh", "auth"}</c> as the browser's <c>toJSON()</c> gives them.</item>
/// <item><c>unsubscribe</c>: removes the person's own subscription with the given <c>{"endpoint"}</c>.</item>
/// </list>
/// A person is throttled per address and minute (the doors cost a statement or two, a person switches push on a few times). The body is a few hundred bytes; anything over <see cref="RawDoors.MaxBody"/> is refused before it is read.
/// </summary>
internal static class PushDoors
{
    private const int PerMinute = 30;

    public static void MapPushDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(PushPaths.Key, ctx => Run(ctx, ctx.RequestServices.GetRequiredService<ReadPushKey>(), reads: false, (c, key) => JsonDoor.Json(c, JsonSerializer.Serialize(new { key = key.Key })))).ExcludeFromDescription();
        app.MapPost(PushPaths.Subscribe, ctx => Run(ctx, ctx.RequestServices.GetRequiredService<SubscribePush>(), reads: true, (c, done) => JsonDoor.Json(c, JsonSerializer.Serialize(new { id = done.Id, created = done.Created })))).ExcludeFromDescription();
        app.MapPost(PushPaths.Unsubscribe, ctx => Run(ctx, ctx.RequestServices.GetRequiredService<UnsubscribePush>(), reads: true, (c, _) => JsonDoor.Json(c, "{}"))).ExcludeFromDescription();
    }

    private static async Task Run<TIn, TOut>(HttpContext ctx, Service<TIn, TOut> service, bool reads, Func<HttpContext, TOut, Task> write)
    {
        if (await JsonDoor.EnterAsync(ctx, person: true, RawDoors.MaxBody) is not { } scope) return;
        var ct = ctx.RequestAborted;
        // the throttle follows the proof of the session: a stranger without one is refused above, before this counts anything
        if (!ctx.RequestServices.GetRequiredService<RateLimit>().Allow("push", ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx).Address, PerMinute, out var retry))
        { await HttpErrors.WriteAsync(ctx, Error.TooMany(retry)); return; }

        var input = default(TIn);
        if (reads)
        {
            try { input = (TIn)(object)await ReadAsync(ctx.Request, ct); }
            catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { await HttpErrors.WriteAsync(ctx, JsonDoor.TooLarge); return; }
            catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidDataException) { await HttpErrors.WriteAsync(ctx, JsonDoor.NotValid); return; }
        }
        var result = await scope.Run(service, input!, ct);
        if (!result.Ok) await HttpErrors.WriteAsync(ctx, result.Error!);
        else await write(ctx, result.Value);
    }

    /// <summary>The body: an object of text members; a missing or wrong shape is not valid (400). The members are checked by the service, not here.</summary>
    private static async Task<PushSubscribeInput> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("No object.");
        return new PushSubscribeInput(Text(root, "endpoint"), Text(root, "p256dh"), Text(root, "auth"), Text(root, "label"));
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Length <= 2048 ? s : null;
}
