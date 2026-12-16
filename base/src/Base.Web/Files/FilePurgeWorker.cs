using Base.Accounts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Web.Files;

/// <summary>
/// The upkeep of the file part (decision 407, FILE-01), once an hour and only for an app that sets <c>BaseAppOptions.Files</c>: it removes the bytes of the files that were deleted a day ago and then their rows; it removes the files on disk that no row knows
/// (an upload that stopped between the move and the row, a person who was deleted: their rows went with them) once they are a day old; it removes the temporary files an upload left (older than six hours); and it forgets links that ran out a month ago.
/// <see cref="RunOnceAsync"/> is public so a test runs one round. A fault is logged and the next round tries again; nothing here is ever fatal.
/// </summary>
public sealed class FilePurgeWorker(NpgsqlDataSource db, FileDisk disk, IEnumerable<IFileObserver> observers, TimeProvider clock, ILogger<FilePurgeWorker> log, ErrorBuffer? errors = null) : BackgroundService
{
    private const int Batch = 200;

    public static readonly TimeSpan OrphanAge = TimeSpan.FromDays(1), TempAge = TimeSpan.FromHours(6), LinkAge = TimeSpan.FromDays(30);

    /// <summary>One round: (bytes of deleted files removed, orphans removed, temporary files removed).</summary>
    public async Task<(int Purged, int Orphans, int Temps)> RunOnceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var purged = 0;
        while (true)
        {
            var ids = await FileStore.PurgeCandidatesAsync(db, now - FileRules.PurgeAfter, Batch, ct);
            if (ids.Count == 0) break;
            var gone = new List<Guid>();
            foreach (var id in ids)
            {
                try
                {
                    disk.Delete(id);
                    gone.Add(id);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning(e, "The bytes of a deleted file could not be removed; the next round tries again."); }
            }
            if (gone.Count == 0) break;
            await FileStore.RemoveRowsAsync(db, [.. gone], ct);
            foreach (var id in gone) await TellAsync(id, ct);
            purged += gone.Count;
            if (ids.Count < Batch) break;
        }

        var orphans = 0;
        var old = now.UtcDateTime - OrphanAge;
        foreach (var chunk in disk.Stored(old).Chunk(Batch))
        {
            var known = await FileStore.KnownAsync(db, [.. chunk.Select(c => c.Id)], ct);
            foreach (var (id, _) in chunk.Where(c => !known.Contains(c.Id)))
                if (disk.Delete(id)) { orphans++; await TellAsync(id, ct); }
        }

        var temps = 0;
        foreach (var path in disk.LeftTemps(now.UtcDateTime - TempAge).ToList()) { FileDisk.DeleteTemp(path); temps++; }
        await FileStore.PurgeLinksAsync(db, now - LinkAge, ct);
        return (purged, orphans, temps);
    }

    private async Task TellAsync(Guid id, CancellationToken ct)
    {
        foreach (var observer in observers)
        {
            try { await observer.RemovedAsync(id, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "A file observer failed for a removed file."); }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "The upkeep of the files failed; it is tried again in an hour."); errors?.Worker(nameof(FilePurgeWorker), e); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
