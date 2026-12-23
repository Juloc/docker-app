using DockerApp.Stacks;
using Npgsql;
using Base.Data;

namespace DockerApp;

/// <summary>
/// The store fills itself (decisions 186, 215): 45 s after the start when the catalog file is missing or older than an hour, then every hour a QUICK run (only the versions newer than the catalog's), and once a day at a quiet hour of the local clock the
/// FULL run (every tag, and that a known version never changed), through <see cref="CatalogPublisher"/> as the Install page's buttons do (new versions only, a version is never lost, the first install block of a version stays, a copy of the old file is kept).
/// A run that finds nothing writes nothing and leaves no history line. A failure logs one line and leaves the file; the next hour tries again. <c>DOCKER_CATALOG_AUTO=off</c> switches it off.
/// </summary>
public class CatalogWatcher(CatalogPublisher publisher, CatalogFile file, HistoryLog history, NpgsqlDataSource db, IConfiguration configuration, TimeProvider time, ILogger<CatalogWatcher> log) : BackgroundService
{
    public static readonly TimeSpan Stale = TimeSpan.FromHours(1);
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);
    public static readonly TimeSpan First = TimeSpan.FromSeconds(45);
    /// <summary>The quiet hour of the local day for the daily run.</summary>
    public static readonly TimeSpan QuietAt = new(4, 30, 0);

    private bool Off => string.Equals(configuration["DOCKER_CATALOG_AUTO"], "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>The next quiet hour after <paramref name="now"/> on the clock of <paramref name="zone"/>.</summary>
    public static DateTimeOffset NextQuiet(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var day = local.Date + QuietAt;
        if (day <= local.DateTime) day = day.AddDays(1);
        return new DateTimeOffset(day, zone.GetUtcOffset(day));
    }

    /// <summary>How long to wait for the next run and whether it is the full one: the hour, or the quiet hour of the day when that comes first. A quiet hour that is less than a minute away counts as already run.</summary>
    public static (TimeSpan Wait, bool Full) Next(DateTimeOffset now, TimeZoneInfo zone)
    {
        var quiet = NextQuiet(now + TimeSpan.FromMinutes(1), zone);
        return quiet - now <= Every ? (quiet - now, true) : (Every, false);
    }

    /// <summary>The start's look: the catalog is published (quickly) when its file is missing or older than an hour. Returns what was done: <c>published</c>, <c>unchanged</c>, <c>fresh</c> or <c>failed</c>.</summary>
    public async Task<string> AtStartAsync(CancellationToken ct)
    {
        var path = file.Path;
        var fresh = File.Exists(path) && time.GetUtcNow() - new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) < Stale;
        return fresh ? "fresh" : await PublishAsync(ct);
    }

    /// <summary>One publish (never the dry run). A failure is one log line; the file stays as it was.</summary>
    public async Task<string> PublishAsync(CancellationToken ct, bool full = false)
    {
        try
        {
            var result = await publisher.RunAsync(false, ct, full);
            if (!result.Ok) { log.LogWarning("The catalog was not published by itself: {Code}", result.Error!.Code); return "failed"; }
            if (result.Value.Unchanged) return "unchanged";
            await NoteAsync(result.Value.Added.Count, ct);
            log.LogInformation("The catalog was published by itself: {Count} new versions", result.Value.Added.Count);
            return "published";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("The catalog was not published by itself: {Reason}", e.GetType().Name);
            return "failed";
        }
    }

    /// <summary>The history line of an automatic publish (the same action as the button's).</summary>
    protected virtual async ValueTask NoteAsync(int added, CancellationToken ct)
    {
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            await history.AddAsync(tx, new HistoryEntry("docker", "catalog", null, "catalog.publish", null, added.ToString(System.Globalization.CultureInfo.InvariantCulture), "ok"), ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogWarning("The history line of the catalog publish was not written: {Reason}", e.GetType().Name); }
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (Off) return;
        try
        {
            await Task.Delay(First, time, stopping);
            await AtStartAsync(stopping);
            while (!stopping.IsCancellationRequested)
            {
                var (wait, full) = Next(time.GetUtcNow(), time.LocalTimeZone);
                await Task.Delay(wait, time, stopping);
                await PublishAsync(stopping, full);
            }
        }
        catch (OperationCanceledException) { }
    }
}
