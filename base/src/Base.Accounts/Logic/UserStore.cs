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
    private const string Columns = "id, name, password_hash, totp_secret, totp_confirmed, totp_last_step, roles, state, hub_sub, imported, imported_at, no_totp, oidc_sub, hub_linked, hub_ended_at is not null";

    private string Seal(Guid id, string secret) => Convert.ToBase64String(box.Encrypt(secret, id));

    /// <summary>The secret in plain text. A value that cannot be read (another key) gives "": the sign-in fails instead of the server.</summary>
    private string Open(Guid id, string stored)
    {
        try { return box.Decrypt(Convert.FromBase64String(stored), id) ?? ""; }
        catch (FormatException) { return ""; }
    }

    private UserRow Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), Open(r.GetGuid(0), r.GetString(3)), r.GetBoolean(4), r.GetInt64(5), r.GetFieldValue<string[]>(6), r.GetString(7), r.TextOrNull(8), r.GetBoolean(9), r.IsDBNull(10) ? null : r.Time(10), r.GetBoolean(11), r.TextOrNull(12), r.GetBoolean(13), r.GetBoolean(14));

    /// <summary>True when an account exists that can sign in at all: one whose own sign-in is confirmed, a person of the central sign-in, or an imported person who is not blocked (their first sign-in sets the second factor up, decision 757). The first setup is open only while there is none (AUTH-09).</summary>
    public async Task<bool> AnyCanSignInAsync(CancellationToken ct = default) =>
        await db.ScalarAsync<bool>(AnyCanSignInSql, ct);

    /// <summary>The statement of <see cref="AnyCanSignInAsync"/>, one text for both ways to ask it (the 0.x code on its own connection, the 1.0 service on the request's read connection).</summary>
    public const string AnyCanSignInSql = "select exists (select 1 from users where totp_confirmed or outside or hub_linked or (imported and state = 'active'))";
    /// <summary>The key of the advisory lock every way to the first account takes (a fixed number made up for this one purpose): "no one can sign in yet" and the write that makes someone are one step, so two requests that both hold the setup code cannot both make an administrator.</summary>
    private const long FirstAccountLockKey = 0x4E5F_4641_0802;

    private static Task LockFirstAccountAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct) =>
        conn.ExecAsync(tx, "select pg_advisory_xact_lock($1)", ct, FirstAccountLockKey);

    private const string AnyCanSignInTest = "select 1 from users where totp_confirmed or outside or hub_linked or (imported and state = 'active')";

    public Task<UserRow?> FindByNameAsync(string name, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users where lower(name) = lower($1)", Read, ct, name);

    public Task<UserRow?> FindByIdAsync(Guid id, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users where id = $1", Read, ct, id);

    /// <summary>Creates a person with recovery codes, in one transaction. At the first setup, unconfirmed leftovers of earlier tries are removed first.</summary>
    public async Task<UserRow> CreateAsync(string name, string passwordHash, string totpSecret, bool confirmed, IEnumerable<string> recoveryHashes, string[] roles, bool replacePending, CancellationToken ct = default, bool noTotp = false)
    {
        var id = Ids.New();                                    // the id is part of the encrypted value, it must exist before the insert
        await db.InTransactionAsync(async (conn, tx) =>
        {
            if (replacePending) await conn.ExecAsync(tx, "delete from users where not totp_confirmed and state = 'active' and not outside and not hub_linked and not imported and not no_totp", ct);
            await conn.ExecAsync(tx, "insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, no_totp) values ($1, $2, $3, $4, $5, $6, $7)", ct,
                id, name, passwordHash, Seal(id, totpSecret), confirmed, roles, noTotp);
            await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
        }, ct);
        return new UserRow(id, name, passwordHash, totpSecret, confirmed, 0, roles);
    }

    /// <summary>
    /// The first account with a password, made while no account can sign in (the first setup, decision 802): in ONE transaction under the lock of the first account the code is taken (<paramref name="takeCode"/>, once, for this caller only) and the confirmed administrator
    /// (no authenticator, <c>no_totp</c>) is written under the condition that no account can sign in. Null when somebody was faster (an account can sign in already) or the code was taken: the caller answers "the setup is done", never an error of the database. The caller hashes the password BEFORE, so the lock is held only for these few statements.
    /// </summary>
    internal async Task<UserRow?> CreateFirstConfirmedAsync(string name, string passwordHash, string totpSecret, string[] roles, Func<bool> takeCode, CancellationToken ct = default)
    {
        var id = Ids.New();
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockFirstAccountAsync(conn, tx, ct);
        if (!takeCode())
        {
            await tx.RollbackAsync(CancellationToken.None);
            return null;
        }
        await conn.ExecAsync(tx, "delete from users where not totp_confirmed and state = 'active' and not outside and not hub_linked and not imported and not no_totp", ct);
        // "while no account can sign in" is the condition of the insert itself, read under the lock after any other way has committed
        if (await conn.ExecAsync(tx, $"insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, no_totp) select $1, $2, $3, $4, true, $5, true where not exists ({AnyCanSignInTest})", ct,
                id, name, passwordHash, Seal(id, totpSecret), roles) != 1)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return null;
        }
        await tx.CommitAsync(ct);
        return new UserRow(id, name, passwordHash, totpSecret, true, 0, roles);
    }

    internal static async Task InsertRecoveryAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid id, IEnumerable<string> hashes, CancellationToken ct)
    {
        foreach (var h in hashes) await conn.ExecAsync(tx, "insert into recovery_codes (user_id, code_hash) values ($1, $2)", ct, id, h);
    }

    /// <summary>
    /// The first account made with a passkey (the first setup, decision 802): in ONE transaction the person who began the setup (unconfirmed, no password) becomes active without an authenticator (<c>no_totp</c>; the passkey is the way in), the passkey is stored and the recovery codes
    /// (their hashes) are made. The transaction first takes the lock of the first account and the update says "while no account can sign in yet" in its own condition, so two finishes (or a finish and a password account) at the same moment cannot both make an administrator. False when somebody was faster or the credential id was taken.
    /// </summary>
    internal async Task<bool> ConfirmFirstWithPasskeyAsync(Guid id, PasskeyNew key, string name, IEnumerable<string> recoveryHashes, DateTimeOffset now, Func<bool> takeCode, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockFirstAccountAsync(conn, tx, ct);       // the same lock as the password way: the condition below is then read after any other finish has committed
        if (!takeCode())
        {
            await tx.RollbackAsync(CancellationToken.None);
            return false;
        }
        if (await conn.ExecAsync(tx, $"update users set totp_confirmed = true, no_totp = true, totp_last_step = 0 where id = $1 and state = 'active' and not totp_confirmed and password_hash = '' and not exists ({AnyCanSignInTest})", ct, id) != 1)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return false;
        }
        await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
        await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
        if (await PasskeyStore.InsertAsync(conn, tx, id, name, key, now, ct) is null)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return false;
        }
        await tx.CommitAsync(ct);
        return true;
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

    /// <summary>Who counts as an administrator that can sign in: active, not ended at the hub, and confirmed, from outside, linked to the hub, or imported (who signs in with the old password).</summary>
    internal static readonly string SigningAdmin = PersonAccess.Holds("users") + " and 'admin' = any(roles) and (totp_confirmed or outside or hub_linked or imported)";

    /// <summary>The administrators other than <paramref name="id"/> who can sign in. Zero: the person must keep the role, stay unblocked and stay (AUTH-12).</summary>
    public Task<long> CountOtherActiveAdminsAsync(Guid id, CancellationToken ct = default) =>
        db.ScalarAsync<long>($"select count(*) from users where id <> $1 and {SigningAdmin}", ct, id);

    /// <summary>
    /// Changes the one role of a person, unless that would leave the app without an active administrator (AUTH-12): the one place for every way a role changes
    /// (an administrator's change and the sign-in through the hub). The check and the change are one statement. False: the role was not changed.
    /// </summary>
    public async Task<bool> TrySetRoleAsync(Guid id, string role, CancellationToken ct = default) =>
        await db.ExecAsync(
            $"update users set roles = $2 where id = $1 and not ({SigningAdmin} and $3 <> 'admin' " +
            $"and not exists (select 1 from users where id <> $1 and {SigningAdmin}))", ct, id, new[] { role }, role) == 1;

    /// <summary>
    /// Sets the one role of a person WITHOUT the guard of <see cref="TrySetRoleAsync"/>: only for the sign-in through the hub, which always decides the role, also for the last administrator (decision 384, AUTH-12).
    /// Nothing inside the app may call it; a change made in the app goes through <see cref="TrySetRoleAsync"/>.
    /// </summary>
    public Task<int> SetRoleByHubAsync(Guid id, string role, CancellationToken ct = default) =>
        db.ExecAsync("update users set roles = $2 where id = $1", ct, id, new[] { role });

    /// <summary>The address of the hub the app is connected to (the issuer of its tokens), as a part of a statement.</summary>
    internal const string CurrentHubSql = "(select value #>> '{}' from instance_settings where key = 'hub.url')";

    /// <summary>
    /// Whether the <c>hub_sub</c> of the person <c>u</c> may be matched with what the hub says: an account that was JOINED counts only at the hub it was joined at, because another hub may give the same id to somebody else.
    /// A person the hub made has no password and no data of before, and is matched by the id as ever. Public: the web module's statements that hand the id on use the same condition (the AI's person id).
    /// </summary>
    public const string AtThisHubSql = "(not u.hub_linked or u.hub_issuer = " + CurrentHubSql + ")";

    /// <summary>The person of this <c>sub</c> at the hub the app is connected to now (<see cref="AtThisHubSql"/>): what a message of the hub about a person is answered from.</summary>
    public Task<UserRow?> FindByHubSubHereAsync(string sub, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users u where u.hub_sub = $1 and {AtThisHubSql}", Read, ct, sub);

    /// <summary>The person who holds this <c>sub</c>, at whichever hub: for "is the id taken". Before a session or an answer to the hub, <see cref="AtThisHubSql"/> has to hold too.</summary>
    public Task<UserRow?> FindByHubSubAsync(string sub, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from users where hub_sub = $1", Read, ct, sub);

    /// <summary>
    /// Whether there is an account that a person of the hub could be: one of the app's own with no hub id yet. Blocked ones count, so that a proof which names one is refused instead of making a new person; without such a proof nothing connects a new person of the hub
    /// with a blocked account, and they get an account of their own (to keep somebody out, block them at the hub as well).
    /// </summary>
    public async Task<bool> AnyJoinableAsync(CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select exists (select 1 from users where hub_sub is null and oidc_sub is null and state in ('active', 'blocked') and (totp_confirmed or imported or no_totp))", ct);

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
    /// <param name="endAllKeys">With <paramref name="endSessions"/>: the keys of the tool door end too, not only those of the app's own doors.</param>
    public Task SetPasswordAsync(Guid id, string passwordHash, bool endSessions, CancellationToken ct = default, Guid? keepSession = null, bool endAllKeys = false) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            // a password set here ends the old one of an import; a person who still has to set the authenticator up stays imported
            await conn.ExecAsync(tx, "update users set password_hash = $2, imported = imported and not totp_confirmed, imported_at = case when totp_confirmed then null else imported_at end where id = $1", ct, id, passwordHash);
            if (endSessions)
            {
                await conn.ExecAsync(tx, "delete from sessions where user_id = $1 and ($2::uuid is null or id <> $2)", ct, id, keepSession);
                await conn.ExecAsync(tx, "delete from remembered_devices where user_id = $1", ct, id);        // a new password forgets every remembered device (AUTH-18)
                await conn.ExecAsync(tx, endAllKeys ? AccessTokenStore.EndAllSql : AccessTokenStore.EndScopedSql, ct, id);          // and ends the keys of the app's own doors (decision 1088), or every key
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
            await conn.ExecAsync(tx, AccessTokenStore.EndScopedSql, ct, id);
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
            if (await conn.ExecAsync(tx, $"update users set totp_secret = $2, totp_last_step = 0, no_totp = true where id = $1 and totp_confirmed and not no_totp and not outside and {PersonAccess.Holds("users")}", ct, id, Seal(id, Totp.NewSecret())) != 1) return false;
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            await conn.ExecAsync(tx, "delete from sessions where user_id = $1 and ($2::uuid is null or id <> $2)", ct, id, keepSession);
            await conn.ExecAsync(tx, "delete from remembered_devices where user_id = $1", ct, id);
            await conn.ExecAsync(tx, "delete from sign_in_steps where user_id = $1", ct, id);
            await conn.ExecAsync(tx, AccessTokenStore.EndScopedSql, ct, id);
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

    private const string NotUnfinished = "u.state <> 'registering' and not (u.state = 'active' and not u.totp_confirmed and not u.outside and not u.hub_linked and not u.imported and not u.no_totp)";

    /// <summary>
    /// A page of the same list for the 1.0 page of the people, with the end of each person's open invitation as the last column, in ONE statement: the rows after a name ($2, in lower case), at most $3 of them, by name. $1 is the time now.
    /// The page asks for one more than it shows, to know whether there is a next one (the list is never counted, LIST-01).
    /// </summary>
    internal const string PeoplePageSql = PersonSelect + ", (select max(i.expires_at) from invites i where i.user_id = u.id and i.used_at is null and i.expires_at > $1)" + PersonFrom + " where " + NotUnfinished + " and lower(u.name) > $2 order by lower(u.name) limit $3";

    /// <summary>One person of the same list (the same rows, so a page that names a person sees what the list shows), with the end of their open invitation last. $1 is the time now, $2 the id.</summary>
    internal const string PersonSql = PersonSelect + ", (select max(i.expires_at) from invites i where i.user_id = u.id and i.used_at is null and i.expires_at > $1)" + PersonFrom + " where u.id = $2 and " + NotUnfinished;

    private const string PersonSelect = "select u.id, u.name, u.roles[1], u.state, u.hub_sub is not null and not u.hub_linked, u.created_at, (select max(s.last_seen) from sessions s where s.user_id = u.id), u.oidc_sub is not null, u.hub_linked";
    private const string PersonFrom = " from users u";

    internal static PersonRow ReadPerson(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.TextOrNull(2), r.GetString(3), r.GetBoolean(4), r.Time(5), r.IsDBNull(6) ? null : r.Time(6), r.GetBoolean(7), r.GetBoolean(8));

    /// <summary>A person of <see cref="PeoplePageSql"/> or <see cref="PersonSql"/>: the row, and the end of their open invitation (only a person who is invited has one that counts).</summary>
    internal static PersonListed ReadListed(NpgsqlDataReader r)
    {
        var person = ReadPerson(r);
        return new PersonListed(person, person.State == PersonState.Invited && !r.IsDBNull(9) ? r.Time(9) : null);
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

    /// <summary>The same inside a transaction of the caller (the app's hook writes its rows in it). Null when the name or the sub is taken; the transaction stays usable.</summary>
    internal async Task<UserRow?> CreateHubPersonAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string name, string role, string hubSub, CancellationToken ct)
    {
        var id = Ids.New();
        if (await conn.ExecAsync(tx, "insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state, hub_sub) values ($1, $2, '', $3, false, $4, 'active', $5) on conflict do nothing", ct,
                id, name, Seal(id, Totp.NewSecret()), new[] { role }, hubSub) != 1) return null;
        return new UserRow(id, name, "", "", false, 0, [role], PersonState.Active, hubSub);
    }

    /// <summary>Gives an active person of the central sign-in another name, only while it is free (decision 786). Never touches a local account (no hub id, or one that was joined to the hub) and never a blocked person. False when nothing changed: the name is taken, or the row is not such a person.</summary>
    public async Task<bool> TryRenameHubPersonAsync(Guid id, string name, CancellationToken ct = default)
    {
        try { return await db.ExecAsync("update users set name = $2 where id = $1 and hub_sub is not null and not hub_linked and state = 'active'", ct, id, name) == 1; }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return false; }
    }

    /// <summary>
    /// A person who comes over from another system with the old password hash (decision 757): <paramref name="legacyHash"/> is the text <see cref="LegacyHashes.Store"/> made. The person is active (or blocked) with the flag "imported" and a placeholder authenticator key nobody can use;
    /// the first sign-in with the old password replaces the hash by Argon2id and sets the second factor up. Null when the name is taken (the unique index decides). Only <see cref="PeopleImport"/> calls it: the name, the role and the hash are checked there.
    /// </summary>
    internal async Task<Guid?> CreateImportedAsync(string name, string legacyHash, string role, bool blocked, DateTimeOffset at, string? reference,
        Func<NpgsqlConnection, NpgsqlTransaction, Guid, CancellationToken, Task> also, CancellationToken ct = default)
    {
        var id = Ids.New();
        try
        {
            await db.InTransactionAsync(async (conn, tx) =>
            {
                await conn.ExecAsync(tx, "insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state, imported, imported_at) values ($1, $2, $3, $4, false, $5, $6, true, $7)", ct,
                    id, name, legacyHash, Seal(id, Totp.NewSecret()), new[] { role }, blocked ? PersonState.Blocked : PersonState.Active, at);
                // every person of an import carries this, with the app's reference or an empty one
                await conn.ExecAsync(tx, "insert into user_settings (user_id, key, value) values ($1, $2, to_jsonb($3::text))", ct, id, ImportReferenceKey, reference ?? "");
                await also(conn, tx, id, ct);
            }, ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation && e.TableName == "users") { return null; }
        return id;
    }

    /// <summary>
    /// An old hash in the place of the password of a person an import made: the person is marked imported again, the sessions and remembered devices end. Only for one who is active or blocked, never for one of the hub
    /// or an outside provider, and for one without a password (a passkey alone) only when <paramref name="alsoWithoutPassword"/>. False for anybody else.
    /// </summary>
    internal Task<bool> ReplaceWithOldHashAsync(Guid id, string legacyHash, DateTimeOffset at, bool alsoWithoutPassword, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            var replaced = await conn.ExecAsync(tx,
                "update users set password_hash = $2, imported = true, imported_at = $3 where id = $1 and state in ('active', 'blocked') and not outside and ($4 or password_hash <> '') " +
                "and (imported or exists (select 1 from user_settings where user_id = $1 and key = $5))", ct, id, legacyHash, at, alsoWithoutPassword, ImportReferenceKey);
            if (replaced != 1) return false;
            await conn.ExecAsync(tx, "delete from sessions where user_id = $1", ct, id);
            await conn.ExecAsync(tx, "delete from remembered_devices where user_id = $1", ct, id);
            return true;
        }, ct);

    /// <summary>The setting of an imported person that keeps what the importing app named it by.</summary>
    private const string ImportReferenceKey = "import.reference";

    /// <summary>The one person an import made for this reference, or who still holds exactly this old hash. Null when there is none, or more than one.</summary>
    internal async Task<Guid?> FindImportedAsync(string reference, string legacyHash, CancellationToken ct)
    {
        var found = await db.QueryAsync(
            "select u.id from users u left join user_settings s on s.user_id = u.id and s.key = $3 where s.value = to_jsonb($1::text) or (u.imported and u.password_hash = $2) limit 2",
            r => r.GetGuid(0), ct, reference, legacyHash, ImportReferenceKey);
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>A new authenticator key and new recovery codes for an imported person whose second factor is not set up (the sign-in with the old password shows them once). Nothing counts before <see cref="ConfirmImportedAsync"/>. False when the person is not such a person (any more).</summary>
    public async Task<bool> SetUpImportedAsync(Guid id, string secret, IEnumerable<string> recoveryHashes, CancellationToken ct = default) =>
        await db.InTransactionAsync(async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, $"update users set totp_secret = $2, totp_last_step = 0 where id = $1 and imported and not totp_confirmed and {PersonAccess.Holds("users")}", ct, id, Seal(id, secret)) != 1) return false;
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
            return true;
        }, ct);

    /// <summary>
    /// Ends the import of every active person who was imported before <paramref name="before"/> and has not finished the second factor (decision 757): the old hash and the codes go, the person becomes an invited one (listed, no link yet), so an administrator
    /// invites them. A blocked person stays as they are (the check at their sign-in refuses them anyway), and so does an administrator while no other one can sign in: nobody could invite anybody. Returns how many.
    /// </summary>
    public Task<int> ExpireImportsAsync(DateTimeOffset before, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            // an account that was joined to the hub stays as it is: only the old hash and the codes go (it signs in through the hub)
            // the last administrator who can sign in stays: the others counted are only those this very sweep leaves able to
            var Kept = "('admin' = any(users.roles) and not exists (select 1 from users o where o.id <> users.id and " + PersonAccess.Holds("o") + " and 'admin' = any(o.roles) " +
                "and (o.totp_confirmed or o.outside or o.hub_linked or (o.imported and o.imported_at >= $1))))";
            var Who = "select id from users where imported and not totp_confirmed and state = 'active' and imported_at < $1 and not " + Kept;
            await conn.ExecAsync(tx, $"delete from recovery_codes where user_id in ({Who})", ct, before);
            await conn.ExecAsync(tx, $"delete from sign_in_steps where user_id in ({Who})", ct, before);
            var joined = await conn.ExecAsync(tx, "update users set imported = false, imported_at = null, password_hash = '', totp_last_step = 0 where imported and not totp_confirmed and hub_linked and state = 'active' and imported_at < $1 and not " + Kept, ct, before);
            return joined + await conn.ExecAsync(tx, "update users set state = 'invited', imported = false, imported_at = null, password_hash = '', totp_last_step = 0 where imported and not totp_confirmed and not hub_linked and state = 'active' and imported_at < $1 and not " + Kept, ct, before);
        }, ct);

    /// <summary>The first code of the authenticator was right: the person is a normal one now (the flag goes, the code's time step is spent). False when somebody was faster or the person is not an imported one in setup.</summary>
    public async Task<bool> ConfirmImportedAsync(Guid id, long totpStep, CancellationToken ct = default) =>
        await db.ExecAsync($"update users set totp_confirmed = true, imported = false, imported_at = null, totp_last_step = $2 where id = $1 and imported and not totp_confirmed and {PersonAccess.Holds("users")} and totp_last_step < $2", ct, id, totpStep) == 1;

    /// <summary>The first right password of an imported person in an app that signs in with a password alone (<c>BaseAppOptions.SecondFactor</c>, decisions 769 and 789): the person is a normal one without an authenticator (the flag goes, no codes). False when somebody was faster or the person is not an imported one in setup.</summary>
    public Task<bool> ConfirmImportedPasswordOnlyAsync(Guid id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, $"update users set totp_confirmed = true, no_totp = true, imported = false, imported_at = null, totp_last_step = 0 where id = $1 and imported and not totp_confirmed and {PersonAccess.Holds("users")}", ct, id) != 1) return false;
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

    /// <summary>The same inside a transaction of the caller (the ending of the person's access commits with it).</summary>
    internal async ValueTask DeleteAsync(SqlTx tx, Guid id, CancellationToken ct) => await tx.ExecAsync("delete from users where id = $1", ct, id);

    /// <summary><see cref="SetStateAsync(Guid, string, CancellationToken)"/> inside a transaction of the caller.</summary>
    internal async ValueTask SetStateAsync(SqlTx tx, Guid id, string state, CancellationToken ct) => await tx.ExecAsync("update users set state = $2 where id = $1", ct, id, state);

    /// <summary>Sets password and authenticator key of an invited person who has not finished yet, with new recovery codes. Nothing counts before <see cref="ConfirmAsync"/>.</summary>
    public Task SetUpInvitedAsync(Guid id, string passwordHash, string secret, IEnumerable<string> recoveryHashes, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            await conn.ExecAsync(tx, "update users set password_hash = $2, totp_secret = $3, totp_last_step = 0 where id = $1 and state = 'invited'", ct, id, passwordHash, Seal(id, secret));
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, id);
            await InsertRecoveryAsync(conn, tx, id, recoveryHashes, ct);
        }, ct);

    public Task<long> CountActiveAdminsAsync(CancellationToken ct = default) =>
        db.ScalarAsync<long>($"select count(*) from users where {PersonAccess.Holds("users")} and 'admin' = any(roles) and (totp_confirmed or outside or hub_linked)", ct);
}
