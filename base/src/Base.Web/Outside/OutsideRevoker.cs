using Base.Accounts;
using Microsoft.Extensions.Hosting;

namespace Base.Web;

/// <summary>
/// Works the queue of tokens to revoke (decision 367): each token is sent to its provider and leaves the queue only when the provider answered 2xx or 400 (an invalid token is revoked already). Anything else (the network, 429, 5xx, a refusal) keeps it, with a
/// later try that doubles from a minute up to an hour (<see cref="OutsideRules.Backoff"/>), until the week is over (<see cref="OutsideStore.PurgeRevokeQueueAsync"/>). A disconnect, another account, a refused grant and a deleted person (by trigger) all queue first,
/// so a token is never forgotten here while it still lives at the provider. Before a row is sent the base asks whether it is on the hub's client, which other apps share: then it is dropped unsent (decision 892). A hosted worker while the app names a provider; a service that has just queued a token calls <see cref="RunDueAsync"/> at once too.
/// </summary>
public sealed class OutsideRevoker(OutsideStore store, OutsideClient client, OutsideRegistry registry, OutsideClientResolver clients, TimeProvider clock, ILogger<OutsideRevoker> log, ErrorBuffer? errors = null) : BackgroundService
{
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Tries every row that is due, one batch (at most 20), one at a time so the worker and a service never revoke the same row together. Waits its turn: for the worker and for tests.</summary>
    public async Task RunDueAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        await RunLockedAsync(null, ct);
    }

    /// <summary>
    /// For a request (finish, disconnect): tries the due rows of THIS person only, and only when nobody else is working the queue; when the worker is busy the request does not wait behind it (it would hold a person's page for a slow provider) and the worker takes the
    /// row later. Never throws for a provider that does not answer.
    /// </summary>
    public async Task TryRunDueAsync(Guid userId, CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, ct)) return;
        await RunLockedAsync(userId, ct);
    }

    private async Task RunLockedAsync(Guid? forUser, CancellationToken ct)
    {
        try
        {
            foreach (var row in await store.DueRevokesAsync(20, ct, forUser))
            {
                // the ONE place that asks before a token is sent (decision 892): a token on the hub's client is never sent, except on the hub's own order
                if (!row.ByHub && registry.Find(row.Provider) is not null)
                {
                    var verdict = await clients.RevokeVerdictAsync(row.Provider, row.ClientId, ct);
                    if (verdict == OutsideRevokeVerdict.Drop) { await store.RevokeDoneAsync(row.Id, ct); continue; }
                    if (verdict == OutsideRevokeVerdict.Wait) { await store.PostponeRevokeAsync(row.Id, ct); continue; }
                }
                // a provider the app does not name any more cannot be asked: the row waits (and the week ends it)
                var done = registry.Find(row.Provider) is { } provider && await client.RevokeAsync(provider, row.Token, ct);
                if (done) await store.RevokeDoneAsync(row.Id, ct);
                else await store.RevokeFailedAsync(row.Id, row.Attempts, ct);
            }
        }
        finally { _one.Release(); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        var purged = DateTimeOffset.MinValue;
        try
        {
            do
            {
                try
                {
                    await RunDueAsync(stoppingToken);
                    if (clock.GetUtcNow() - purged > TimeSpan.FromHours(1)) { await store.PurgeRevokeQueueAsync(stoppingToken); purged = clock.GetUtcNow(); }
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Revoking outside tokens failed; it is tried again in half a minute"); errors?.Worker(nameof(OutsideRevoker), e); }      // never a token in the message
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
