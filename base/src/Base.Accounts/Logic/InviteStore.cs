using System.Security.Cryptography;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// Invitation links (AUTH-11): 256 random bits in the link, only their SHA-256 in the table. One link per person at a time, valid for
/// <see cref="Lifetime"/>, and it works once: the row is marked used in the same step that finishes the setup.
/// </summary>
public sealed class InviteStore(NpgsqlDataSource db, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>Makes a new link for the person; older links of the same person stop working. Returns the token (shown once) and its end.</summary>
    public async Task<(string Token, DateTimeOffset ExpiresAt)> CreateAsync(Guid userId, string createdBy, CancellationToken ct = default)
    {
        var token = Ids.Token(32);
        var now = clock.GetUtcNow();
        var until = now + Lifetime;
        await db.InTransactionAsync(async (conn, tx) =>
        {
            await conn.ExecAsync(tx, "delete from invites where user_id = $1", ct, userId);
            await conn.ExecAsync(tx, "insert into invites (id, token_hash, user_id, created_by, created_at, expires_at) values ($1, $2, $3, $4, $5, $6)", ct,
                Ids.New(), SessionTokens.Hash(token), userId, createdBy, now, until);
        }, ct);
        return (token, until);
    }

    /// <summary>The open invitation for a link, or null when it is unknown, used or out of date.</summary>
    public Task<InviteRow?> FindOpenAsync(string token, CancellationToken ct = default) =>
        token.Length is 0 or > 100 ? Task.FromResult<InviteRow?>(null)
            : db.FirstAsync("select id, user_id, expires_at, created_by from invites where token_hash = $1 and used_at is null and expires_at > $2",
                r => new InviteRow(r.GetGuid(0), r.GetGuid(1), r.Time(2), r.GetString(3)), ct, SessionTokens.Hash(token), clock.GetUtcNow());

    /// <summary>Finishes the setup of an invited person: marks the link used and makes the person active, in one step. False when somebody was faster.</summary>
    public async Task<bool> RedeemAsync(InviteRow invite, long totpStep, CancellationToken ct = default) =>
        (await RedeemAsync(invite, totpStep, null, ct)).Value;

    /// <summary>
    /// The same, with the app's hook run inside the transaction after the person became active (decision 401): an error it returns undoes the redeeming and is the result's error; a throw undoes it (the transaction is not committed) and goes on as it is. The value is false when somebody was faster.
    /// </summary>
    public Task<Result<bool>> RedeemAsync(InviteRow invite, long totpStep, Func<SqlTx, ValueTask<Error?>>? inside, CancellationToken ct = default) =>
        RedeemCoreAsync(invite, async (conn, tx) => await conn.ExecAsync(tx, "update users set state = 'active', totp_confirmed = true, totp_last_step = $2 where id = $1 and state = 'invited'", ct, invite.UserId, totpStep) == 1, inside, ct);

    /// <summary>
    /// The person leaves the authenticator for later (<c>BaseAppOptions.SecondFactor</c> is Optional, decision 789): the link is used up and the person is active WITHOUT an authenticator (<c>no_totp</c>; the password was set in step 1, the recovery codes shown there go, because nothing is
    /// set up for them). The same transaction and hook as <see cref="RedeemAsync(InviteRow, long, Func{SqlTx, ValueTask{Error?}}?, CancellationToken)"/>.
    /// </summary>
    public Task<Result<bool>> RedeemWithoutAuthenticatorAsync(InviteRow invite, Func<SqlTx, ValueTask<Error?>>? inside, CancellationToken ct = default) =>
        RedeemCoreAsync(invite, async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, "update users set state = 'active', totp_confirmed = true, no_totp = true, totp_last_step = 0 where id = $1 and state = 'invited' and password_hash <> ''", ct, invite.UserId) != 1) return false;
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, invite.UserId);
            return true;
        }, inside, ct);

    /// <summary>
    /// The person made a passkey with the invitation (decision 788, AUTH-11, AUTH-17): in ONE transaction the link is used up, the person is active without an authenticator (<c>no_totp</c>; the passkey is the way in, a password stays whatever step 1 may have set, none otherwise),
    /// the passkey is stored and the recovery codes (their hashes) are made. A transaction that fails leaves the link open. False when somebody was faster or the credential id was taken in the meantime.
    /// </summary>
    public Task<Result<bool>> RedeemWithPasskeyAsync(InviteRow invite, PasskeyNew key, string name, IEnumerable<string> recoveryHashes, DateTimeOffset now, Func<SqlTx, ValueTask<Error?>>? inside, CancellationToken ct = default) =>
        RedeemCoreAsync(invite, async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, "update users set state = 'active', totp_confirmed = true, no_totp = true, totp_last_step = 0 where id = $1 and state = 'invited'", ct, invite.UserId) != 1) return false;
            await conn.ExecAsync(tx, "delete from recovery_codes where user_id = $1", ct, invite.UserId);
            await UserStore.InsertRecoveryAsync(conn, tx, invite.UserId, recoveryHashes, ct);
            return await PasskeyStore.InsertAsync(conn, tx, invite.UserId, name, key, now, ct) is not null;
        }, inside, ct);

    /// <summary>One transaction: the link is used up, the person is made active by <paramref name="activate"/> and the hook runs. Whatever says "somebody was faster" or fails rolls the whole step back, so a link is never burnt without a person that is active.</summary>
    private async Task<Result<bool>> RedeemCoreAsync(InviteRow invite, Func<NpgsqlConnection, NpgsqlTransaction, Task<bool>> activate, Func<SqlTx, ValueTask<Error?>>? inside, CancellationToken ct)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        if (await conn.ExecAsync(tx, "update invites set used_at = $2 where id = $1 and used_at is null and expires_at > $2", ct, invite.Id, clock.GetUtcNow()) != 1 || !await activate(conn, tx))
        {
            await tx.RollbackAsync(CancellationToken.None);
            return false;
        }
        if (inside is not null && await inside(SqlTx.Over(conn, tx)) is { } refused)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return refused;
        }
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>How many invitations a person made are still open (not used, not out of date): a member's few at a time (decision 401).</summary>
    public async Task<int> CountOpenByAsync(string createdBy, CancellationToken ct = default) =>
        (int)await db.ScalarAsync<long>("select count(*) from invites i join users u on u.id = i.user_id where i.created_by = $1 and i.used_at is null and i.expires_at > $2 and u.state = 'invited'", ct, createdBy, clock.GetUtcNow());

    public async Task<DateTimeOffset?> OpenUntilAsync(Guid userId, CancellationToken ct = default) =>
        (await db.QueryAsync("select expires_at from invites where user_id = $1 and used_at is null and expires_at > $2", r => (DateTimeOffset?)r.Time(0), ct, userId, clock.GetUtcNow())).FirstOrDefault();
}
