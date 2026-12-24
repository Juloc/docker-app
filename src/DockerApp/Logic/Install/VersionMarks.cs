using Base.Data;
using Base.Web.Settings;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Install;

/// <summary>The two switches of the release rule (decision 255), both off until a person turns them on. The second works only while the first is on.</summary>
public sealed record VersionSwitches(bool NeedRelease = false, bool AiRelease = false)
{
    public const string NeedReleaseKey = "versions.need_release", AiReleaseKey = "versions.ai_release";

    public static VersionSwitches Read(IReadOnlyDictionary<string, string> stored)
    {
        var need = stored.GetValueOrDefault(NeedReleaseKey) == "true";
        return new VersionSwitches(need, need && stored.GetValueOrDefault(AiReleaseKey) == "true");
    }
}

/// <summary>One mark as it is stored, with why and who.</summary>
public sealed record VersionMark(string App, string Version, string Mark, string Reason, string Who, string? Access, DateTimeOffset At);

/// <summary>
/// The marks of the versions of the catalog's apps (table <c>app_version_marks</c>, decision 253) and the switch of the release rule, kept in memory so that reading the catalog asks no database: loaded at the first look and again after every change (one app,
/// one process). Whether a tool may release asks the database each time (<see cref="SwitchesAsync"/>).
/// </summary>
public sealed class VersionMarks(NpgsqlDataSource db, SettingsStore settings, ILogger<VersionMarks> log)
{
    private sealed record State(IReadOnlyDictionary<string, string> Marks, bool NeedRelease);

    private State? _current;

    public static string Key(string app, string version) => app + "@" + version;

    public IReadOnlyDictionary<string, string> Current => (_current ??= Load()).Marks;

    public bool NeedRelease => (_current ??= Load()).NeedRelease;

    /// <summary>The switches as they are stored now.</summary>
    public async Task<VersionSwitches> SwitchesAsync(CancellationToken ct) => VersionSwitches.Read(await settings.GetInstanceAsync(ct));

    /// <summary>Marks these versions, in the transaction of the caller; <see cref="Reload"/> after the commit.</summary>
    public async ValueTask SetAsync(SqlTx tx, string app, IEnumerable<string> versions, string mark, string reason, Actor actor, CancellationToken ct)
    {
        foreach (var version in versions)
            await tx.ExecAsync("insert into app_version_marks (app, version, mark, reason, who_kind, who_id, access, chat) values ($1, $2, $3, $4, $5, $6, $7, $7) on conflict (app, version) do update set mark = excluded.mark, reason = excluded.reason, who_kind = excluded.who_kind, who_id = excluded.who_id, access = excluded.access, chat = excluded.chat, at = now()",
                ct, app, version, mark, reason, actor.Kind, actor.Id, (object?)actor.Chat ?? DBNull.Value);
    }

    public async Task<IReadOnlyList<VersionMark>> RowsAsync(CancellationToken ct) =>
        await db.QueryAsync("select app, version, mark, reason, who_id, access, at from app_version_marks order by app, version",
            r => new VersionMark(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetFieldValue<DateTimeOffset>(6)), ct);

    public void Reload() => _current = Load();

    private State Load()
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var need = false;
        try
        {
            using var connection = db.OpenConnection();
            using var command = new NpgsqlCommand("select app || '@' || version, mark from app_version_marks union all select '', value::text from instance_settings where key = '" + VersionSwitches.NeedReleaseKey + "'", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read()) if (reader.GetString(0).Length == 0) need = reader.GetString(1) == "true"; else found[reader.GetString(0)] = reader.GetString(1);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogError(e, "The marks of the versions cannot be read"); throw; }
        return new State(found, need);
    }
}
