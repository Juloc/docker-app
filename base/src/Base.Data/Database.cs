using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Data;

/// <summary>Opens the one PostgreSQL database of an app and brings its schema up to date at start.</summary>
public static partial class Database
{
    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}\\z")]
    private static partial Regex SchemaName();

    /// <summary>
    /// The data source of the app. The password may stand in the connection string or, as in the Compose file of every app, in a file that
    /// only the server can read (<paramref name="passwordFile"/>): so the Compose file holds no secret and needs no variables (OPS-02).
    /// </summary>
    public static NpgsqlDataSource Create(string connectionString, string? passwordFile = null, string? schema = null) => Builder(connectionString, passwordFile, schema).Build();

    /// <summary>
    /// Checks the name of an own schema (<c>BaseAppOptions.Schema</c>): a plain lower-case identifier (letter or underscore, then letters, digits and underscores, at most 63 characters),
    /// not <c>public</c> (the schema the app's own tables are in), not <c>information_schema</c> and not one starting with <c>pg_</c> (PostgreSQL keeps these for itself).
    /// The name is the only text that reaches SQL, and only after this check. Returns the name; a wrong one is <see cref="InvalidOperationException"/>, so the start stops.
    /// </summary>
    public static string CheckSchema(string schema)
    {
        if (!SchemaName().IsMatch(schema))
            throw new InvalidOperationException($"The schema '{schema}' is not a plain identifier: lower-case letters, digits and underscore, not starting with a digit, at most 63 characters (BaseAppOptions.Schema).");
        if (schema is "public" or "information_schema" || schema.StartsWith("pg_", StringComparison.Ordinal))
            throw new InvalidOperationException($"The schema '{schema}' cannot be used for the tables of the base: 'public' holds the app's own tables, the names 'information_schema' and 'pg_*' belong to PostgreSQL (BaseAppOptions.Schema).");
        return schema;
    }

    /// <summary>
    /// Checks the own schema against the connection string, before anything connects: the name must be valid (<see cref="CheckSchema"/>) and the connection string
    /// may not name another Search Path (the schema is the Search Path of every connection the base opens; two answers would leave the tables in a place nobody chose).
    /// The same Search Path as the schema passes. Null schema: nothing to check.
    /// </summary>
    public static void Check(string connectionString, string? schema)
    {
        if (schema is null) return;
        CheckSchema(schema);
        var named = new NpgsqlConnectionStringBuilder(connectionString).SearchPath;
        if (!string.IsNullOrWhiteSpace(named) && !string.Equals(named.Trim(), schema, StringComparison.Ordinal))
            throw new InvalidOperationException($"The connection string names the Search Path '{named}', but BaseAppOptions.Schema is '{schema}': the base sets the Search Path itself, so leave it out of the connection string (or make it the same).");
    }

    private static NpgsqlDataSourceBuilder Builder(string connectionString, string? passwordFile, string? schema)
    {
        Check(connectionString, schema);
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        if (schema is not null) builder.ConnectionStringBuilder.SearchPath = schema;      // every connection of the base lives in the one schema; tables of the app's own in public are not seen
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
    /// <param name="poolSize">The most connections EACH of the two pools opens (<c>BaseAppOptions.PoolSize</c>); null leaves the driver's default (100). A <c>Maximum Pool Size</c> in the connection string wins.</param>
    public static DataSources CreatePair(string connectionString, string? passwordFile = null, string? schema = null, int? poolSize = null)
    {
        var writer = Builder(connectionString, passwordFile, schema);
        var read = Builder(connectionString, passwordFile, schema);
        if (poolSize is { } most && !new NpgsqlConnectionStringBuilder(connectionString).ShouldSerialize("Maximum Pool Size"))
            writer.ConnectionStringBuilder.MaxPoolSize = read.ConnectionStringBuilder.MaxPoolSize = most;
        var write = writer.Build();
        var c = read.ConnectionStringBuilder;
        // what the connection string asks of the server (an app's "Options=-c jit=off") stays; the last word on writing is the base's
        c.Options = (c.Options + " -c default_transaction_read_only=on").TrimStart();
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
