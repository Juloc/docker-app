using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// Passkeys and their open challenges (the tables <c>passkeys</c> and <c>passkey_challenges</c>, migration 018, AUTH-17). Every statement names the owner (DATA-03). Of a challenge only the SHA-256 is stored; it is deleted when it is looked up
/// and so works at most once, also for two requests at the same moment.
/// </summary>
public sealed class PasskeyStore(NpgsqlDataSource db)
{
    /// <summary>The list of a person for the account page, as one statement the page's batch runs on the request's connection; never the key, never the credential id.</summary>
    public const string ListSql = "select id, name, backed_up, created_at, last_used_at from passkeys where user_id = $1 order by created_at, id";

    public static PasskeyRow ReadRow(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.Time(3), r.IsDBNull(4) ? null : r.Time(4));

    /// <summary>One passkey of a person (the page that renames or removes it); null when it does not exist or belongs to another person (the same answer for both).</summary>
    public const string OneSql = "select id, name, backed_up, created_at, last_used_at from passkeys where user_id = $1 and id = $2";

    public async Task<IReadOnlyList<byte[]>> CredentialIdsAsync(Guid userId, CancellationToken ct = default) =>
        await db.QueryAsync("select credential_id from passkeys where user_id = $1", r => (byte[])r[0], ct, userId);

    public async Task<bool> AnyAsync(Guid userId, CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select exists (select 1 from passkeys where user_id = $1)", ct, userId);

    /// <summary>Whether this credential id is taken by anybody: it is unique across ALL people.</summary>
    public async Task<bool> CredentialExistsAsync(byte[] credentialId, CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select exists (select 1 from passkeys where credential_id = $1)", ct, credentialId);

    /// <summary>
    /// Stores a new passkey if the person is still under the limit and the credential id is new; null: refused. The row of the person is locked first, so two registrations at the same moment do not both count 19 and make the 21st.
    /// </summary>
    public async Task<PasskeyAdded?> AddAsync(Guid userId, string name, PasskeyNew key, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var lck = conn.Cmd(tx, "select 1 from users where id = $1 for update", userId)) if (await lck.ExecuteScalarAsync(ct) is null) return null;
        await using (var count = conn.Cmd(tx, "select count(*) from passkeys where user_id = $1", userId))
            if ((long)(await count.ExecuteScalarAsync(ct))! >= PasskeyRules.MaxPerUser) return null;
        var added = await InsertAsync(conn, tx, userId, name, key, now, ct);
        if (added is null) return null;
        await tx.CommitAsync(ct);
        return added;
    }

    /// <summary>The insert of a passkey inside a transaction that is already open (a registration of a signed-in person, and an invitation finished with a passkey, decision 788). Null when the credential id is taken.</summary>
    internal static async Task<PasskeyAdded?> InsertAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid userId, string name, PasskeyNew key, DateTimeOffset now, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var added = await conn.ExecAsync(tx,
            "insert into passkeys (id, user_id, credential_id, public_key, sign_count, name, aaguid, backup_eligible, backed_up, created_at) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) on conflict (credential_id) do nothing",
            ct, id, userId, key.CredentialId, key.PublicKey, (long)key.Counter, name, key.Aaguid == Guid.Empty ? null : key.Aaguid, key.BackupEligible, key.BackedUp, now);
        return added == 1 ? new PasskeyAdded(id, name) : null;
    }

    public async Task<PasskeyKey?> FindByCredentialAsync(byte[] credentialId, CancellationToken ct = default) =>
        await db.FirstAsync("select id, user_id, credential_id, public_key, sign_count from passkeys where credential_id = $1", r => new PasskeyKey(r.GetGuid(0), r.GetGuid(1), (byte[])r[2], (byte[])r[3], r.GetInt64(4)), ct, credentialId);

    /// <summary>
    /// Remembers the new counter and the time, but only while the counter is still the one the check was made against (compare and set): two answers of the same state at the same moment do not both pass, the second is a replay.
    /// </summary>
    public async Task<bool> TouchAsync(Guid id, long expectedCount, long newCount, bool backedUp, DateTimeOffset now, CancellationToken ct = default) =>
        await db.ExecAsync("update passkeys set sign_count = $3, backed_up = $4, last_used_at = $5 where id = $1 and sign_count = $2", ct, id, expectedCount, newCount, backedUp, now) == 1;

    public async Task<bool> RenameAsync(Guid userId, Guid id, string name, CancellationToken ct = default) =>
        await db.ExecAsync("update passkeys set name = $3 where id = $1 and user_id = $2", ct, id, userId, name) == 1;

    /// <summary>Deletes a passkey of the person; its name (for the history), or null when there is none or it belongs to another person.</summary>
    /// <summary>
    /// Removes a passkey unless it is the last way in of the person: the row of the person is locked first, then the count, the way in without the passkey (a password with an authenticator, or a password alone where the second factor is optional) and the delete are one transaction, so two removals at the same moment cannot both pass the check and leave a person without a way in, and a password added at the same moment is seen
    /// (<see cref="PasskeyService.RemoveAsync"/>). <c>Last</c>: refused for that reason; a null <c>Name</c> without it: no such passkey.
    /// </summary>
    public async Task<(string? Name, bool Last)> DeleteUnlessLastWayAsync(Guid userId, Guid id, bool secondFactorOptional, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        bool wayWithoutPasskey;
        await using (var person = conn.Cmd(tx, "select password_hash <> '' and (not no_totp or $2) from users where id = $1 for update", userId, secondFactorOptional))
            if (await person.ExecuteScalarAsync(ct) is not bool way) return (null, false); else wayWithoutPasskey = way;
        long count;
        await using (var c = conn.Cmd(tx, "select count(*) from passkeys where user_id = $1", userId)) count = (long)(await c.ExecuteScalarAsync(ct))!;
        if (count <= 1 && !wayWithoutPasskey) return (null, true);
        string? name;
        await using (var del = conn.Cmd(tx, "delete from passkeys where id = $1 and user_id = $2 returning name", id, userId)) name = await del.ExecuteScalarAsync(ct) as string;
        await tx.CommitAsync(ct);
        return (name, false);
    }

    public async Task<string?> DeleteAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        await db.ScalarAsync<string>("delete from passkeys where id = $1 and user_id = $2 returning name", ct, id, userId);

    // ---- challenges ----

    /// <summary>
    /// Stores a challenge (only its hash) and removes the ones that ran out. A new challenge of a sign-in pushes out the oldest when the limit of its address (<paramref name="ip"/>) or of all is reached; it is never refused. A registration is bound to the person and the session that asked (<paramref name="userId"/>, <paramref name="sessionId"/>).
    /// </summary>
    public async Task IssueChallengeAsync(byte[] hash, string purpose, Guid? userId, Guid? sessionId, string? ip, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecAsync(null, "delete from passkey_challenges where expires_at < $1", ct, now);
        if (purpose == PasskeyRules.Login)
        {
            // keep the newest ones: the limit minus one stays, so there is room for the new one
            await conn.ExecAsync(null, "delete from passkey_challenges where hash in (select hash from passkey_challenges where purpose = 'login' and ip is not distinct from $1 order by expires_at desc, hash offset $2)", ct, ip, PasskeyRules.MaxOpenLoginChallengesPerAddress - 1);
            await conn.ExecAsync(null, "delete from passkey_challenges where hash in (select hash from passkey_challenges where purpose = 'login' order by expires_at desc, hash offset $1)", ct, PasskeyRules.MaxOpenLoginChallenges - 1);
        }
        await conn.ExecAsync(null, "insert into passkey_challenges (hash, purpose, user_id, session_id, ip, expires_at) values ($1, $2, $3, $4, $5, $6)", ct, hash, purpose, userId, sessionId, ip, now + PasskeyRules.ChallengeLifetime);
    }

    /// <summary>
    /// The challenge of the passkey that finishes an invitation (decision 788): bound to the invited person and to no session. One is open per person at a time, so a visitor with a link cannot fill the table; the ones that ran out go as with any challenge.
    /// </summary>
    public async Task IssueInviteChallengeAsync(byte[] hash, Guid userId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecAsync(null, "delete from passkey_challenges where expires_at < $1 or (user_id = $2 and session_id is null and purpose = 'register')", ct, now, userId);
        await conn.ExecAsync(null, "insert into passkey_challenges (hash, purpose, user_id, session_id, ip, expires_at) values ($1, 'register', $2, null, null, $3)", ct, hash, userId, now + PasskeyRules.ChallengeLifetime);
    }

    /// <summary>Uses a challenge up. Null when there is none (any more), it was used, or it ran out; after this it is gone in every case.</summary>
    public async Task<PasskeyChallengeRow?> TakeChallengeAsync(byte[] hash, DateTimeOffset now, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync("delete from passkey_challenges where hash = $1 returning purpose, user_id, session_id, expires_at",
            r => (Row: new PasskeyChallengeRow(r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetGuid(2)), Until: r.Time(3)), ct, hash);
        return rows.Count == 1 && rows[0].Until >= now ? rows[0].Row : null;
    }
}
