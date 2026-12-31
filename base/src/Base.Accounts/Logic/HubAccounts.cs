using Base.Core;
using Base.Data;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The accounts side of "Sign in through the hub" (AUTH-13): the person of the centre becomes a person here, by <c>sub</c> only (never by name or mail),
/// the role comes from the centre at every sign-in, and then the app makes its OWN session, exactly as after a password. Of the centre's token only the ID token stays, as the hint for its sign-out (AUTH-14).
/// </summary>
public sealed class HubAccounts(UserStore users, SessionStore sessions, AuditStore audit, AppRoles roles, NpgsqlDataSource db, AccountOptions options, ILogger<HubAccounts> log, AccessEnding ending, IRegistrationHook? hook = null, IEnumerable<IPersonChanged>? changed = null)
{
    private static readonly Error NoAccess = Error.Forbidden("hub.no_access", "The central sign-in gave no role this app knows.");
    private static readonly Error NoWayIn = Error.Conflict("hub.way_in", "Nothing else would sign this account in.");
    private static readonly Error NoAdminYet = Error.Forbidden("hub.no_admin_yet", "No administrator exists yet, and the central sign-in did not give the role admin.");

    /// <summary>
    /// What the hub's answer leads to: a session at once, or (null) a question first. A question comes when the hub's id is unknown here and there is an account it could be joined to, so nobody is made before the app has looked for a proof of one
    /// (<see cref="HubJoins"/>). <paramref name="connect"/> is the person who asked from their own settings: the answer is theirs or nothing.
    /// </summary>
    public async Task<Result<SignedIn?>> ArriveAsync(HubIdentity who, Guid? connect, string ip, string? userAgent, CancellationToken ct = default)
    {
        if (await RefusedAsync(who, ip, ct) is { } refused) return refused;
        var user = await users.FindByHubSubAsync(who.Sub, ct);
        if (connect is { } asker)
        {
            if (user is null) return (SignedIn?)null;
            if (user.Id != asker)
            {
                log.LogWarning("Central sign-in: the hub account already belongs to another account here");
                await AuditAsync((await users.FindByIdAsync(asker, ct))?.Name ?? "hub", "hub.refused", ip, "the hub account belongs to another account here");
                return HubJoins.Taken;
            }
        }
        else if (user is null && await users.AnyJoinableAsync(ct)) return (SignedIn?)null;
        var done = await SignInAsync(who, ip, userAgent, ct);
        return done.Ok ? done.Value : done.Error!;
    }

    /// <summary>The gate before anything: a role this app knows, and while nobody administers it only the role admin (AUTH-09).</summary>
    private async Task<Error?> RefusedAsync(HubIdentity who, string ip, CancellationToken ct)
    {
        if (!roles.Knows(who.Role))
        {
            log.LogWarning("Central sign-in refused: the role '{Role}' is not known to this app", Truncate(who.Role));
            return NoAccess;
        }
        // AUTH-09: while nobody administers this app, only the role admin (the owner of the hub) may come in, and the first one becomes the administrator; nobody else is made a person before that
        if (who.Role != Base.Service.Permissions.AdminRole && await users.CountActiveAdminsAsync(ct) == 0)
        {
            log.LogWarning("Central sign-in refused: no administrator exists yet and the role '{Role}' is not admin", Truncate(who.Role));
            await AuditAsync("hub", "hub.refused", ip, "no administrator yet");
            return NoAdminYet;
        }
        return null;
    }

    public async Task<Result<SignedIn>> SignInAsync(HubIdentity who, string ip, string? userAgent, CancellationToken ct = default)
    {
        if (await RefusedAsync(who, ip, ct) is { } gate) return gate;
        var user = await users.FindByHubSubAsync(who.Sub, ct);
        if (user is null)
        {
            var created = await CreateAsync(who, ct);
            if (!created.Ok)
            {
                await AuditAsync("hub", "hub.refused", ip, "the app refused the new person: " + created.Error!.Code);
                return created.Error!;
            }
            user = created.Value;
            await AuditAsync(user.Name, "hub.created", ip, who.Role);
        }
        else if (user.State != PersonState.Active)
        {
            log.LogWarning("Central sign-in refused: {User} is blocked here", user.Name);
            await AuditAsync(user.Name, "hub.refused", ip, "blocked here");
            return NoAccess;
        }
        else if (!user.HubLinked && user.Role != who.Role)
        {
            // an account that was joined to the hub keeps the role it has in the app: the hub's role only says that it may come in
            // the hub always decides the role, also for the last active administrator (decision 384, AUTH-12): the protection of the last administrator is for changes made inside the app.
            // When the hub takes admin from the last one, nobody administers the app until the hub gives the role admin to somebody (AUTH-09 lets only that in) or the emergency access is used (AUTH-16)
            await users.SetRoleByHubAsync(user.Id, who.Role!, ct);
            await AuditAsync(user.Name, "person.role", ip, $"by the central sign-in, {user.Role} to {who.Role}");
            // after the change is committed (IPersonChanged): the app's own rows follow the role the hub gave
            await PersonChangedHooks.NotifyAsync(changed, new PersonChange(user.Id, PersonChangeKind.RoleChanged, user.Role ?? "", who.Role), log, ct);
        }
        if (user.State == PersonState.Active && !user.HubLinked)
        {
            // decision 786: the plain name comes back once it is free (a local account of that name was deleted, or the name changed at the hub); a taken name keeps the current one, silently
            var wanted = WantedName(who);
            if (wanted != user.Name && await users.TryRenameHubPersonAsync(user.Id, wanted, ct))
            {
                await AuditAsync(wanted, "person.renamed", ip, $"by the central sign-in, {user.Name} to {wanted}");
                user = user with { Name = wanted };
            }
        }
        var token = await sessions.CreateViaHubAsync(user.Id, who.Sub, ip, userAgent, who.Sid, who.Hint, who.AuthTime, ct);
        if (token is null)
        {
            log.LogWarning("Central sign-in refused: {User} is joined to another hub, or was disconnected or blocked at this moment", user.Name);
            await AuditAsync(user.Name, "hub.refused", ip, "joined at another hub, disconnected or blocked");
            return user.HubLinked ? HubJoins.Taken : HubJoins.Gone;
        }
        if (who.Look is { } look)
        {
            // what the hub set for the person (decision 1138): a fault here must not undo a sign-in that stands
            try { await HubLayer.ReplaceAsync(db, user.Id, who.Sub, look, ct); }
            catch (NpgsqlException e) { log.LogError(e, "The settings the hub sent could not be stored"); }
        }
        await AuditAsync(user.Name, "hub.login", ip);
        log.LogInformation("Signed in through the central sign-in: {User} from {Ip}", user.Name, ip);
        return new SignedIn(user.Name, user.HubLinked ? user.Roles : [who.Role!], token, 0);
    }

    public static string WantedName(HubIdentity who) =>
        PasswordPolicy.NormalizeUserName(who.Name) ?? "hub-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(who.Sub)))[..8];

    /// <summary>A new person of the hub and, inside the SAME transaction, the app's own rows (<see cref="IRegistrationHook"/>): both or neither. A refusal of the hook makes nobody.</summary>
    private async Task<Result<UserRow>> CreateAsync(HubIdentity who, CancellationToken ct)
    {
        // the name is only a label here: no sign-in by name for these people, and never a link to an existing local account of the same name
        var baseName = WantedName(who);
        for (var i = 0; i < 20; i++)
        {
            var name = i == 0 ? baseName : (baseName.Length > 28 ? baseName[..28] : baseName) + "-" + (i + 1);
            await using (var conn = await db.OpenConnectionAsync(ct))
            {
                await using var tx = await conn.BeginTransactionAsync(ct);
                if (await users.CreateHubPersonAsync(conn, tx, name, who.Role!, who.Sub, ct) is { } created)
                {
                    if (hook is not null && await hook.JoinedAsync(SqlTx.Over(conn, tx), new PersonJoined(created.Id, created.Name, who.Role!, JoinKind.Hub, null, null, false), ct) is { } refused)
                    {
                        await tx.RollbackAsync(CancellationToken.None);
                        log.LogWarning("Central sign-in refused: the app's hook did not take the new person ({Code})", refused.Code);
                        return refused;
                    }
                    await tx.CommitAsync(ct);
                    return created;
                }
            }
            // taken: by another person, or by the same person signing in twice at once
            if (await users.FindByHubSubAsync(who.Sub, ct) is { } same) return same;
        }
        throw new InvalidOperationException("No free name for a person of the central sign-in.");
    }

    /// <summary>Whether the account is joined to the hub (and then the name of the hub person it is joined to), and whether it could be (an account of the app's own without a hub id).</summary>
    public async Task<(bool Linked, bool CanConnect, string? Person)> LinkAsync(Guid userId, CancellationToken ct = default) =>
        (await db.QueryAsync($"select hub_linked, hub_sub is null and oidc_sub is null and {PersonAccess.Holds("users")}, hub_name from users where id = $1", static r => (r.GetBoolean(0), r.GetBoolean(1), r.TextOrNull(2)), ct, userId)).FirstOrDefault();

    /// <summary>
    /// Takes the hub away from a joined account, only while another way in stays: a password (with a second factor, where the app asks one) or a passkey. The sessions made through the hub end. The row of the person is locked while this is decided,
    /// as when a passkey is removed, so the last two ways cannot go at the same moment.
    /// </summary>
    /// <param name="passkeysWork">the app has an address passkeys are bound to</param>
    public async Task<Result> DisconnectAsync(Guid userId, bool passkeysWork, string ip, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        string name;
        bool linked, byPassword, confirmed;
        await using (var cmd = conn.Cmd(tx, $"select name, hub_linked, password_hash <> '' and totp_confirmed and (not no_totp or $2), totp_confirmed from users where id = $1 and {PersonAccess.Holds("users")} for update", userId, options.SecondFactorOptional))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return Error.NotFound();
            (name, linked, byPassword, confirmed) = (r.GetString(0), r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3));
        }
        if (!linked) return Error.NotFound();
        var byPasskey = false;
        if (passkeysWork && confirmed)
            await using (var cmd = conn.Cmd(tx, "select exists (select 1 from passkeys where user_id = $1)", userId)) byPasskey = await cmd.ExecuteScalarAsync(ct) is true;
        if (!byPassword && !byPasskey)
        {
            await tx.RollbackAsync(CancellationToken.None);
            await AuditAsync(name, "hub.refused", ip, "disconnect: no other way in");
            return NoWayIn;
        }
        await conn.ExecAsync(tx, "update users set hub_sub = null, hub_linked = false, hub_name = null, hub_issuer = null where id = $1", ct, userId);
        await conn.ExecAsync(tx, "delete from sessions where user_id = $1 and hub_sid is not null", ct, userId);
        await conn.ExecAsync(tx, "delete from hub_joins where user_id = $1", ct, userId);
        await conn.ExecAsync(tx, "delete from hub_settings where user_id = $1", ct, userId);
        await audit.AddAsync(conn, tx, name, "hub.unlinked", ip, null, ct);
        await tx.CommitAsync(ct);
        log.LogWarning("Central sign-in: the account of {User} is no longer joined to the hub, from {Ip}", name, ip);
        return Result.Success;
    }

    /// <summary>Back-channel logout: ends the sessions made for that central session, and the sign-ins of it that still wait for a press. Returns how many sessions.</summary>
    public async Task<int> EndSessionsAsync(string? sid, string? sub, CancellationToken ct = default)
    {
        // a sign-in that waits for a press is over with the hub's session. The rows first, then the sessions: a join pressed at this moment holds its row, so this waits for it and the session it made is ended below
        await db.ExecAsync("delete from hub_joins where sid = $1::text or sub = $2::text", ct, sid, sub);
        var ended = await sessions.DeleteByHubAsync(sid, sub, ct);
        if (ended > 0 && sub is not null && await users.FindByHubSubAsync(sub, ct) is { } user) await AuditAsync(user.Name, "hub.logout", null, ended.ToString());
        log.LogInformation("Back-channel logout: {Count} session(s) ended", ended);
        return ended;
    }

    /// <summary>
    /// Back-channel logout of a person whose access ended at the hub (<c>access_ended</c>): in ONE transaction, everything <see cref="AccessEnding"/> ends for the account joined by this <paramref name="sub"/>, and the account is marked, so that no key,
    /// session or password counts until a new sign-in through the hub. The last active administrator is not marked: they keep their own way in (nobody locks the app); their sessions and keys end too.
    /// <paramref name="remember"/> notes the token in the same transaction, so a failure lets the hub send it again; false (nothing changed) when it was seen before.
    /// </summary>
    public async Task<bool> EndAccessAsync(string? sid, string sub, Func<NpgsqlConnection, NpgsqlTransaction, Task<bool>> remember, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        if (!await remember(conn, tx)) return false;
        // as at every logout of the hub: the sign-ins that wait for a press first (a join pressed at this moment holds its row), then the sessions
        await conn.ExecAsync(tx, "delete from hub_joins where sid = $1::text or sub = $2::text", ct, sid, sub);
        Guid? person = null; var name = "";
        await using (var find = conn.Cmd(tx, $"select u.id, u.name from users u where u.hub_sub = $1 and {UserStore.AtThisHubSql}", sub))
        await using (var r = await find.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct)) (person, name) = (r.GetGuid(0), r.GetString(1));
        if (person is not { } id)
        {
            await conn.ExecAsync(tx, SessionStore.DeleteByHubSql, ct, sid, sub);
            await tx.CommitAsync(ct);
            return true;
        }
        // the codes before the rows of the people (the order of the locks of AccessEnding); then the administrators, so two endings at once cannot both count on the other
        await conn.ExecAsync(tx, "delete from connect_codes where user_id = $1", ct, id);
        await conn.ExecAsync(tx, "select id from users where 'admin' = any(roles) order by id for update", ct);
        bool lastAdmin;
        await using (var cmd = conn.Cmd(tx, $"select exists (select 1 from users where id = $1 and {UserStore.SigningAdmin}) and not exists (select 1 from users where id <> $1 and {UserStore.SigningAdmin})", id))
            lastAdmin = await cmd.ExecuteScalarAsync(ct) is true;
        var ended = await ending.EndAsync(SqlTx.Over(conn, tx), id, ct);
        if (!lastAdmin) await conn.ExecAsync(tx, "update users set hub_ended_at = coalesce(hub_ended_at, now()) where id = $1", ct, id);
        var detail = $"sessions {ended.Sessions}, keys {ended.Keys}" + (ended.Apps.Count > 0 ? ", connections " + string.Join(", ", ended.Apps) : "") + (lastAdmin ? ", last administrator keeps the own sign-in" : "");
        await audit.AddAsync(conn, tx, name, "hub.access_ended", null, detail, ct);
        await tx.CommitAsync(ct);
        log.LogWarning("Back-channel logout: the access of {User} ended at the hub ({Detail})", name, detail);
        return true;
    }

    private static string Truncate(string? s) => s is null ? "" : s.Length <= 30 ? s : s[..30];

    private async Task AuditAsync(string user, string evt, string? ip, string? detail = null)
    {
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }
}
