using Base.Data;
using Base.Service;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// What the page pipeline of 1.0 asks of the accounts. <see cref="ReadAsync"/> is the first trip of every page: ONE statement that finds the session by
/// the hash of the cookie value (the current one, or the previous one inside its grace time), checks it with the same condition as the 0.x
/// <see cref="SessionStore"/>, and brings the whole <see cref="Caller"/> with it. <see cref="HoldsAsync"/> is the check inside a write (AUTH-12).
/// Nothing here decides who may do what: that is the permission table in memory.
/// </summary>
/// <remarks>
/// The settings of a person (<c>lang</c>, <c>scheme</c>, <c>accent</c>, <c>zone</c>, <c>zone_device</c>) lie in <c>user_settings</c>, a table of the web module's migrations; an app on 1.0
/// always has both sets. They come as scalar subqueries on that table's primary key, so the statement stays one statement and one trip.
/// </remarks>
public sealed class SessionAccess(SessionStore sessions, AuditStore audit) : ICallerReader, ISessionGate
{
    private const string Root = "{}";   // the path of a jsonb scalar itself: #>> '{}' gives a stored string as plain text

    private static readonly string CallerSql = $"""
        select s.id, s.user_id, coalesce(u.roles[1], ''), u.name, s.form_token, s.hub_sid is not null,
               (select value #>> '{Root}' from user_settings where user_id = u.id and key = 'lang'),
               (select value #>> '{Root}' from user_settings where user_id = u.id and key = 'scheme'),
               (select value #>> '{Root}' from user_settings where user_id = u.id and key = 'accent'),
               s.hash = $1 and s.rotated_at < now() - interval '{SessionStore.RotateHours} hours',
               s.hash = $1 and s.last_seen < now() - interval '{SessionStore.TouchMinutes} minutes',
               s.confirmed_at,
               (select value #>> '{Root}' from user_settings where user_id = u.id and key = 'zone'),
               (select value #>> '{Root}' from user_settings where user_id = u.id and key = 'zone_device'),
               (select value #>> '{Root}' from user_settings where user_id = u.id and key = 'density'),
               (select count(*) from notifications n where n.user_id = u.id and n.read_at is null),
               (select value #>> '{Root}' from user_settings where user_id = u.id and key = 'ai.tools')
        from sessions s join users u on u.id = s.user_id
        where (s.hash = $1 or (s.prev_hash = $1 and s.prev_until > now())) and {SessionStore.Valid}
        """;

    // for share of u: a person who is blocked, changed or deleted at the same moment waits for this transaction (or we see the change), so the check cannot go stale before the commit
    private static readonly string HoldsSql = $"""
        select 1 from sessions s join users u on u.id = s.user_id
        where s.id = $1 and coalesce(u.roles[1], '') = $2 and {SessionStore.Valid}
        for share of u
        """;

    private static (Caller Caller, bool Due, bool Stale) Read(NpgsqlDataReader r) =>
        (new Caller(r.GetGuid(1), r.GetString(2), r.GetString(3), r.TextOrNull(6) ?? Caller.DefaultLanguage, r.TextOrNull(7) ?? Caller.DefaultTheme, r.TextOrNull(8),
            r.GetGuid(0), r.GetString(4), r.GetBoolean(5), r.IsDBNull(11) ? null : r.Time(11), r.TextOrNull(12) ?? Zones.Device, r.TextOrNull(13), Density: r.TextOrNull(14), Unread: (int)r.GetInt64(15)) { AiTools = r.TextOrNull(16) },
         r.GetBoolean(9), r.GetBoolean(10));

    public async ValueTask<CallerRead> ReadAsync(SqlScope sql, string sessionToken, CancellationToken ct)
    {
        if (sessionToken.Length > 100) return default;                       // as SessionStore.ResolveAsync: no cookie of ours is longer
        var rows = await sql.QueryAsync(CallerSql, Read, ct, SessionTokens.Hash(sessionToken));
        if (rows.Count != 1) return default;
        var (caller, due, stale) = rows[0];
        if (!due && !stale) return new CallerRead(caller, null);

        // rare: the cookie is due for renewal, or last_seen is old. The existing code does that on the write source (and sends the new value back);
        // the statement above already said who it is, so only the side effect and the new cookie value are taken from it
        var renewed = await sessions.ResolveAsync(sessionToken, rotate: true, ct);
        return renewed is null ? default : new CallerRead(caller, renewed.NewToken);
    }

    /// <summary>One statement: clears the proof of the session if there is one. The row lock makes the first of two simultaneous calls the one that gets it.</summary>
    public async ValueTask<bool> SpendProofAsync(SqlTx tx, Caller caller, CancellationToken ct) =>
        caller.Via == Via.Browser &&         // a token never confirms who a person is: it has no proof to spend
        (caller.PressedFor is not null ||    // the button of this call's form was the confirmation (decision 465; only the request scope sets it, for the purpose of the service being called): used up by the call itself, nothing stands in the database
         await tx.ExecAsync("update sessions set confirmed_at = null where id = $1 and confirmed_at is not null", ct, caller.SessionId) == 1);

    public async ValueTask RecordPressAsync(SqlTx? tx, Caller caller, string? ip, CancellationToken ct)
    {
        if (caller.PressedFor is not { } purpose || caller.Via != Via.Browser) return;
        if (tx is null) await audit.AddAsync(caller.Name, "stepup.confirmed", ip, purpose, ct);
        else await audit.AddAsync(tx, caller.Name, "stepup.confirmed", ip, purpose, ct);
    }

    /// <remarks>A caller that came with a token (1.3) is checked in the token's own table, a caller of the hub's statement in the table of the connected app's key (and the person), never in the sessions; a way in that is not built yet (<c>Rule</c>) holds for nothing.</remarks>
    public async ValueTask<bool> HoldsAsync(SqlTx tx, Caller caller, CancellationToken ct) =>
        caller.Via == Via.Token ? await TokenCallerReader.HoldsAsync(tx, caller, ct)
        : caller.Via == Via.Hub ? await HubCallerReader.HoldsAsync(tx, caller, ct)
        : caller.Via == Via.Browser && (await tx.QueryAsync(HoldsSql, static r => r.GetInt32(0), ct, caller.SessionId, caller.Role)).Count == 1;
}
