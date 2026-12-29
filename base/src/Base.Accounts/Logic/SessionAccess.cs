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
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'lang'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'scheme'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'accent'),
               s.hash = $1 and s.rotated_at < now() - interval '{SessionStore.RotateHours} hours',
               s.hash = $1 and s.last_seen < now() - interval '{SessionStore.TouchMinutes} minutes',
               s.confirmed_at,
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'zone'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'zone_device'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'density'),
               (select count(*) from notifications n where n.user_id = u.id and n.read_at is null),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'ai.tools'),
               s.oidc_hint is not null, u.entitlements::text, u.quotas::text,
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'page_keys'),
               case when u.hub_sub is not null and {UserStore.AtThisHubSql} and {UserStore.CurrentHubSql} is not null then json_build_object(
                 'name', coalesce((select value #>> '{Root}' from instance_settings where key = 'hub.name'), substring({UserStore.CurrentHubSql} from '://([^/:]+)')),
                 'sent', coalesce((select json_object_agg(h.key, h.value #>> '{Root}') from hub_settings h where h.user_id = u.id and h.sub = u.hub_sub and h.issuer = {UserStore.CurrentHubSql}), json_build_object()),
                 'own', coalesce((select json_object_agg(o.key, o.value #>> '{Root}') from user_settings o where o.user_id = u.id and o.key in ('lang', 'scheme', 'accent', 'density', 'zone')), json_build_object()))::text end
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
        (new Caller(r.GetGuid(1), r.GetString(2), r.GetString(3), r.TextOrNull(6) ?? Caller.DefaultLanguage, r.TextOrNull(7) ?? Caller.DefaultTheme, r.TextOrNull(8) is { } accent && accent != "app" ? accent : null,
            r.GetGuid(0), r.GetString(4), r.GetBoolean(5), r.IsDBNull(11) ? null : r.Time(11), r.TextOrNull(12) ?? Zones.Device, r.TextOrNull(13), Density: r.TextOrNull(14), Unread: (int)r.GetInt64(15)) { AiTools = r.TextOrNull(16), ViaOidc = r.GetBoolean(17), KeysOff = r.TextOrNull(20) == "false", Entitlements = OidcClaims.ReadList(r.TextOrNull(18)), Quotas = OidcClaims.ReadMap(r.TextOrNull(19)), Hub = ReadHub(r.TextOrNull(21)) },
         r.GetBoolean(9), r.GetBoolean(10));

    private static HubChoices? ReadHub(string? json)
    {
        if (json is null) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        static Dictionary<string, string> Map(System.Text.Json.JsonElement e) => e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
        var root = doc.RootElement;
        return new HubChoices(root.GetProperty("name").GetString() ?? "hub", Map(root.GetProperty("sent")), Map(root.GetProperty("own")));
    }

    public async ValueTask<CallerRead> ReadAsync(SqlScope sql, string sessionToken, bool renew, CancellationToken ct)
    {
        if (sessionToken.Length > 100) return default;                       // as SessionStore.ResolveAsync: no cookie of ours is longer
        var rows = await sql.QueryAsync(CallerSql, Read, ct, SessionTokens.Hash(sessionToken));
        if (rows.Count != 1) return default;
        var (caller, due, stale) = rows[0];
        if (!due && !stale) return new CallerRead(caller, null);

        // rare: the cookie is due for renewal, or last_seen is old. The existing code does that on the write source (and sends the new value back);
        // the statement above already said who it is, so only the side effect and the new cookie value are taken from it.
        // The cookie is renewed only when this request may (renew: a top-level page load, decision 750): a request whose answer may not reach the browser (a stream, a frame, a fetch) leaves the cookie alone, so a lost answer signs nobody out
        if (!renew && !stale) return new CallerRead(caller, null);           // due, but not on this request, and nothing to touch
        var renewed = await sessions.ResolveAsync(sessionToken, rotate: renew, ct);
        return renewed is null ? default : new CallerRead(caller, renewed.NewToken);
    }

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
        : caller.Via == Via.Platform ? true          // the system caller of the platform door (decision 782): it has no session; the door checked its key, and only the base's door makes it
        : caller.Via == Via.Browser && (await tx.QueryAsync(HoldsSql, static r => r.GetInt32(0), ct, caller.SessionId, caller.Role)).Count == 1;
}
