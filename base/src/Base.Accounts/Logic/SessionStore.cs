using System.Security.Cryptography;
using System.Text;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

public static class SessionTokens
{
    /// <summary>256 bit from the system's random generator, URL-safe.</summary>
    public static string New() => Ids.Token(32);

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>
/// Sessions in PostgreSQL (AUTH-03, AUTH-04). The cookie holds 256 random bits; stored is only their SHA-256 value, so the table cannot be used to sign in.
/// Nothing lives in memory and nothing depends on a key made at start: an update or a restart signs nobody out.
/// Idle 30 days, at most 180 days. Every 12 hours the session gets a new cookie; the old one stays valid for 10 minutes,
/// so requests already on their way and a lost answer do not sign anybody out.
/// The renewal happens only on a top-level page load (decision 750): every other request (a stream, a door, a frame, a fetch, a post) reads the session with <c>rotate: false</c>, because the new cookie rides on the answer, and
/// an answer that is not the page itself may never reach the browser (a stream that reconnects, a frame torn down, a phone that falls asleep). Such a request still moves <c>last_seen</c>, so the idle time goes on.
/// </summary>
public sealed class SessionStore(NpgsqlDataSource db)
{
    public const int IdleDays = 30;
    public const int MaxDays = 180;
    public const int RotateHours = 12;
    public const int GraceMinutes = 10;

    /// <summary><c>last_seen</c> is written at most this often.</summary>
    public const int TouchMinutes = 10;

    /// <summary>A session that has not run out, of a person who may sign in (aliases <c>s</c> and <c>u</c>): the list of devices and the sessions kept aside (decision 1156) use it; everything that answers a request uses <see cref="Valid"/>.</summary>
    internal static readonly string Alive = $"s.created_at > now() - interval '{MaxDays} days' and s.last_seen > now() - interval '{IdleDays} days' and u.state = 'active' and u.hub_ended_at is null and (u.totp_confirmed or u.outside or u.hub_linked)";

    /// <summary>The one condition of a valid session (aliases <c>s</c> for the session and <c>u</c> for the person); the page pipeline's statements reuse this text. A session kept aside on a browser (<c>parked</c>) is not valid.</summary>
    internal static readonly string Valid = Alive + " and s.parked is null";

    /// <param name="confirmedAt">when the person last proved who they are (AUTH-15): the time of a sign-in with password and code, or the hub's <c>auth_time</c></param>
    /// <param name="strength">how the session began: <see cref="PasskeyRules.Password"/> (also the hub, a recovery code, the setup) or <see cref="PasskeyRules.Passkey"/> (AUTH-17)</param>
    /// <param name="framed">the session was made by a hand-over for an app in a cross-site frame of a desk (decision 759): its cookie is the framed one, and the person's devices say so</param>
    public async Task<string> CreateAsync(Guid userId, string? ip, string? userAgent, CancellationToken ct = default, string? hubSid = null, string? hubHint = null, DateTimeOffset? confirmedAt = null, string strength = PasskeyRules.Password, bool framed = false, string? oidcSid = null, string? oidcHint = null)
    {
        var token = SessionTokens.New();
        await db.ExecAsync("insert into sessions (id, hash, user_id, created_at, last_seen, rotated_at, user_agent, ip, hub_sid, hub_hint, confirmed_at, form_token, strength, framed, oidc_sid, oidc_hint) values ($1, $2, $3, now(), now(), now(), $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)", ct,
            Ids.New(), SessionTokens.Hash(token), userId, userAgent is { Length: > 200 } ? userAgent[..200] : userAgent, ip, hubSid, hubHint, confirmedAt, Ids.Token(32), strength, framed, oidcSid, oidcHint);
        return token;
    }

    /// <summary>
    /// The session of a sign-in through the hub, made only while the person still is that person of the hub: active, still with this <c>sub</c>, and, for a joined account, at the hub it was joined at (<see cref="UserStore.AtThisHubSql"/>). The row of the person is
    /// locked for it, so a disconnect or a block at the same moment either comes first (then there is no session: null) or afterwards (then it ends this one).
    /// The hub lets the person in again, so a mark that their access had ended (<c>hub_ended_at</c>) goes with this; the keys that ended then stay ended.
    /// </summary>
    public Task<string?> CreateViaHubAsync(Guid userId, string hubSub, string? ip, string? userAgent, string hubSid, string? hubHint, DateTimeOffset? confirmedAt, CancellationToken ct = default) =>
        db.InTransactionAsync<string?>(async (conn, tx) =>
        {
            await conn.ExecAsync(tx, $"update users u set hub_ended_at = null where u.id = $1 and u.hub_sub = $2 and u.state = 'active' and u.hub_ended_at is not null and {UserStore.AtThisHubSql}", ct, userId, hubSub);
            await using (var held = conn.Cmd(tx, $"select 1 from users u where u.id = $1 and u.hub_sub = $2 and u.state = 'active' and {UserStore.AtThisHubSql} for share of u", userId, hubSub))
                if (await held.ExecuteScalarAsync(ct) is null) return null;
            return await CreateAsync(conn, tx, userId, ip, userAgent, hubSid, hubHint, confirmedAt, ct);
        }, ct);

    /// <summary>A session of a sign-in through the hub, inside a transaction of the caller (the join of an account commits with it or not at all).</summary>
    internal async Task<string> CreateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid userId, string? ip, string? userAgent, string hubSid, string? hubHint, DateTimeOffset? confirmedAt, CancellationToken ct)
    {
        var token = SessionTokens.New();
        await conn.ExecAsync(tx, "insert into sessions (id, hash, user_id, created_at, last_seen, rotated_at, user_agent, ip, hub_sid, hub_hint, confirmed_at, form_token, strength) values ($1, $2, $3, now(), now(), now(), $4, $5, $6, $7, $8, $9, $10)", ct,
            Ids.New(), SessionTokens.Hash(token), userId, userAgent is { Length: > 200 } ? userAgent[..200] : userAgent, ip, hubSid, hubHint, confirmedAt, Ids.Token(32), PasskeyRules.Password);
        return token;
    }

    /// <param name="rotate">False where no new cookie can be sent back (a WebSocket handshake, a stream).</param>
    public async Task<SessionIdentity?> ResolveAsync(string token, bool rotate, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = SessionTokens.Hash(token);

        Guid userId, id; string userName; string[] roles; bool due; string? hubSid;
        await using (var cmd = db.Cmd($"select s.user_id, u.name, u.roles, s.rotated_at < now() - interval '{RotateHours} hours', s.id, s.hub_sid from sessions s join users u on u.id = s.user_id where s.hash = $1 and {Valid}", hash))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return await ResolveByPreviousAsync(hash, ct);
            userId = r.GetGuid(0); userName = r.GetString(1); roles = r.GetFieldValue<string[]>(2); due = r.GetBoolean(3); id = r.GetGuid(4); hubSid = r.TextOrNull(5);
        }

        if (rotate && due)
        {
            var newToken = SessionTokens.New();
            var changed = await db.ExecAsync(
                $"update sessions set hash = $2, prev_hash = $1, prev_until = now() + interval '{GraceMinutes} minutes', rotated_at = now(), last_seen = now() where hash = $1 and rotated_at < now() - interval '{RotateHours} hours'",
                ct, hash, SessionTokens.Hash(newToken));
            if (changed == 1) return new SessionIdentity(userId, userName, roles, SessionTokens.Hash(newToken), newToken, id, hubSid);
            // a request at the same moment was faster: the old cookie is still good (grace), we only report who it is
            return await ResolveByPreviousAsync(hash, ct);
        }

        await db.ExecAsync($"update sessions set last_seen = now() where hash = $1 and last_seen < now() - interval '{TouchMinutes} minutes'", ct, hash);
        return new SessionIdentity(userId, userName, roles, hash, null, id, hubSid);
    }

    private Task<SessionIdentity?> ResolveByPreviousAsync(string previousHash, CancellationToken ct) =>
        db.FirstAsync($"select s.hash, s.user_id, u.name, u.roles, s.id, s.hub_sid from sessions s join users u on u.id = s.user_id where s.prev_hash = $1 and s.prev_until > now() and {Valid}",
            r => new SessionIdentity(r.GetGuid(1), r.GetString(2), r.GetFieldValue<string[]>(3), r.GetString(0), null, r.GetGuid(4), r.TextOrNull(5)), ct, previousHash);

    /// <summary>The ID token of the central sign-in that made this session (the hint for the hub's sign-out), or null.</summary>
    public Task<string?> HubHintAsync(Guid sessionId, CancellationToken ct = default) =>
        db.ScalarAsync<string>("select hub_hint from sessions where id = $1", ct, sessionId);

    /// <summary>The ID token of the outside provider that made this session (the hint for its end-session, AUTH-19), or null.</summary>
    public Task<string?> OidcHintAsync(Guid sessionId, CancellationToken ct = default) =>
        db.ScalarAsync<string>("select oidc_hint from sessions where id = $1", ct, sessionId);

    /// <summary>Whether the session was made by a hand-over for an app in a cross-site frame (decision 759).</summary>
    public async Task<bool> IsFramedAsync(Guid sessionId, CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select framed from sessions where id = $1", ct, sessionId);

    public Task DeleteAsync(string hash, CancellationToken ct = default) => db.ExecAsync("delete from sessions where hash = $1", ct, hash);

    /// <summary>Ends one session of a person (a device in the list). Only the person's own sessions can be ended this way.</summary>
    public async Task<bool> DeleteByIdAsync(Guid userId, Guid sessionId, CancellationToken ct = default) =>
        await db.ExecAsync("delete from sessions where user_id = $1 and id = $2", ct, userId, sessionId) == 1;

    public Task<int> DeleteOthersAsync(Guid userId, Guid keepId, CancellationToken ct = default, bool endAllKeys = false) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            var ended = await conn.ExecAsync(tx, "delete from sessions where user_id = $1 and id <> $2", ct, userId, keepId);
            await conn.ExecAsync(tx, endAllKeys ? AccessTokenStore.EndAllSql : AccessTokenStore.EndScopedSql, ct, userId);          // the keys of the app's own doors end with them (decision 1088), or every key
            return ended;
        }, ct);

    /// <summary>Ends the sessions of a person that began with <paramref name="strength"/> except the one named: removing a passkey ends the other passkey sessions, so a stolen device does not stay signed in (AUTH-17).</summary>
    public Task<int> DeleteByStrengthAsync(Guid userId, string strength, Guid keepId, CancellationToken ct = default) =>
        db.ExecAsync("delete from sessions where user_id = $1 and strength = $2 and id <> $3", ct, userId, strength, keepId);

    public async Task<IReadOnlyList<SessionListItem>> ListAsync(Guid userId, Guid currentId, CancellationToken ct = default) =>
        await db.QueryAsync(ListSql, r => ReadItem(r, currentId), ct, userId);

    /// <summary>The statement of <see cref="ListAsync"/>, for the 1.0 service that reads the devices on the request's read connection.</summary>
    internal static readonly string ListSql = $"select s.id, s.created_at, s.last_seen, s.user_agent, s.ip, s.framed from sessions s join users u on u.id = s.user_id where s.user_id = $1 and {Alive} order by s.last_seen desc";

    internal static SessionListItem ReadItem(NpgsqlDataReader r, Guid currentId) =>
        new(r.GetGuid(0), r.GetGuid(0) == currentId, r.Time(1), r.Time(2), r.TextOrNull(3), r.TextOrNull(4), r.GetBoolean(5));

    /// <summary>Ends every session of a person (they were blocked, or their role no longer exists).</summary>
    public Task<int> DeleteAllOfAsync(Guid userId, CancellationToken ct = default) => db.ExecAsync("delete from sessions where user_id = $1", ct, userId);

    /// <summary>
    /// The back-channel logout of the central sign-in: ends the sessions that the hub made (never one of a password or a passkey of a joined account) for this central session (<paramref name="sid"/>) of this person
    /// (<paramref name="sub"/>). With only one of the two, that one decides; a sid that belongs to another person ends nothing.
    /// </summary>
    public Task<int> DeleteByHubAsync(string? sid, string? sub, CancellationToken ct = default) => db.ExecAsync(DeleteByHubSql, ct, sid, sub);

    internal const string DeleteByHubSql = "delete from sessions s using users u where u.id = s.user_id and s.hub_sid is not null and u.hub_sub is not null and ($1::text is null or s.hub_sid = $1) and ($2::text is null or u.hub_sub = $2) and ($1::text is not null or $2::text is not null)";

    /// <summary>
    /// The back-channel logout of the outside provider (AUTH-19): ends the sessions made for that provider's session (<paramref name="sid"/>) and/or person (<paramref name="sub"/>) of this <paramref name="issuer"/>. With only one of the two, that one decides.
    /// </summary>
    public Task<int> DeleteByOidcAsync(string issuer, string? sid, string? sub, CancellationToken ct = default) =>
        db.InTransactionAsync((conn, tx) => DeleteByOidcAsync(conn, tx, issuer, sid, sub, ct), ct);

    /// <summary>The same inside a transaction of the caller (the back-channel logout notes its token in the same one).</summary>
    public Task<int> DeleteByOidcAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string issuer, string? sid, string? sub, CancellationToken ct = default) =>
        conn.ExecAsync(tx, "delete from sessions s using users u where u.id = s.user_id and u.oidc_issuer = $3 and ($1::text is null or s.oidc_sid = $1) and ($2::text is null or u.oidc_sub = $2) and ($1::text is not null or $2::text is not null)", ct, sid, sub, issuer);

    /// <summary>Removes sessions that have run out and old grace entries.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct = default)
    {
        var n = await db.ExecAsync($"delete from sessions where created_at < now() - interval '{MaxDays} days' or last_seen < now() - interval '{IdleDays} days'", ct);
        await db.ExecAsync("update sessions set prev_hash = null, prev_until = null where prev_until < now()", ct);
        return n;
    }
}
