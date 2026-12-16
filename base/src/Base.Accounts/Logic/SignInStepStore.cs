using System.Security.Cryptography;
using System.Text;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The pending second step of a sign-in (the table <c>sign_in_steps</c>, migration 024, AUTH-06, AUTH-08, decision 417). Of the token (256 random bits, in the person's cookie) only the SHA-256 is stored, with the person whose password was right, the address that gave
/// it and the number of codes tried. A step lives <see cref="Lifetime"/> and allows <see cref="MaxTries"/> codes; it is deleted when it is used (<c>delete ... returning</c>), so it works once. Every statement names the person or the hash (DATA-03).
/// A step has a purpose (migration 027): <see cref="Code"/> (the second step of a sign-in) or <see cref="Setup"/> (the authenticator of an imported person, decision 757, which lives <see cref="SetupLifetime"/>); a token works for its own purpose only.
/// </summary>
public sealed class SignInStepStore(NpgsqlDataSource db)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public const int MaxTries = 5;

    public const string Code = "code", Setup = "setup";

    /// <summary>The setup of the authenticator takes longer than typing a code: the app is installed, the key scanned, the recovery codes kept.</summary>
    public static readonly TimeSpan SetupLifetime = TimeSpan.FromMinutes(15);

    /// <summary>At most so many open steps of one person; a new one pushes the oldest out (nobody is refused).</summary>
    public const int MaxOpenPerPerson = 5;

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>Makes a step for a person whose password was right and gives its token (the only place it stands). Removes the steps that ran out and the person's older ones from the same address.</summary>
    public async Task<string> IssueAsync(Guid userId, string ip, DateTimeOffset now, CancellationToken ct = default, string purpose = Code)
    {
        var token = SessionTokens.New();
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecAsync(null, "delete from sign_in_steps where expires_at < $1", ct, now);
        await conn.ExecAsync(null, "delete from sign_in_steps where user_id = $1 and ip = $2", ct, userId, ip);
        await conn.ExecAsync(null, "delete from sign_in_steps where hash in (select hash from sign_in_steps where user_id = $1 order by expires_at desc, hash offset $2)", ct, userId, MaxOpenPerPerson - 1);
        await conn.ExecAsync(null, "insert into sign_in_steps (hash, user_id, ip, expires_at, purpose) values ($1, $2, $3, $4, $5)", ct, Hash(token), userId, ip, now + (purpose == Setup ? SetupLifetime : Lifetime), purpose);
        return token;
    }

    /// <summary>Whether the token names an open step of this address (nothing is changed or counted); the page of the second step asks it before it shows the field.</summary>
    public async Task<bool> IsOpenAsync(string token, string ip, DateTimeOffset now, CancellationToken ct = default, string purpose = Code)
    {
        var rows = await db.QueryAsync("select expires_at from sign_in_steps where hash = $1 and ip = $2 and tries < $3 and purpose = $4", r => r.Time(0), ct, Hash(token), ip, MaxTries, purpose);
        return rows.Count == 1 && rows[0] >= now;
    }

    /// <summary>
    /// Counts one code on the step and gives the person it belongs to with the number of codes tried so far (the one now included), or null when there is no such step, it ran out, it was begun from another address, or its tries are used (a step in that state is deleted, except for another address,
    /// which must not end the step of the person who made it). The count is made BEFORE the code is checked, in one statement, so two requests at once cannot get more tries than the step has.
    /// </summary>
    public async Task<(Guid User, int Tries)?> TryAsync(string token, string ip, DateTimeOffset now, CancellationToken ct = default, string purpose = Code)
    {
        var hash = Hash(token);
        var rows = await db.QueryAsync("update sign_in_steps set tries = tries + 1 where hash = $1 and ip = $2 and purpose = $3 returning user_id, tries, expires_at", r => (User: r.GetGuid(0), Tries: r.GetInt32(1), Until: r.Time(2)), ct, hash, ip, purpose);
        if (rows.Count != 1) return null;
        var (user, tries, until) = rows[0];
        if (until < now || tries > MaxTries) { await DropAsync(hash, ct); return null; }
        return (user, tries);
    }

    /// <summary>Uses the step up (after a right code). False when it is gone already, so a second request with the same cookie signs nobody in.</summary>
    public async Task<bool> UseAsync(string token, string ip, DateTimeOffset now, CancellationToken ct = default, string purpose = Code)
    {
        var rows = await db.QueryAsync("delete from sign_in_steps where hash = $1 and ip = $2 and purpose = $3 returning expires_at", r => r.Time(0), ct, Hash(token), ip, purpose);
        return rows.Count == 1 && rows[0] >= now;
    }

    /// <summary>Whether the person has a step of this purpose that can still be used (not run out, tries left), from any address.</summary>
    public async Task<bool> HasOpenAsync(Guid userId, string purpose, DateTimeOffset now, CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select exists (select 1 from sign_in_steps where user_id = $1 and purpose = $2 and expires_at >= $3 and tries < $4)", ct, userId, purpose, now, MaxTries);

    /// <summary>Ends the step (its tries are used, or the person went another way).</summary>
    public Task DropAsync(byte[] hash, CancellationToken ct = default) => db.ExecAsync("delete from sign_in_steps where hash = $1", ct, hash);

    public Task DropAsync(string token, CancellationToken ct = default) => DropAsync(Hash(token), ct);

    /// <summary>Removes the steps that ran out (the purge worker, every hour).</summary>
    public Task<int> PurgeAsync(CancellationToken ct = default) => db.ExecAsync("delete from sign_in_steps where expires_at < now()", ct);
}
