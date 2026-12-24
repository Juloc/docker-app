using Base.Data;
using Npgsql;

namespace DockerApp.Demo;

/// <summary>The invented rows of the demonstration (history, schedules, backups: <c>scripts/walkthrough-seed.sql</c>), run once as soon as the first account exists. Registered only with <see cref="DemoMachine.Switch"/> on.</summary>
public sealed class DemoSeed(NpgsqlDataSource db, ILogger<DemoSeed> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!File.Exists(DemoMachine.Seed)) return;
        try
        {
            while (await db.ScalarAsync<long>("select count(*) from users", stoppingToken) == 0) await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            await using var command = db.CreateCommand(await File.ReadAllTextAsync(DemoMachine.Seed, stoppingToken));
            await command.ExecuteNonQueryAsync(stoppingToken);
        }
        catch (OperationCanceledException) { }
        catch (NpgsqlException e) { log.LogWarning("The invented rows were not written: {Reason}", e.SqlState); }       // after a restart they are there already
    }
}
