using Base.Accounts;
using Base.Data;
using Base.Web;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Paperless;

/// <summary>Queues every switched-on search whose last run is older than the interval, once a minute. A button (fetch now) never waits for it.</summary>
internal sealed class PaperlessScheduler(PaperlessStore store, PaperlessOptions options, PaperlessAccess access, Jobs jobs, TimeProvider time, ILogger<PaperlessScheduler> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    internal async Task TickAsync(CancellationToken ct)
    {
        var setup = await store.SetupAsync(ct);
        if (setup.Address is null) return;
        var due = await store.Data.QueryAsync($"""
            select s.user_id, s.kind from paperless_searches s
              join paperless_connections c on c.user_id = s.user_id
              join users u on u.id = s.user_id and {PersonAccess.Holds("u")}
            where s.enabled and (s.last_run_at is null or s.last_run_at <= $1)
            """, static r => (Person: r.GetGuid(0), Kind: r.GetString(1)), ct, time.GetUtcNow() - TimeSpan.FromMinutes(setup.Interval));
        foreach (var (person, kind) in due.Where(d => options.Find(d.Kind) is not null))
        {
            if (!await access.MayAsync(person, ct)) continue;
            await using var tx = await SqlTx.BeginAsync(store.Data, ct);
            await PaperlessRunner.QueueAsync(jobs, tx, person, kind, "due", 0, ct);
            await tx.CommitAsync(ct);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(Every, time, stoppingToken);
                try { await TickAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("The Paperless searches could not be queued: {Error}", e.GetType().Name); }
            }
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
