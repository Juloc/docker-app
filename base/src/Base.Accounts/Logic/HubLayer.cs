using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// What the hub sent for a person who came through it (decision 1138): language, light or dark, colour, density and time zone, kept apart from the person's own settings (<c>hub_settings</c>) and counting under them
/// (the view <c>person_settings</c>). The values are checked before they come here (the web module's rules); this only writes them, keyed by the connected hub's address and the person's <c>sub</c>.
/// </summary>
public static class HubLayer
{
    /// <summary>The only keys the hub may set.</summary>
    public static readonly string[] Keys = ["lang", "scheme", "accent", "density", "zone"];

    /// <summary>The whole layer of a person, anew: what is not in <paramref name="values"/> (key to stored JSON) is cleared. Nothing is written while the app is connected to no hub.</summary>
    public static async Task ReplaceAsync(NpgsqlDataSource db, Guid userId, string sub, IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
    {
        var keys = values.Keys.Where(Keys.Contains).ToArray();
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        // two writers of one person (a sign-in and an event at the same moment) go one after the other
        await conn.ExecAsync(tx, "select pg_advisory_xact_lock(hashtextextended('hub_settings:' || $1, 0))", ct, sub);
        await conn.ExecAsync(tx, $"delete from hub_settings where user_id = $1 or (sub = $2 and issuer = {UserStore.CurrentHubSql})", ct, userId, sub);
        await conn.ExecAsync(tx,
            $"insert into hub_settings (issuer, sub, user_id, key, value) select {UserStore.CurrentHubSql}, $2, $1, t.k, t.v::jsonb from unnest($3::text[], $4::text[]) as t(k, v) where {UserStore.CurrentHubSql} is not null",
            ct, userId, sub, keys, keys.Select(k => values[k]).ToArray());
        await tx.CommitAsync(ct);
    }
}
