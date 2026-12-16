using DockerApp.Databases;
using Npgsql;

namespace DockerApp;

/// <summary>
/// The connection to the shared PostgreSQL server, as the installer (DESIGN 5.2): a connection string of the installer user, from <c>DOCKER_SHARED_DB</c> (for a start with <c>dotnet run</c>) or else from the one line of the file
/// <c>shared-db.conf</c> in the data folder (the Compose file may hold no variable, OPS-02; the catalog is found the same way). Without it the app has no shared server and the database page says so;
/// nothing else of the app depends on it. The first user of the server is never used here. A small pool: this app makes a database now and then and looks at the list every half minute.
/// </summary>
public sealed class SharedDb(IConfiguration configuration) : IDisposable
{
    private NpgsqlDataSource? _source;
    private string? _built;
    private readonly object _lock = new();

    public string FilePath => Path.Combine(configuration["BASE_DATA"] is { Length: > 0 } d ? d : "data", "shared-db.conf");

    /// <summary>How long a replaced data source lives on, for the users that still hold one of its connections.</summary>
    public TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The connection string, or null when there is none; <paramref name="unreadable"/> when the file is there but cannot be read. The file is small and read at each look, so a string put there takes effect without a restart.</summary>
    private string? ConnectionString(out bool unreadable)
    {
        unreadable = false;
        if (configuration["DOCKER_SHARED_DB"] is { } env && !string.IsNullOrWhiteSpace(env)) return env;
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists) return null;
            if (info.Length > 4096) { unreadable = true; return null; }
            return File.ReadAllText(FilePath).Trim() is { Length: > 0 } text ? text : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unreadable = true; return null; }
    }

    /// <summary>The host and port of the shared server as the installer reaches them (an app's settings name the same server); null when there is none. Never the user or the password.</summary>
    public (string Host, int Port)? Server()
    {
        if (ConnectionString(out _) is not { } text) return null;
        try { var b = new NpgsqlConnectionStringBuilder(text) { GssEncryptionMode = GssEncryptionMode.Disable }; return b.Host is { Length: > 0 } h ? (h.Split(',')[0], b.Port) : null; }
        catch (Exception e) when (e is ArgumentException or FormatException) { return null; }
    }

    /// <summary>There is a setting (readable or not).</summary>
    public bool Configured => ConnectionString(out var bad) is not null || bad;

    /// <summary>The setting is there but cannot be read (a file that is too big or unreadable, or a string the driver does not understand). The string is never named in a message.</summary>
    public bool Unreadable
    {
        get
        {
            if (ConnectionString(out var bad) is null) return bad;
            return Source is null;
        }
    }

    /// <summary>The data source for the current setting: made again when the string has changed (the old one is closed after a grace time), null when there is none or it cannot be read.</summary>
    public NpgsqlDataSource? Source
    {
        get
        {
            if (ConnectionString(out _) is not { } connection) return null;
            lock (_lock)
            {
                if (_source is not null && _built == connection) return _source;
                NpgsqlDataSource made;
                try { made = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(connection) { MaxPoolSize = 4, Timeout = 5, CommandTimeout = 20, ApplicationName = "docker-app", GssEncryptionMode = GssEncryptionMode.Disable }.ConnectionString); }
                catch (Exception) { Retire(); return null; }    // whatever the driver says about the string, it is never repeated
                Retire();
                _source = made; _built = connection;
                return made;
            }
        }
    }

    /// <summary>Lets go of the current data source: its idle connections close when it is disposed, the ones in use are closed when their user gives them back; the wait keeps a running statement alive.</summary>
    private void Retire()
    {
        var old = _source; _source = null; _built = null;
        if (old is null) return;
        _ = Task.Delay(Grace).ContinueWith(_ => old.Dispose(), TaskScheduler.Default);
    }

    public void Dispose() { lock (_lock) { _source?.Dispose(); _source = null; } }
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
            if (shared.Source is not { } source)
            {
                _current = shared.Unreadable ? new DatabasesView("setting", time.GetUtcNow(), true, null, []) : new DatabasesView(null, time.GetUtcNow(), false, null, []);
                return;
            }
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
