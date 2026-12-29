using Base.Data;
using Npgsql;

namespace Base.Web.Settings;

/// <summary>Settings as one JSON value per key, per person and for the installation. The server checks a value before it gets here (<see cref="SettingRules"/>).</summary>
public sealed class SettingsStore(NpgsqlDataSource db)
{
    /// <summary>Writes several settings of one person in one statement (the page of 1.0 saves its form in one transaction, <see cref="SaveSettings"/>); the keys and values are arrays of the same length.</summary>
    internal const string UpsertManySql =
        "insert into user_settings (user_id, key, value) select $1, t.k, t.v::text::jsonb from unnest($2::text[], $3::text[]) as t(k, v) on conflict (user_id, key) do update set value = excluded.value, updated_at = now()";

    /// <summary>Takes several settings back to their defaults.</summary>
    internal const string DeleteManySql = "delete from user_settings where user_id = $1 and key = any($2)";

    /// <summary>The statements that read the settings, one text each for both ways to ask them (the 0.x store on its own connection, the 1.0 services on the request's read connection).</summary>
    internal const string PersonSql = "select key, value::text from person_settings where user_id = $1", InstanceSql = "select key, value::text from instance_settings";

    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(Guid userId, CancellationToken ct = default) =>
        (await db.QueryAsync(PersonSql, r => (r.GetString(0), r.GetString(1)), ct, userId)).ToDictionary(x => x.Item1, x => x.Item2);

    public Task SetAsync(Guid userId, string key, string json, CancellationToken ct = default) =>
        db.ExecAsync("insert into user_settings (user_id, key, value) values ($1, $2, $3::text::jsonb) on conflict (user_id, key) do update set value = excluded.value, updated_at = now()", ct, userId, key, json);

    public async Task<bool> DeleteAsync(Guid userId, string key, CancellationToken ct = default) =>
        await db.ExecAsync("delete from user_settings where user_id = $1 and key = $2", ct, userId, key) == 1;

    public async Task<IReadOnlyDictionary<string, string>> GetInstanceAsync(CancellationToken ct = default) =>
        (await db.QueryAsync(InstanceSql, r => (r.GetString(0), r.GetString(1)), ct)).ToDictionary(x => x.Item1, x => x.Item2);

    /// <summary>The app's link to the hub is taken away: what the hub set for people goes with it (decision 1138).</summary>
    public Task ClearHubLayerAsync(CancellationToken ct = default) => db.ExecAsync("delete from hub_settings", ct);

    /// <summary>The same two writes inside the transaction of a service that must change several settings together (a connect that replaces a key and every copy of it, decision 369).</summary>
    internal static ValueTask<int> SetInstanceAsync(SqlTx tx, string key, string json, CancellationToken ct) =>
        tx.ExecAsync("insert into instance_settings (key, value) values ($1, $2::text::jsonb) on conflict (key) do update set value = excluded.value, updated_at = now()", ct, key, json);

    internal static ValueTask<int> DeleteInstanceAsync(SqlTx tx, string key, CancellationToken ct) => tx.ExecAsync("delete from instance_settings where key = $1", ct, key);

    public Task SetInstanceAsync(string key, string json, CancellationToken ct = default) =>
        db.ExecAsync("insert into instance_settings (key, value) values ($1, $2::text::jsonb) on conflict (key) do update set value = excluded.value, updated_at = now()", ct, key, json);

    public async Task<bool> DeleteInstanceAsync(string key, CancellationToken ct = default) =>
        await db.ExecAsync("delete from instance_settings where key = $1", ct, key) == 1;
}
