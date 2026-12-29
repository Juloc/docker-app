using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>What a sign-in through the hub left behind while it waits for one press (migration 039). <see cref="UserId"/> is the account the question named last; with <see cref="Connect"/> it is the account that asked from its own settings.</summary>
public sealed record HubPending(string Sub, string Sid, string Role, string Name, string? Hint, DateTimeOffset? AuthTime, Guid? UserId, bool Connect, bool HaveAccount, string? Back, string Issuer, IReadOnlyDictionary<string, string>? Look = null)
{
    public HubIdentity Identity => new(Sub, Sid, Name, Role, Hint, AuthTime, Look);
}

/// <summary>
/// The pending rows of the sign-in through the hub. The value of the browser's cookie is 256 random bits and only its SHA-256 is stored, so the row is bound to the browser that began the flow and the table cannot be used to sign in.
/// A row lives ten minutes and is used once (<see cref="TakeAsync(string?, CancellationToken)"/> deletes it in the statement that reads it); the ID token in it is sealed.
/// </summary>
public sealed class HubJoinStore(NpgsqlDataSource db, SecretBox box, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private const string Columns = "id, sub, sid, role, name, hint, auth_time, user_id, connect, have_account, back, issuer, look::text";

    private static bool Fits(string? value) => value is { Length: > 0 and <= 100 };

    /// <summary>A new row and the value for the browser's cookie. <paramref name="issuer"/> is the address of the hub that vouched.</summary>
    public async Task<string> CreateAsync(HubIdentity who, string issuer, string name, Guid? connect, string? back, CancellationToken ct = default)
    {
        var id = Ids.New();
        var token = SessionTokens.New();
        var now = clock.GetUtcNow();
        await db.ExecAsync("delete from hub_joins where expires_at < $1", ct, now);
        await db.ExecAsync("insert into hub_joins (id, token_hash, sub, sid, role, name, hint, auth_time, user_id, connect, back, expires_at, issuer, look) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, case when $14::text[] is null then null else jsonb_object($14::text[], $15::text[]) end)", ct,
            id, SessionTokens.Hash(token), who.Sub, who.Sid, who.Role, name, who.Hint is null ? null : Convert.ToBase64String(box.Encrypt(who.Hint, id)), who.AuthTime, connect, connect is not null, back, now + Lifetime, issuer,
            (object?)who.Look?.Keys.ToArray() ?? DBNull.Value, (object?)who.Look?.Values.ToArray() ?? DBNull.Value);
        return token;
    }

    private static Dictionary<string, string>? ReadLook(string? json)
    {
        if (json is null) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
    }

    private HubPending Read(NpgsqlDataReader r) =>
        new(r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.TextOrNull(5) is { } hint ? box.Decrypt(Convert.FromBase64String(hint), r.GetGuid(0)) : null,
            r.IsDBNull(6) ? null : r.Time(6), r.IsDBNull(7) ? null : r.GetGuid(7), r.GetBoolean(8), r.GetBoolean(9), r.TextOrNull(10), r.GetString(11), ReadLook(r.TextOrNull(12)));

    /// <summary>The row of this cookie, or null when there is none, it is used, it ran out, or the app is connected to another hub now. Takes nothing.</summary>
    public async Task<HubPending?> FindAsync(string? token, CancellationToken ct = default) =>
        !Fits(token) ? null : await db.FirstAsync($"select {Columns} from hub_joins where token_hash = $1 and expires_at >= $2 and issuer = {UserStore.CurrentHubSql}", Read, ct, SessionTokens.Hash(token!), clock.GetUtcNow());

    /// <summary>Takes the row (it is gone afterwards, whatever follows), or null as <see cref="FindAsync"/>.</summary>
    public async Task<HubPending?> TakeAsync(string? token, CancellationToken ct = default) =>
        !Fits(token) ? null : await db.FirstAsync($"delete from hub_joins where token_hash = $1 and expires_at >= $2 and issuer = {UserStore.CurrentHubSql} returning {Columns}", Read, ct, SessionTokens.Hash(token!), clock.GetUtcNow());

    /// <summary>The same inside a transaction of the caller: a second take of the same row waits for this one and then finds nothing.</summary>
    internal async Task<HubPending?> TakeAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string? token, CancellationToken ct)
    {
        if (!Fits(token)) return null;
        await using var cmd = conn.Cmd(tx, $"delete from hub_joins where token_hash = $1 and expires_at >= $2 and issuer = {UserStore.CurrentHubSql} returning {Columns}", SessionTokens.Hash(token!), clock.GetUtcNow());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    /// <summary>The account the question names now. Never for a row that a person began from their own settings.</summary>
    public Task BindAsync(string token, Guid userId, CancellationToken ct = default) =>
        db.ExecAsync("update hub_joins set user_id = $2 where token_hash = $1 and not connect", ct, SessionTokens.Hash(token), userId);

    /// <summary>The person said they have an account here, or asked for another one: no account is bound any more, and nobody new is made for this row.</summary>
    public Task DeclareAccountAsync(string? token, CancellationToken ct = default) =>
        !Fits(token) ? Task.CompletedTask : db.ExecAsync("update hub_joins set have_account = true, connect = false, user_id = null where token_hash = $1", ct, SessionTokens.Hash(token!));

    /// <summary>A single-use code that hands the row from a frame to a window of its own; it replaces an older one. Null when the row is gone.</summary>
    public async Task<string?> IssueWindowAsync(string? token, CancellationToken ct = default)
    {
        if (!Fits(token)) return null;
        var code = SessionTokens.New();
        return await db.ExecAsync("update hub_joins set window_hash = $2 where token_hash = $1 and expires_at >= $3", ct, SessionTokens.Hash(token!), SessionTokens.Hash(code), clock.GetUtcNow()) == 1 ? code : null;
    }

    /// <summary>
    /// Takes the hand-over code (once) for the row of THIS browser's cookie: the person has an account, and after the press the window goes on to <paramref name="back"/> (null: where the row already leads).
    /// </summary>
    public async Task<bool> RedeemWindowAsync(string? token, string? code, string? back, CancellationToken ct = default) =>
        Fits(token) && Fits(code)
        && await db.ExecAsync("update hub_joins set window_hash = null, have_account = true, connect = false, user_id = null, back = coalesce($3, back) where token_hash = $1 and window_hash = $2 and expires_at >= $4", ct,
            SessionTokens.Hash(token!), SessionTokens.Hash(code!), back, clock.GetUtcNow()) == 1;

    public Task DropAsync(string? token, CancellationToken ct = default) =>
        !Fits(token) ? Task.CompletedTask : db.ExecAsync("delete from hub_joins where token_hash = $1", ct, SessionTokens.Hash(token!));
}
