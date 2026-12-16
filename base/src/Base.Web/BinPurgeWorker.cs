using Base.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Web;

/// <summary>The housekeeping of the bins (decision 484): once an hour it removes the rows older than <see cref="Bin.Keep"/> from the tables an app named with <see cref="BinPurgeExtensions.AddBinPurge"/>. <see cref="RunOnceAsync"/> is public so a test runs one round; a fault is logged and the next round tries again, also a timeout (a <see cref="TaskCanceledException"/> while the server is not stopping).</summary>
/// <param name="every">The time between two rounds (an hour; a test shortens it).</param>
public sealed class BinPurgeWorker(NpgsqlDataSource db, TimeProvider clock, BinTables tables, ILogger<BinPurgeWorker> log, TimeSpan? every = null, ErrorBuffer? errors = null) : BackgroundService
{
    /// <summary>One round: how many rows were removed.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var removed = 0;
        foreach (var table in tables.Names) removed += await Bin.PurgeAsync(db, table, clock.GetUtcNow(), ct);
        return removed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(every ?? TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "The housekeeping of the bin failed; it is tried again in an hour."); errors?.Worker(nameof(BinPurgeWorker), e); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}

/// <summary>The tables whose bins the worker empties.</summary>
public sealed record BinTables(string[] Names);

public static class BinPurgeExtensions
{
    /// <summary>The app's tables that have a bin (<see cref="Bin"/>): the housekeeping removes what is older than 30 days from them.</summary>
    public static IServiceCollection AddBinPurge(this IServiceCollection services, params string[] tables)
    {
        services.AddSingleton(new BinTables(tables));
        services.AddHostedService<BinPurgeWorker>();
        return services;
    }
}
