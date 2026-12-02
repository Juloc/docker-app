using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Data;

/// <summary>Opens the one PostgreSQL database of an app and brings its schema up to date at start.</summary>
public static class Database
{
    /// <summary>
    /// The data source of the app. The password may stand in the connection string or, as in the Compose file of every app, in a file that
    /// only the server can read (<paramref name="passwordFile"/>): so the Compose file holds no secret and needs no variables (OPS-02).
    /// </summary>
    public static NpgsqlDataSource Create(string connectionString, string? passwordFile = null) => Builder(connectionString, passwordFile).Build();

    private static NpgsqlDataSourceBuilder Builder(string connectionString, string? passwordFile)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        // Kerberos is not used; on slim images the library is missing and Npgsql would complain in the log
        builder.ConnectionStringBuilder.GssEncryptionMode = GssEncryptionMode.Disable;
        RequestDb.Install(builder);        // every statement of a request is counted, whoever opened the connection (PERF-02)
        if (!string.IsNullOrWhiteSpace(passwordFile))
        {
            if (!File.Exists(passwordFile)) throw new InvalidOperationException($"The database password file '{passwordFile}' does not exist.");
            builder.ConnectionStringBuilder.Password = File.ReadAllText(passwordFile).Trim();
        }
        return builder;
    }

    /// <summary>
    /// The write source (as <see cref="Create"/>) and a read source for the pages (1.0). The read source differs in three ways:
    /// the server refuses every write on its sessions (<c>default_transaction_read_only</c> is a start option of the connection, so it costs no
    /// command of its own); the connection is not reset when it returns to the pool, which saves the server the <c>DISCARD ALL</c> (the driver would send it with the next
    /// command, so it is not a trip of its own either way; nothing sets session state on this source, so there is nothing to undo); and statements used twice are prepared by the driver, per connection.
    /// </summary>
    public static DataSources CreatePair(string connectionString, string? passwordFile = null)
    {
        var write = Builder(connectionString, passwordFile).Build();
        var read = Builder(connectionString, passwordFile);
        var c = read.ConnectionStringBuilder;
        c.Options = "-c default_transaction_read_only=on";
        c.NoResetOnClose = true;
        c.MaxAutoPrepare = 32;
        c.AutoPrepareMinUsages = 2;
        return new DataSources(write, read.Build());
    }

    /// <summary>Applies the migrations. PostgreSQL is sometimes not ready when both containers start together: waits up to a minute for it.</summary>
    public static async Task<IReadOnlyList<string>> MigrateWithRetryAsync(Migrator migrator, ILogger log, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var applied = await migrator.RunAsync(ct);
                log.LogInformation("Database ready, {Count} migration(s) applied.", applied.Count);
                return applied;
            }
            catch (Exception e) when (attempt < 30 && e is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
            {
                log.LogWarning("Database not reachable yet (attempt {Attempt}): {Message}", attempt, e.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }
}

/// <summary>The two data sources of an app on 1.0: one to write with, one for reads that cannot write (see <see cref="Database.CreatePair"/>).</summary>
public sealed class DataSources(NpgsqlDataSource write, NpgsqlDataSource read) : IAsyncDisposable
{
    public NpgsqlDataSource Write { get; } = write;
    public NpgsqlDataSource Read { get; } = read;

    public async ValueTask DisposeAsync()
    {
        await Write.DisposeAsync();
        await Read.DisposeAsync();
    }
}
