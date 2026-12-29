using Base.Data;
using Base.Service;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The third reader beside the session reader and the token reader (1.3, SEC-07, TOOL-02): makes a <see cref="Caller"/> from a person the hub's signed statement names, for the tool door. Like <see cref="TokenCallerReader"/> it is NOT the registered
/// <see cref="ICallerReader"/>: no page and no service endpoint uses it, so a statement never opens a page and a cookie never opens the tool door.
/// <para>
/// The person is found by the hub's <c>sub</c> only (<c>users.hub_sub</c>, as the sign-in through the hub finds them, never by name or mail) and counts only while they are active and linked to the hub; the caller is that one person with their role, <see cref="Via.Hub"/>,
/// the client the statement names (<see cref="Caller.Client"/>), <see cref="Caller.Approved"/> when the statement's mode is <c>approved</c>, and never read only. It is never confirmed (<see cref="Caller.ConfirmedAt"/> stays null), so a service with a step-up refuses it.
/// <see cref="Caller.SessionId"/> is the id of the CONNECTED APP whose key brought the statement: the gate checks that this key still stands (not revoked, the scope <c>tools</c> still held) in the transaction of every write (AUTH-12), never a session.
/// </para>
/// </summary>
public static class HubCallerReader
{
    /// <summary>
    /// The stand-in for the connected app's id of a call that came with the hub's statement ALONE (no connect key, the owner's one-click order): <see cref="Caller.SessionId"/> is this fixed id, the rate limit of the door counts under it, and the check of a write
    /// (<see cref="HoldsAsync"/>) asks for the hub's link being switched on in place of the key's row. No connected app has this id (they are made with <see cref="Base.Core.Ids"/>).
    /// </summary>
    public static readonly Guid HubAiApp = new("00000000-0000-4000-8000-0000000b1a1a");

    private const string Root = "{}";   // the path of a jsonb scalar itself: #>> '{}' gives a stored string as plain text

    private static readonly string CallerSql = $"""
        select u.id, coalesce(u.roles[1], ''), u.name,
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'lang'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'zone'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'zone_device'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'ai.tools')
        from users u
        where u.hub_sub = $1 and {AccessTokenStore.PersonUsable} and {UserStore.AtThisHubSql}
        """;

    // for share: a person who is blocked, changed or deleted at the same moment, or a key that is revoked at the same moment, waits for this transaction (or we see the change), so the check cannot go stale before the commit (AUTH-12)
    private static readonly string HoldsSql = $"""
        select 1 from connected_apps a, users u
        where a.id = $1 and a.key_hash is not null and a.revoked_at is null and $4 = any(a.scopes)
          and u.id = $3 and coalesce(u.roles[1], '') = $2 and u.hub_sub is not null and {AccessTokenStore.PersonUsable}
        for share of a, u
        """;

    // a statement without a key: the hub's link must still be switched on (the setting the door reads at every call), in place of the key's row
    private static readonly string HoldsViaHubSql = $"""
        select 1 from instance_settings s, users u
        where s.key = 'hub.enabled' and s.value::text = 'true'
          and exists (select 1 from instance_settings h where h.key = 'hub.url' and h.value #>> '{Root}' = $3)
          and u.id = $2 and coalesce(u.roles[1], '') = $1 and u.hub_sub is not null and {AccessTokenStore.PersonUsable}
        for share of u
        """;

    /// <summary>The caller of a hub person, or null when no active person of this app is linked to this <c>sub</c> (the door answers "not found"). One statement on the request's read connection.</summary>
    /// <param name="app">The id of the connected app whose key came with the statement.</param>
    /// <param name="client">The name of the client the statement names, for the history.</param>
    /// <param name="approved">The statement's mode is <c>approved</c>.</param>
    public static async ValueTask<Caller?> ReadAsync(SqlScope sql, string sub, Guid app, string client, bool approved, CancellationToken ct, string? hubIssuer = null)
    {
        var rows = await sql.QueryAsync(CallerSql, static r => (Id: r.GetGuid(0), Role: r.GetString(1), Name: r.GetString(2), Lang: r.TextOrNull(3), Zone: r.TextOrNull(4), Device: r.TextOrNull(5), AiTools: r.TextOrNull(6)), ct, sub);
        if (rows.Count != 1) return null;
        var p = rows[0];
        return new Caller(UserId: p.Id, Role: p.Role, Name: p.Name, Language: p.Lang ?? Caller.DefaultLanguage, Theme: Caller.DefaultTheme, Accent: null,
            SessionId: app, FormToken: "", ViaHub: false, ConfirmedAt: null, Zone: p.Zone ?? Zones.Device, DeviceZone: p.Device,
            Via: Via.Hub, Client: client, Approved: approved, ReadOnly: false) { AiTools = p.AiTools, HubIssuer = hubIssuer };
    }

    /// <summary>The check inside a write's transaction (AUTH-12) for a caller that came with the hub's statement: the key of the connected app still stands with the scope <c>tools</c>, and the person is still active, linked, and has the role the call started with. Used by the session gate for <see cref="Via.Hub"/>.</summary>
    internal static async ValueTask<bool> HoldsAsync(SqlTx tx, Caller caller, CancellationToken ct) =>
        caller.SessionId == HubAiApp ? (await tx.QueryAsync(HoldsViaHubSql, static r => r.GetInt32(0), ct, caller.Role, caller.UserId, caller.HubIssuer ?? "")).Count == 1 :
        (await tx.QueryAsync(HoldsSql, static r => r.GetInt32(0), ct, caller.SessionId, caller.Role, caller.UserId, ConnectScope.ToolsKey)).Count == 1;
}
