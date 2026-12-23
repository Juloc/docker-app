using System.Collections.Concurrent;
using Base.Accounts;

namespace Base.Web;

/// <summary>What <see cref="OutsideTokens.RejectedAsync"/> tells the app after the provider answered 401 to a token.</summary>
public enum OutsideRejection
{
    /// <summary>The token was old (another caller refreshed already) or this is the first 401: ask <see cref="OutsideTokens.AccessTokenAsync"/> for a fresh one and try once more.</summary>
    Retry,

    /// <summary>A second 401 on a fresh token: the connection is <c>needs_reconnect</c> now and nothing more is tried for this person until they connect again.</summary>
    Reconnect,
}

/// <summary>
/// The access token of a person at a provider, for the workers of an app (decision 367): <c>await tokens.AccessTokenAsync(person, "google", ct)</c> for the default account, <c>await tokens.AccessTokenAsync(person, "google", account, ct)</c> for one of several
/// (decision 912). It is refreshed when it runs out in less than two minutes, one refresh at a time per account (two calls at once do not both ask the provider). A refresh token the provider refuses (<c>invalid_grant</c>: revoked, unused too long) sets that
/// connection to <c>needs_reconnect</c>; so does a SECOND 401 of the provider on a token made after the first (<see cref="RejectedAsync(Guid, string, string, CancellationToken)"/>). The person's other accounts are not touched. The token goes to server code
/// only: never to a response, a log or an address.
/// </summary>
public sealed class OutsideTokens(OutsideStore store, OutsideClientResolver clients, OutsideClient client, OutsideRegistry registry, TimeProvider clock)
{
    private readonly ConcurrentDictionary<(Guid, Guid), SemaphoreSlim> _locks = new();

    /// <summary>A filter with a side effect only: tells the resolver and answers false, so the exception is handled (or goes on) exactly as before.</summary>
    private bool Noted(ResolvedOutsideClient used, OutsideException e) { clients.NoteFailure(used, e.Failure); return false; }

    /// <summary>
    /// The access token of the person's default account, or null when there is nothing to use: not connected, <c>needs_reconnect</c>, or the provider is not named by the app. Throws <see cref="OutsideException"/> (class <see cref="OutsideFailure.Unavailable"/>
    /// or other) when the provider could not be asked right now, so the worker backs off and tries later; the connection stays as it is.
    /// </summary>
    public async Task<string?> AccessTokenAsync(Guid userId, string provider, CancellationToken ct)
    {
        if (registry.Find(provider) is not { } p) return null;
        var row = await store.GetAsync(userId, provider, ct);
        return row is null ? null : await OfAsync(p, row, ct);
    }

    /// <summary>The same for the account with this id; also null when the person has no such account.</summary>
    public async Task<string?> AccessTokenAsync(Guid userId, string provider, Guid accountId, CancellationToken ct)
    {
        if (registry.Find(provider) is not { } p) return null;
        var row = await store.GetAsync(userId, provider, accountId, ct);
        return row is null ? null : await OfAsync(p, row, ct);
    }

    private async Task<string?> OfAsync(OutsideProvider p, OutsideAccountRow first, CancellationToken ct)
    {
        var (userId, provider, id) = (first.UserId, first.Provider, first.Id);
        OutsideAccountRow? row = first;
        if (row is { State: OutsideState.Connected, RefreshToken: null }) { await store.SetStateAsync(userId, provider, id, row.Generation, OutsideState.NeedsReconnect, "token_unreadable", ct); return null; }     // sealed under another key: a lost token
        if (row is not { Usable: true }) return null;
        if (Fresh(row)) return row.AccessToken;
        var gate = _locks.GetOrAdd((userId, id), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            row = await store.GetAsync(userId, provider, id, ct);                 // another caller may have refreshed while we waited
            if (row is not { Usable: true }) return null;
            if (Fresh(row)) return row.AccessToken;
            if (await clients.ResolveAsync(provider, ct) is not { } used) { await store.SetStateAsync(userId, provider, id, row.Generation, OutsideState.NeedsReconnect, "client_missing", ct); return null; }
            var cl = used.Client;
            // the connection was made with another client (an own one saved over the hub's, the hub's changed): its refresh token is not this client's, so it is not tried; the person connects again
            if (row.ClientId is not null && row.ClientId != cl.ClientId) { await store.SetStateAsync(userId, provider, id, row.Generation, OutsideState.NeedsReconnect, "client_changed", ct); return null; }
            try
            {
                var t = await client.RefreshAsync(p, cl.ClientId, cl.ClientSecret, row.RefreshToken!, ct);
                // kept only while the row is still the connect this refresh began under; a provider that rotates refresh tokens sends a new one, which replaces the old
                if (await store.SaveAccessAsync(userId, provider, id, row.Generation, t.AccessToken, clock.GetUtcNow().AddSeconds(t.ExpiresIn), t.RefreshToken, cl.ClientId, used.Source == OutsideClientSource.Hub, ct)) return t.AccessToken;
                // a reconnect (or a disconnect) came in while the provider was asked: what this refresh made belongs to the old connect and is not kept; the caller gets what the new one holds
                return await store.GetAsync(userId, provider, id, ct) is { Usable: true } now && Fresh(now) ? now.AccessToken : null;
            }
            catch (OutsideException e) when (Noted(used, e))            // the hub's copy may be old: it is fetched again soon (the exception goes on to the next filter)
            {
                throw;
            }
            catch (OutsideException e) when (e.Failure == OutsideFailure.InvalidGrant)
            {
                await store.SetStateAsync(userId, provider, id, row.Generation, OutsideState.NeedsReconnect, "invalid_grant", ct);
                return null;
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// The app tells that the provider answered 401 to <paramref name="rejectedToken"/>, a token of the person's default account. When that token is not the saved one any more, another caller refreshed already: <see cref="OutsideRejection.Retry"/>. The first
    /// 401 marks the saved token as run out (the next <see cref="AccessTokenAsync(Guid, string, CancellationToken)"/> refreshes) and says Retry; a second one within ten minutes, on the token made after the first, ends the connection
    /// (<see cref="OutsideRejection.Reconnect"/>).
    /// </summary>
    public async Task<OutsideRejection> RejectedAsync(Guid userId, string provider, string rejectedToken, CancellationToken ct) =>
        await store.GetAsync(userId, provider, ct) is { } row ? await RejectedOfAsync(row, rejectedToken, ct) : OutsideRejection.Reconnect;

    /// <summary>The same for a token of the account with this id; <see cref="OutsideRejection.Reconnect"/> and nothing changed when the person has no such account.</summary>
    public async Task<OutsideRejection> RejectedAsync(Guid userId, string provider, Guid accountId, string rejectedToken, CancellationToken ct) =>
        await store.GetAsync(userId, provider, accountId, ct) is { } row ? await RejectedOfAsync(row, rejectedToken, ct) : OutsideRejection.Reconnect;

    private async Task<OutsideRejection> RejectedOfAsync(OutsideAccountRow first, string rejectedToken, CancellationToken ct)
    {
        var (userId, provider, id) = (first.UserId, first.Provider, first.Id);
        var gate = _locks.GetOrAdd((userId, id), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (await store.GetAsync(userId, provider, id, ct) is not { State: OutsideState.Connected } row) return OutsideRejection.Reconnect;
            if (!string.Equals(row.AccessToken, rejectedToken, StringComparison.Ordinal)) return OutsideRejection.Retry;
            if (row.RejectedAt is { } before && clock.GetUtcNow() - before < OutsideRules.SecondRejection)
            {
                await store.SetStateAsync(userId, provider, id, row.Generation, OutsideState.NeedsReconnect, "unauthorized", ct);
                return OutsideRejection.Reconnect;
            }
            await store.RejectAccessAsync(userId, provider, id, row.Generation, ct);
            return OutsideRejection.Retry;
        }
        finally { gate.Release(); }
    }

    private bool Fresh(OutsideAccountRow row) => row.AccessToken is { Length: > 0 } && row.AccessExpiresAt is { } e && e > clock.GetUtcNow().AddMinutes(2);
}
