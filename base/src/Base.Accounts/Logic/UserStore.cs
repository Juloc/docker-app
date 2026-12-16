using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The people of an app. The authenticator secret is stored encrypted (<see cref="SecretBox"/>, Base64 of AES-256-GCM with the id of the person
/// bound in), so a dump of the database shows only Argon2 hashes and encrypted values.
/// </summary>
public sealed class UserStore(NpgsqlDataSource db, SecretBox box)
{
    private const string Columns = "id, name, password_hash, totp_secret, totp_confirmed, totp_last_step, roles, state, hub_sub, imported, imported_at, no_totp, oidc_sub";

    private string Seal(Guid id, string secret) => Convert.ToBase64String(box.Encrypt(secret, id));

    /// <summary>The secret in plain text. A value that cannot be read (another key) gives "": the sign-in fails instead of the server.</summary>
    private string Open(Guid id, string stored)
    {
        try { return box.Decrypt(Convert.FromBase64String(stored), id) ?? ""; }
        catch (FormatException) { return ""; }
    }

    private UserRow Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), Open(r.GetGuid(0), r.GetString(3)), r.GetBoolean(4), r.GetInt64(5), r.GetFieldValue<string[]>(6), r.GetString(7), r.TextOrNull(8), r.GetBoolean(9), r.IsDBNull(10) ? null : r.Time(10), r.GetBoolean(11), r.TextOrNull(12));

    /// <summary>True when an account exists that can sign in at all: one whose own sign-in is confirmed, a person of the central sign-in, or an imported person who is not blocked (their first sign-in sets the second factor up, decision 757). The first setup is open only while there is none (AUTH-09).</summary>
    public async Task<bool> AnyCanSignInAsync(CancellationToken ct = default) =>
        await db.ScalarAsync<bool>(AnyCanSignInSql, ct);

    /// <summary>The statement of <see cref="AnyCanSignInAsync"/>, one text for both ways to ask it (the 0.x code on its own connection, the 1.0 service on the request's read connection).</summary>
    public const string AnyCanSignInSql = "select exists (select 1 from users where totp_confirmed or outside or (imported and state = 'active'))";

    public Task<UserRow?> FindByNameAsync(string name, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users where lower(name) = lower($1)", Read, ct, name);

    public Task<UserRow?> FindByIdAsync(Guid id, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users where id = $1", Read, ct, id);

    /// <summary>Creates a person with recovery codes, in one transaction. At the first setup, unconfirmed leftovers of earlier tries are removed first.</summary>
    public async Task<UserRow> CreateAsync(string name, string passwordHash, string totpSecret, bool confirmed, IEnumerable<string> recoveryHashes, string[] roles, bool replacePending, CancellationToken ct = default)
    {
        var id = Ids.New();                                    // the id is part of the encrypted value, it must exist before the insert
        await db.InTransactionAsync(async (conn, tx) =>
        {
            if (replacePending) await conn.ExecAsync(tx, "delete from users where not totp_confirmed and state = 'active' and not outside and not imported and not no_totp", ct);
            await conn.ExecAsync(tx, "insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles) values ($1, $2, $3, $4, $5, $6)", ct,
                id, name, passwordHash, Seal(id, totpSecret), confirmed, roles);
            await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
        }, ct);
        return new UserRow(id, name, passwordHash, totpSecret, confirmed, 0, roles);
    }

    internal static async Task InsertRecoveryAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid id, IEnumerable<string> hashes, CancellationToken ct)
    {
        foreach (var h in hashes) await conn.ExecAsync(tx, "insert into recovery_codes (user_id, code_hash) values ($1, $2)", ct, id, h);
    }

    /// <summary>Spends a time step. Works only when it is newer than the last one used: the same code never works twice, also not in two requests at once.</summary>
    public async Task<bool> TryAdvanceTotpStepAsync(Guid id, long step, CancellationToken ct = default) =>
        await db.ExecAsync("update users set totp_last_step = $2 where id = $1 and totp_last_step < $2", ct, id, step) == 1;

    /// <summary>Spends a recovery code: the row is deleted, so it works once.</summary>
    public async Task<bool> ConsumeRecoveryCodeAsync(Guid id, string hash, CancellationToken ct = default) =>
        await db.ExecAsync("delete from recovery_codes where user_id = $1 and code_hash = $2", ct, id, hash) == 1;

    /// <summary>
    /// Spends a recovery code of a person who has NO password (the way in of a lost passkey, AUTH-07, AUTH-17): the code and the check that there is no password are one statement, so a password added at the same moment closes the way
    /// and the same code works once. False: no such code, or the person has a password.
    /// </summary>
    public async Task<bool> ConsumeRecoveryCodeOfPasswordlessAsync(Guid id, string hash, CancellationToken ct = default) =>
        await db.ExecAsync("delete from recovery_codes where user_id = $1 and code_hash = $2 and exists (select 1 from users where id = $1 and password_hash = '')", ct, id, hash) == 1;

    public async Task<int> RecoveryLeftAsync(Guid id, CancellationToken ct = default) =>
        (int)await db.ScalarAsync<long>(RecoveryLeftSql, ct, id);

    /// <summary>The statement of <see cref="RecoveryLeftAsync"/>, one text for both ways to ask it (the logic on its own connection, the 1.0 service on the request's read connection).</summary>
    internal const string RecoveryLeftSql = "select count(*) from recovery_codes where user_id = $1";

    public Task ConfirmAsync(Guid id, CancellationToken ct = default) => db.ExecAsync("update users set totp_confirmed = true where id = $1", ct, id);

    public Task SetRolesAsync(Guid id, string[] roles, CancellationToken ct = default) => db.ExecAsync("update users set roles = $2 where id = $1", ct, id, roles);

    /// <summary>
    /// Changes the one role of a person, unless that would leave the app without an active administrator (AUTH-12): the one place for every way a role changes
    /// (an administrator's change and the sign-in through the hub). The check and the change are one statement. False: the role was not changed.
    /// </summary>
    public async Task<bool> TrySetRoleAsync(Guid id, string role, CancellationToken ct = default) =>
        await db.ExecAsync(
            "update users set roles = $2 where id = $1 and not (state = 'active' and 'admin' = any(roles) and (totp_confirmed or outside) and $3 <> 'admin' " +
            "and (select count(*) from users where state = 'active' and 'admin' = any(roles) and (totp_confirmed or outside)) <= 1)", ct, id, new[] { role }, role) == 1;

    /// <summary>
    /// Sets the one role of a person WITHOUT the guard of <see cref="TrySetRoleAsync"/>: only for the sign-in through the hub, which always decides the role, also for the last administrator (decision 384, AUTH-12).
    /// Nothing inside the app may call it; a change made in the app goes through <see cref="TrySetRoleAsync"/>.
    /// </summary>
    public Task<int> SetRoleByHubAsync(Guid id, string role, CancellationToken ct = default) =>
        db.ExecAsync("update users set roles = $2 where id = $1", ct, id, new[] { role });

    public Task<UserRow?> FindByHubSubAsync(string sub, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users where hub_sub = $1", Read, ct, sub);

    /// <summary>The person of an outside provider's <c>iss</c> and <c>sub</c> (AUTH-19), or null. Never found by name or by e-mail.</summary>
    public Task<UserRow?> FindByOidcAsync(string issuer, string sub, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users where oidc_issuer = $1 and oidc_sub = $2", Read, ct, issuer, sub);

    /// <summary>A person of the outside provider: no password and no authenticator here, found by (issuer, sub) only. Null when the name is taken (the caller tries another), or when the same person was made at the same moment.</summary>
    public async Task<UserRow?> CreateOidcPersonAsync(string name, string role, string issuer, string sub, IReadOnlyList<string> entitlements, IReadOnlyDictionary<string, double> quotas, CancellationToken ct = default)
    {
        var id = Ids.New();
        try
        {
            await db.ExecAsync("insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state, oidc_issuer, oidc_sub, entitlements, quotas) values ($1, $2, '', $3, false, $4, 'active', $5, $6, $7::text::jsonb, $8::text::jsonb)", ct,
                id, name, Seal(id, Totp.NewSecret()), new[] { role }, issuer, sub, OidcClaims.Write(entitlements), OidcClaims.Write(quotas));
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return null; }
        return new UserRow(id, name, "", "", false, 0, [role], PersonState.Active, null, OidcSub: sub);
    }

    /// <summary>What the provider said about the person's rights at this sign-in (AUTH-19).</summary>
    public Task<int> SetOidcClaimsAsync(Guid id, IReadOnlyList<string> entitlements, IReadOnlyDictionary<string, double> quotas, CancellationToken ct = default) =>
        db.ExecAsync("update users set entitlements = $2::text::jsonb, quotas = $3::text::jsonb where id = $1", ct, id, OidcClaims.Write(entitlements), OidcClaims.Write(quotas));

    /// <param name="keepSession">With <paramref name="endSessions"/>: this session stays, for example the one the password is changed in.</param>
    public Task SetPasswordAsync(Guid id, string passwordHash, bool endSessions, CancellationToken ct = default, Guid? keepSession = null) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            await conn.ExecAsync(tx, "update users set password_hash = $2 where id = $1", ct, id, passwordHash);
            if (endSessions)
            {
                await conn.ExecAsync(tx, "delete from sessions where user_id = $1 and ($2::uuid is null or id <> $2)", ct, id, keepSession);
                await conn.ExecAsync(tx, "delete from remembered_devices where user_id = $1", ct, id);        // a new password forgets every remembered device (AUTH-18)
            }
        }, ct);

    /// <summary>A new authenticator secret and new recovery codes; ends every session except <paramref name="keepSession"/>.</summary>
    /// <param name="lastStep">The time step the new secret was confirmed with: the same code does not work again afterwards.</param>
    public Task ReplaceTotpAsync(Guid id, string secret, IEnumerable<string> recoveryHashes, CancellationToken ct = default, Guid? keepSession = null, long lastStep = 0) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            await conn.ExecAsync(tx, "update users set totp_secret = $2, totp_last_step = $3, totp_confirmed = true, no_totp = false where id = $1", ct, id, Seal(id, secret), lastStep);
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
            await conn.ExecAsync(tx, "delete from sessions where user_id = $1 and ($2::uuid is null or id <> $2)", ct, id, keepSession);
            await conn.ExecAsync(tx, "delete from remembered_devices where user_id = $1", ct, id);            // a new authenticator forgets every remembered device (AUTH-18)
        }, ct);

    /// <summary>
    /// Makes the rows say what the app's option says, once at every start (<c>BaseAppOptions.SecondFactor</c>, AUTH-06, decisions 769 and 789; the one place the option meets the data, so every query that asks <c>totp_confirmed</c> follows it): a person without an authenticator
    /// (<c>no_totp</c>) is one who can sign in with a password alone only while the option is <see cref="SecondFactorMode.Optional"/>. With <see cref="SecondFactorMode.Required"/> their <c>totp_confirmed</c> goes false: they no longer count as able to sign in (not for the first setup, not as an administrator,
    /// AUTH-09, AUTH-12), their sessions and tokens end, and the setup code or the emergency access (AUTH-16) opens when nobody else is left. A person who has a passkey is left as they are: the passkey is their way in and satisfies the rule, and the password alone opens nothing for them either way.
    /// With Optional again the rows come back as they were (their sessions and tokens do not). Returns how many rows changed.
    /// </summary>
    public Task<int> ApplySecondFactorAsync(bool optional, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            if (optional) return await conn.ExecAsync(tx, "update users set totp_confirmed = true where no_totp and not totp_confirmed and state in ('active', 'blocked')", ct);
            const string Who = "select id from users where no_totp and totp_confirmed and not exists (select 1 from passkeys p where p.user_id = users.id)";
            await conn.ExecAsync(tx, $"delete from sessions where user_id in ({Who})", ct);
            await conn.ExecAsync(tx, $"update access_tokens set revoked_at = now() where revoked_at is null and user_id in ({Who})", ct);
            return await conn.ExecAsync(tx, $"update users set totp_confirmed = false where id in ({Who})", ct);
        }, ct);

    /// <summary>
    /// Takes the authenticator away (<c>BaseAppOptions.SecondFactor</c>, decisions 769 and 789): the key becomes a new placeholder nobody knows, the recovery codes go, every session except <paramref name="keepSession"/> ends and every remembered device and open step is forgotten (AUTH-10, AUTH-18).
    /// False when the person is not a local, active one (any more) or has none.
    /// </summary>
    public Task<bool> RemoveTotpAsync(Guid id, Guid? keepSession, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, "update users set totp_secret = $2, totp_last_step = 0, no_totp = true where id = $1 and totp_confirmed and not no_totp and not outside and state = 'active'", ct, id, Seal(id, Totp.NewSecret())) != 1) return false;
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            await conn.ExecAsync(tx, "delete from sessions where user_id = $1 and ($2::uuid is null or id <> $2)", ct, id, keepSession);
            await conn.ExecAsync(tx, "delete from remembered_devices where user_id = $1", ct, id);
            await conn.ExecAsync(tx, "delete from sign_in_steps where user_id = $1", ct, id);
            return true;
        }, ct);

    /// <summary>Whether the person has at least one passkey.</summary>
    public async Task<bool> HasPasskeyAsync(Guid id, CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select exists (select 1 from passkeys where user_id = $1)", ct, id);

    // ---- Managing people (PeopleService decides; these are the statements) ----

    public async Task<IReadOnlyList<PersonRow>> ListAsync(CancellationToken ct = default) =>
        await db.QueryAsync(ListSql, ReadPerson, ct);

    /// <summary>The statement of <see cref="ListAsync"/>, for the 1.0 service that reads the list on the request's read connection.</summary>
    internal const string ListSql = PersonSelect + PersonFrom + " where " + NotUnfinished + " order by lower(u.name)";

    private const string NotUnfinished = "u.state <> 'registering' and not (u.state = 'active' and not u.totp_confirmed and not u.outside and not u.imported and not u.no_totp)";

    /// <summary>
    /// A page of the same list for the 1.0 page of the people, with the end of each person's open invitation as the last column, in ONE statement: the rows after a name ($2, in lower case), at most $3 of them, by name. $1 is the time now.
    /// The page asks for one more than it shows, to know whether there is a next one (the list is never counted, LIST-01).
    /// </summary>
    internal const string PeoplePageSql = PersonSelect + ", (select max(i.expires_at) from invites i where i.user_id = u.id and i.used_at is null and i.expires_at > $1)" + PersonFrom + " where " + NotUnfinished + " and lower(u.name) > $2 order by lower(u.name) limit $3";

    /// <summary>One person of the same list (the same rows, so a page that names a person sees what the list shows), with the end of their open invitation last. $1 is the time now, $2 the id.</summary>
    internal const string PersonSql = PersonSelect + ", (select max(i.expires_at) from invites i where i.user_id = u.id and i.used_at is null and i.expires_at > $1)" + PersonFrom + " where u.id = $2 and " + NotUnfinished;

    private const string PersonSelect = "select u.id, u.name, u.roles[1], u.state, u.hub_sub is not null, u.created_at, (select max(s.last_seen) from sessions s where s.user_id = u.id), u.oidc_sub is not null";
    private const string PersonFrom = " from users u";

    internal static PersonRow ReadPerson(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.TextOrNull(2), r.GetString(3), r.GetBoolean(4), r.Time(5), r.IsDBNull(6) ? null : r.Time(6), r.GetBoolean(7));

    /// <summary>A person of <see cref="PeoplePageSql"/> or <see cref="PersonSql"/>: the row, and the end of their open invitation (only a person who is invited has one that counts).</summary>
    internal static PersonListed ReadListed(NpgsqlDataReader r)
    {
        var person = ReadPerson(r);
        return new PersonListed(person, person.State == PersonState.Invited && !r.IsDBNull(8) ? r.Time(8) : null);
    }

    /// <summary>Makes a person who has not set up a password yet (an invitation follows). The password and the authenticator key are placeholders nobody can use: the person is not "confirmed".</summary>
    public async Task<UserRow> CreateInvitedAsync(string name, string role, CancellationToken ct = default)
    {
        var id = Ids.New();
        await db.ExecAsync("insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state) values ($1, $2, '', $3, false, $4, 'invited')", ct,
            id, name, Seal(id, Totp.NewSecret()), new[] { role });
        return new UserRow(id, name, "", "", false, 0, [role], PersonState.Invited);
    }

    /// <summary>A person of the central sign-in. No password and no authenticator here: they come in through the centre only. Null when the name is taken (the caller tries another).</summary>
    public async Task<UserRow?> CreateHubPersonAsync(string name, string role, string hubSub, CancellationToken ct = default)
    {
        var id = Ids.New();
        try
        {
            await db.ExecAsync("insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state, hub_sub) values ($1, $2, '', $3, false, $4, 'active', $5)", ct,
                id, name, Seal(id, Totp.NewSecret()), new[] { role }, hubSub);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return null; }
        return new UserRow(id, name, "", "", false, 0, [role], PersonState.Active, hubSub);
    }

    /// <summary>Gives an active person of the central sign-in another name, only while it is free (decision 786). Never touches a local account (no hub id) and never a blocked person. False when nothing changed: the name is taken, or the row is not such a person.</summary>
    public async Task<bool> TryRenameHubPersonAsync(Guid id, string name, CancellationToken ct = default)
    {
        try { return await db.ExecAsync("update users set name = $2 where id = $1 and hub_sub is not null and state = 'active'", ct, id, name) == 1; }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return false; }
    }

    /// <summary>
    /// A person who comes over from another system with the old password hash (decision 757): <paramref name="legacyHash"/> is the text <see cref="LegacyHashes.Store"/> made. The person is active (or blocked) with the flag "imported" and a placeholder authenticator key nobody can use;
    /// the first sign-in with the old password replaces the hash by Argon2id and sets the second factor up. Null when the name is taken (the unique index decides). Only <see cref="PeopleImport"/> calls it: the name, the role and the hash are checked there.
    /// </summary>
    internal async Task<Guid?> CreateImportedAsync(string name, string legacyHash, string role, bool blocked, DateTimeOffset at, CancellationToken ct = default)
    {
        var id = Ids.New();
        try
        {
            await db.ExecAsync("insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state, imported, imported_at) values ($1, $2, $3, $4, false, $5, $6, true, $7)", ct,
                id, name, legacyHash, Seal(id, Totp.NewSecret()), new[] { role }, blocked ? PersonState.Blocked : PersonState.Active, at);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return null; }
        return id;
    }

    /// <summary>A new authenticator key and new recovery codes for an imported person whose second factor is not set up (the sign-in with the old password shows them once). Nothing counts before <see cref="ConfirmImportedAsync"/>. False when the person is not such a person (any more).</summary>
    public async Task<bool> SetUpImportedAsync(Guid id, string secret, IEnumerable<string> recoveryHashes, CancellationToken ct = default) =>
        await db.InTransactionAsync(async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, "update users set totp_secret = $2, totp_last_step = 0 where id = $1 and imported and not totp_confirmed and state = 'active'", ct, id, Seal(id, secret)) != 1) return false;
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
            return true;
        }, ct);

    /// <summary>
    /// Ends the import of every active person who was imported before <paramref name="before"/> and has not finished the second factor (decision 757): the old hash and the codes go, the person becomes an invited one (listed, no link yet), so an administrator
    /// invites them. A blocked person stays as they are (the check at their sign-in refuses them anyway). Returns how many.
    /// </summary>
    public Task<int> ExpireImportsAsync(DateTimeOffset before, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            const string Who = "select id from users where imported and not totp_confirmed and state = 'active' and imported_at < $1";
            await conn.ExecAsync(tx, $"delete from recovery_codes where user_id in ({Who})", ct, before);
            await conn.ExecAsync(tx, $"delete from sign_in_steps where user_id in ({Who})", ct, before);
            return await conn.ExecAsync(tx, "update users set state = 'invited', imported = false, imported_at = null, password_hash = '', totp_last_step = 0 where imported and not totp_confirmed and state = 'active' and imported_at < $1", ct, before);
        }, ct);

    /// <summary>The first code of the authenticator was right: the person is a normal one now (the flag goes, the code's time step is spent). False when somebody was faster or the person is not an imported one in setup.</summary>
    public async Task<bool> ConfirmImportedAsync(Guid id, long totpStep, CancellationToken ct = default) =>
        await db.ExecAsync("update users set totp_confirmed = true, imported = false, imported_at = null, totp_last_step = $2 where id = $1 and imported and not totp_confirmed and state = 'active' and totp_last_step < $2", ct, id, totpStep) == 1;

    /// <summary>The first right password of an imported person in an app that signs in with a password alone (<c>BaseAppOptions.SecondFactor</c>, decisions 769 and 789): the person is a normal one without an authenticator (the flag goes, no codes). False when somebody was faster or the person is not an imported one in setup.</summary>
    public Task<bool> ConfirmImportedPasswordOnlyAsync(Guid id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, "update users set totp_confirmed = true, no_totp = true, imported = false, imported_at = null, totp_last_step = 0 where id = $1 and imported and not totp_confirmed and state = 'active'", ct, id) != 1) return false;
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            return true;
        }, ct);

    /// <summary>
    /// A stranger's registration, step 1 (decision 401): a person in the state "registering" with a password, an authenticator key (not confirmed) and recovery codes, in one transaction. Null when the name is taken (the unique index decides, also for two at once).
    /// </summary>
    public async Task<UserRow?> CreateRegisteringAsync(string name, string passwordHash, string totpSecret, IEnumerable<string> recoveryHashes, string role, CancellationToken ct = default)
    {
        var id = Ids.New();
        try
        {
            await db.InTransactionAsync(async (conn, tx) =>
            {
                await conn.ExecAsync(tx, "insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state) values ($1, $2, $3, $4, false, $5, 'registering')", ct, id, name, passwordHash, Seal(id, totpSecret), new[] { role });
                await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
            }, ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return null; }
        return new UserRow(id, name, passwordHash, totpSecret, false, 0, [role], PersonState.Registering);
    }

    /// <summary>Removes the registrations that were begun before <paramref name="before"/> and never finished: they hold a name and nothing else. Returns how many.</summary>
    public Task<int> PurgeRegisteringAsync(DateTimeOffset before, CancellationToken ct = default) =>
        db.ExecAsync("delete from users where state = 'registering' and created_at < $1", ct, before);

    /// <summary>How many registrations are begun and not finished (the page asks the strangers to wait when there are too many).</summary>
    public async Task<int> CountRegisteringAsync(CancellationToken ct = default) =>
        (int)await db.ScalarAsync<long>("select count(*) from users where state = 'registering'", ct);

    public Task SetStateAsync(Guid id, string state, CancellationToken ct = default) => db.ExecAsync("update users set state = $2 where id = $1", ct, id, state);

    /// <summary>Deletes the row of a person: only <see cref="PeopleService.DeleteAsync"/> calls it, because that is where the app's veto is asked (decision 588); a test pins that.</summary>
    internal Task<int> DeleteAsync(Guid id, CancellationToken ct = default) => db.ExecAsync("delete from users where id = $1", ct, id);

    /// <summary>Sets password and authenticator key of an invited person who has not finished yet, with new recovery codes. Nothing counts before <see cref="ConfirmAsync"/>.</summary>
    public Task SetUpInvitedAsync(Guid id, string passwordHash, string secret, IEnumerable<string> recoveryHashes, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            await conn.ExecAsync(tx, "update users set password_hash = $2, totp_secret = $3, totp_last_step = 0 where id = $1 and state = 'invited'", ct, id, passwordHash, Seal(id, secret));
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
        }, ct);

    public Task<long> CountActiveAdminsAsync(CancellationToken ct = default) =>
        db.ScalarAsync<long>("select count(*) from users where state = 'active' and 'admin' = any(roles) and (totp_confirmed or outside)", ct);
}
