using DockerApp.Databases;
using Npgsql;

namespace DockerApp;

/// <summary>
/// The connection to the shared PostgreSQL server, as the installer (DESIGN 5.2): <c>DOCKER_SHARED_DB</c>, a connection string of the installer user. Without it the app has no shared server and the database page says so;
/// nothing else of the app depends on it. The first user of the server is never used here. A small pool: this app makes a database now and then and looks at the list every half minute.
/// </summary>
public sealed class SharedDb(IConfiguration configuration) : IDisposable
{
    private NpgsqlDataSource? _source;
    private readonly object _lock = new();

    public bool Configured => !string.IsNullOrWhiteSpace(configuration["DOCKER_SHARED_DB"]);

    public NpgsqlDataSource? Source
    {
        get
        {
            if (!Configured) return null;
            lock (_lock)
                return _source ??= NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(configuration["DOCKER_SHARED_DB"]) { MaxPoolSize = 4, Timeout = 5, CommandTimeout = 20, ApplicationName = "docker-app" }.ConnectionString);
        }
    }

    public void Dispose() => _source?.Dispose();
}

/// <summary>The last look at the shared server's app databases, kept fresh by <see cref="DatabaseWatcher"/> and after every change, so a page never waits for the server.</summary>
public sealed class DatabaseSnapshot(SharedDb shared, TimeProvider time)
{
    private volatile DatabasesView _current = DatabasesView.NotRead;
    private readonly SemaphoreSlim _one = new(1, 1);

    public DatabasesView Current => _current;

    public async Task RefreshAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            if (shared.Source is not { } source) { _current = new DatabasesView(null, time.GetUtcNow(), false, null, []); return; }
            try
            {
                var (server, rows) = await DatabaseAdmin.ListAsync(source, ct);
                _current = new DatabasesView(null, time.GetUtcNow(), true, server, rows);
            }
            catch (PostgresException) { _current = _current with { Error = "refused", Configured = true }; }
            catch (Exception e) when (e is NpgsqlException or TimeoutException or IOException or InvalidOperationException) { _current = _current with { Error = "unreachable", Configured = true }; }
        }
        finally { _one.Release(); }
    }
}
