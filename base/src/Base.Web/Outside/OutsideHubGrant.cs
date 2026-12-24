using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web.Auth;

namespace Base.Web;

/// <summary>
/// The hub's order about its own Google grant (decision 892, CONTRACT.md "One return address for the hub's Google client", point 6): <c>POST /api/auth/hub/google-grant</c> with the form field <c>token</c>, a JWT the hub signed (checked like its logout token,
/// with its own <c>typ</c> and a short life, one use). <c>status</c> answers whether the person has a connection on the hub's client here (any of several accounts); <c>revoke</c> revokes the token of each such connection at Google and forgets them. This is the ONE place an app ends a grant of the hub's
/// client: whatever a person or an administrator does in the app only forgets. A connection made with the app's own other client is not the hub's grant and is neither named nor touched.
/// </summary>
public sealed class OutsideHubGrant(HubSettingsStore settings, HubDirectory directory, HubTokens tokens, HubFlowStore seen, UserStore users, OutsideStore store, OutsideClientResolver clients, OutsideClient client,
    OutsideRegistry registry, AuditStore audit, RateLimit limit, DataSources data, ILogger<OutsideHubGrant> log)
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

        var person = await users.FindByHubSubHereAsync(token.Value.Sub, ct);
        var provider = registry.Find(OutsideProviders.GoogleName);
        if (person is not null && provider is not null) await clients.LearnHubClientAsync(provider.Name, ct);          // an own client that is the hub's counts too
        if (!token.Value.Revoke) return Results.Json(new { connected = person is not null && provider is not null && await store.IsOnHubClientAsync(person.Id, provider.Name, ct) });
        return Results.Json(new { revoked = person is not null && provider is not null && await RevokeAsync(ctx, person, provider) });
    }

    /// <summary>
    /// Forgets EVERY connection of the person on the hub's client (decision 912: there may be several Google accounts, each a grant of its own) and revokes each token at Google: true only when there was one, all of them went and Google confirmed all. Each account
    /// goes in a transaction of its own, so an app's hook that fails for one keeps that one only. An answer that does not come leaves that token in the queue, which keeps trying.
    /// </summary>
    private async Task<bool> RevokeAsync(HttpContext ctx, UserRow person, OutsideProvider provider)
    {
        var ct = ctx.RequestAborted;
        var theirs = (await store.ListAsync(person.Id, provider.Name, ct)).Where(a => a.HubClient).Select(a => a.Id!.Value).ToList();
        var sent = new List<OutsideRevokeRow>();
        foreach (var account in theirs)
        {
            try
            {
                // queued and forgotten first, in one transaction (with what the app's hook removes): whatever happens after it, the order is not lost
                await using var tx = await SqlTx.BeginAsync(data.Write, ct);
                var (forgot, row) = await store.ForgetForHubAsync(tx, person.Id, provider.Name, account, ct);
                if (!forgot) continue;
                await provider.ForgottenAsync(tx, person.Id, account, ct);
                await audit.AddAsync(tx, person.Name, "outside.disconnect", ctx.ClientIp(), $"provider={provider.Name}", ct);
                await tx.CommitAsync(ct);
                if (row is not null) sent.Add(row);
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogError(e, "A connection of the provider {Provider} could not be forgotten on the hub's order", provider.Name); }
        }
        // side by side: the hub waits for one answer, also for a person with several accounts
        var answers = await Task.WhenAll(sent.Select(row => client.RevokeAsync(provider, row.Token, ct)));
        for (var i = 0; i < sent.Count; i++)
        {
            if (answers[i]) await store.RevokeDoneAsync(sent[i].Id, ct);
            else await store.RevokeFailedAsync(sent[i].Id, sent[i].Attempts, ct);
        }
        return theirs.Count > 0 && sent.Count == theirs.Count && answers.All(a => a);          // an account that stayed, or had no token to send, was not confirmed by anyone
    }
}
