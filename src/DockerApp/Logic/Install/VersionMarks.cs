using Base.Data;
using DockerApp.Actions;
using Npgsql;

namespace DockerApp.Install;

/// <summary>
/// The marks of the versions of the catalog's apps (table <c>app_version_marks</c>, decision 253), kept in memory so that reading the catalog asks no database: loaded at the first look and again after every change (one app, one process).
/// </summary>
public sealed class VersionMarks(NpgsqlDataSource db, ILogger<VersionMarks> log)
{
    private IReadOnlyDictionary<string, string>? _current;

    public static string Key(string app, string version) => app + "@" + version;

    public IReadOnlyDictionary<string, string> Current => _current ??= Load();

    /// <summary>Marks these versions, in the transaction of the caller; <see cref="Reload"/> after the commit.</summary>
    public async ValueTask SetAsync(SqlTx tx, string app, IEnumerable<string> versions, string mark, Actor actor, CancellationToken ct)
    {
        foreach (var version in versions)
            await tx.ExecAsync("insert into app_version_marks (app, version, mark, who_kind, who_id, chat) values ($1, $2, $3, $4, $5, $6) on conflict (app, version) do update set mark = excluded.mark, who_kind = excluded.who_kind, who_id = excluded.who_id, chat = excluded.chat, at = now()",
                ct, app, version, mark, actor.Kind, actor.Id, (object?)actor.Chat ?? DBNull.Value);
    }

    public void Reload() => _current = Load();

    private Dictionary<string, string> Load()
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var connection = db.OpenConnection();
            using var command = new NpgsqlCommand("select app, version, mark from app_version_marks", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read()) found[Key(reader.GetString(0), reader.GetString(1))] = reader.GetString(2);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogError(e, "The marks of the versions cannot be read"); throw; }
        return found;
    }
}
