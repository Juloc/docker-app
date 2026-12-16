using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// Reads the sessions of the base from a SECOND PROCESS of the same app (a worker, a second service container, a tool of the app) that has no
/// <c>SessionStore</c> of its own and must never disturb the first process's sessions. It answers the one question "whose session is this cookie value?" and nothing else:
/// <list type="bullet">
/// <item>it never rotates: no new cookie value is made, so the web process stays the only one that renews cookies (a second process that rotated would give the browser a value the web process then
/// takes for the previous one, and a race of two rotations would sign a person out);</item>
/// <item>it writes one thing: <c>last_seen</c>, the way <see cref="SessionStore.ResolveAsync"/> does (at most once every <see cref="SessionStore.TouchMinutes"/> minutes), so a person who only uses this process is not signed out as idle; the read itself runs in a read-only transaction and nothing else of the row is ever changed (no hash, no previous hash, no rotation time);</item>
/// <item>it accepts what the web process accepts: the current cookie value, and the previous one within the grace time after a rotation (<see cref="SessionStore.GraceMinutes"/>), and it refuses a session that ran out
/// (idle <see cref="SessionStore.IdleDays"/>, at most <see cref="SessionStore.MaxDays"/>), of a person who is blocked, or whose sign-in is not finished: the same condition as <see cref="SessionStore.ResolveAsync"/>.</item>
/// </list>
/// What the second process needs to be the same app: the same database and schema (<c>Database.Create(connection, passwordFile, schema)</c> with the values of the web process, the <c>Schema</c> of its
/// <c>BaseAppOptions</c> included), and the same cookie name (<c>Cookies.SessionName(new AppId(options.Id), https)</c>, with the prefix <c>__Host-</c> over https), taken from the request the process receives.
/// </summary>
public sealed class SessionReader(NpgsqlDataSource db)
{
    /// <summary>
    /// The person behind the session cookie of a request, by the rule of <see cref="Base.Service.Cookies.ReadSession"/>: the normal cookie first, the framed one (decision 759) only without a normal one and for the own origin or a frame navigation. Null when there is none.
    /// </summary>
    public Task<SessionIdentity?> ResolveAsync(Microsoft.AspNetCore.Http.HttpRequest request, Base.Service.AppId app, CancellationToken ct = default) =>
        Base.Service.Cookies.ReadSession(app, request).Value is { } token ? ResolveAsync(token, ct) : Task.FromResult<SessionIdentity?>(null);

    /// <summary>
    /// The person behind the cookie value, or null when it is unknown, ran out, is blocked, is too long to be one, or is only the hash (the stored value opens nothing). The result has no <c>NewToken</c> ever.
    /// </summary>
    public async Task<SessionIdentity?> ResolveAsync(string token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = SessionTokens.Hash(token);
        SessionIdentity who;
        await using (var conn = await db.OpenConnectionAsync(ct))
        await using (var tx = await conn.BeginTransactionAsync(ct))
        {
        await conn.ExecAsync(tx, "set transaction read only", ct);
        await using var cmd = conn.Cmd(tx,
            $"select s.hash, s.user_id, u.name, u.roles, s.id, s.hub_sid from sessions s join users u on u.id = s.user_id where (s.hash = $1 or (s.prev_hash = $1 and s.prev_until > now())) and {SessionStore.Valid} limit 1", hash);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        who = new SessionIdentity(r.GetGuid(1), r.GetString(2), r.GetFieldValue<string[]>(3), r.GetString(0), null, r.GetGuid(4), r.IsDBNull(5) ? null : r.GetString(5));
        }
        // the one write: keep last_seen fresh, as the store does and with its throttle, so a person who only uses pages of this process is not idle-expired
        await db.ExecAsync($"update sessions set last_seen = now() where id = $1 and last_seen < now() - interval '{SessionStore.TouchMinutes} minutes'", ct, who.Id);
        return who;
    }
}
