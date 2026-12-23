using Base.Accounts;
using Base.Core;
using Base.Web.Auth;

namespace Base.Web;

/// <summary>
/// The hub's order about its own Google grant (decision 892, CONTRACT.md "One return address for the hub's Google client", point 6): <c>POST /api/auth/hub/google-grant</c> with the form field <c>token</c>, a JWT the hub signed (checked like its logout token,
/// with its own <c>typ</c> and a short life, one use). <c>status</c> answers whether the person has a connection on the hub's client here; <c>revoke</c> revokes that token at Google and forgets the connection. This is the ONE place an app ends a grant of the hub's
/// client: whatever a person or an administrator does in the app only forgets. A connection made with the app's own other client is not the hub's grant and is neither named nor touched.
/// </summary>
public sealed class OutsideHubGrant(HubSettingsStore settings, HubDirectory directory, HubTokens tokens, HubFlowStore seen, UserStore users, OutsideStore store, OutsideClientResolver clients, OutsideClient client,
    OutsideRegistry registry, AuditStore audit, RateLimit limit, ILogger<OutsideHubGrant> log)
{
    private static readonly Error Bad = Error.Invalid("hub.token", "The token of the hub is not valid.");

    public async Task<IResult> HandleAsync(HttpContext ctx)
    {
        var ct = ctx.RequestAborted;
        ctx.Response.Headers.CacheControl = "no-store";
        if (!limit.Allow("hub-google-grant", ctx.ClientIp(), 60, out var wait)) return Error.TooMany(wait).ToHttp();
        if (!ctx.Request.HasFormContentType) return Bad.ToHttp();
        IFormCollection form;
        try { form = await ctx.Request.ReadFormAsync(ct); }
        catch (Exception e) when (e is BadHttpRequestException or InvalidDataException) { return Bad.ToHttp(); }
        if (form["token"].Count != 1 || form["token"][0] is not { Length: > 0 } jwt) return Bad.ToHttp();

        // as the logout: it works while the sign-in is switched off, as long as the hub is known
        var cfg = await settings.GetAsync(ct);
        if (!cfg.Complete) return Bad.ToHttp();
        var meta = await directory.DiscoverAsync(cfg.Url!, ct);
        if (!meta.Ok) return meta.Error!.ToHttp();
        var token = await tokens.ValidateGoogleGrantAsync(jwt, meta.Value, cfg.ClientId!, ct);
        if (!token.Ok) { log.LogWarning("A google-grant token was refused"); return Bad.ToHttp(); }
        if (!await seen.RememberGrantAsync(token.Value.Jti, token.Value.ExpiresAt, ct)) { log.LogWarning("A google-grant token was presented twice and ignored"); return Bad.ToHttp(); }

        var person = await users.FindByHubSubAsync(token.Value.Sub, ct);
        var provider = registry.Find(OutsideProviders.GoogleName);
        if (person is not null && provider is not null) await clients.LearnHubClientAsync(provider.Name, ct);          // an own client that is the hub's counts too
        if (!token.Value.Revoke) return Results.Json(new { connected = person is not null && provider is not null && await store.IsOnHubClientAsync(person.Id, provider.Name, ct) });
        return Results.Json(new { revoked = person is not null && provider is not null && await RevokeAsync(ctx, person, provider) });
    }

    /// <summary>Forgets the person's connection on the hub's client and revokes its token at Google: true when Google confirmed. An answer that does not come leaves the token in the queue, which keeps trying.</summary>
    private async Task<bool> RevokeAsync(HttpContext ctx, UserRow person, OutsideProvider provider)
    {
        // queued and forgotten first, in one statement: whatever happens next, the order is not lost
        var (forgot, row) = await store.ForgetForHubAsync(person.Id, provider.Name, ctx.RequestAborted);
        if (forgot) await audit.AddAsync(person.Name, "outside.disconnect", ctx.ClientIp(), $"provider={provider.Name}", ctx.RequestAborted);
        if (row is null) return false;
        if (await client.RevokeAsync(provider, row.Token, ctx.RequestAborted)) { await store.RevokeDoneAsync(row.Id, ctx.RequestAborted); return true; }
        await store.RevokeFailedAsync(row.Id, row.Attempts, ctx.RequestAborted);
        return false;
    }
}
