using Base.Data;
using Base.Service;
using Npgsql;

namespace Base.Accounts;

/// <summary>What the reader of a bearer token found (<see cref="TokenCallerReader.ReadBearerAsync"/>).</summary>
public enum BearerOutcome
{
    /// <summary>The request carries no bearer token at all (no header, or another scheme): nothing was tried and nothing is counted.</summary>
    NoCredentials,

    /// <summary>A right token of a person who may use it: <see cref="BearerRead.Caller"/> is set.</summary>
    Accepted,

    /// <summary>A token that is wrong, unknown, revoked, past its end date, or of a person who is blocked or gone: 401, and counted against the address.</summary>
    Refused,

    /// <summary>Like <see cref="Refused"/>, and this address has failed so often that it is told to wait (429 with <see cref="BearerRead.WaitSeconds"/>); a RIGHT token is never answered this way.</summary>
    Locked,
}

/// <param name="Caller">The caller when the token is right, else null.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="WaitSeconds">With <see cref="BearerOutcome.Locked"/>: how long the address waits.</param>
public readonly record struct BearerRead(Caller? Caller, BearerOutcome Outcome, int WaitSeconds = 0);

/// <summary>
/// The second reader beside the session reader (1.3, SEC-07, TOOL-02): makes a <see cref="Caller"/> from an access token, for the tool door that comes in the next slice. It is NOT the registered <see cref="ICallerReader"/> (that is the session's);
/// no page and no service endpoint uses it, so a bearer token never opens a page and a cookie never opens the tool door.
/// <para>
/// The token is found by its hash. It counts only while it is not revoked and not past its end date and its person is active and set up (the condition of a session); the caller is that one person with their role, <see cref="Via.Token"/>, the token's name as the
/// client, and <see cref="Caller.ReadOnly"/> as the token says. It is never confirmed (<see cref="Caller.ConfirmedAt"/> stays null), so a service with a step-up refuses it. <c>last_used_at</c> is written at most once a minute.
/// </para>
/// <para>
/// Wrong tokens are counted per address like a failed sign-in (<see cref="LoginLimiter"/>, the "ip:" policy, its own key), and only failures are ever locked: a right token is looked up and accepted whatever the address has failed before. With 256 random bits
/// a wrong token is never a guess that could succeed; the count keeps one address from filling the history and the database with them, and tells the door to answer 429.
/// </para>
/// </summary>
public sealed class TokenCallerReader(NpgsqlDataSource write, LoginLimiter limiter) : ICallerReader
{
    private const string Root = "{}";   // the path of a jsonb scalar itself: #>> '{}' gives a stored string as plain text

    private static readonly string CallerSql = $"""
        select t.id, u.id, coalesce(u.roles[1], ''), u.name, t.name, t.read_only,
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'lang'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'zone'),
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'zone_device'),
               t.last_used_at is null or t.last_used_at < now() - interval '{AccessTokenStore.TouchMinutes} minutes',
               (select value #>> '{Root}' from person_settings where user_id = u.id and key = 'ai.tools')
        from access_tokens t join users u on u.id = t.user_id
        where t.hash = $1 and t.scope = $2 and t.revoked_at is null and t.expires_at > now() and {AccessTokenStore.PersonUsable}
        """;

    // for share: a person who is blocked, changed or deleted at the same moment, or a token that is revoked at the same moment, waits for this transaction (or we see the change), so the check cannot go stale before the commit (AUTH-12)
    private static readonly string HoldsSql = $"""
        select 1 from access_tokens t join users u on u.id = t.user_id
        where t.id = $1 and t.user_id = $3 and t.scope = $4 and coalesce(u.roles[1], '') = $2 and t.revoked_at is null and t.expires_at > now() and {AccessTokenStore.PersonUsable}
        for share of t, u
        """;

    /// <summary>The key of the wrong-token count of an address: it begins with <c>ip:</c> (the generous policy) and has its own name, so it never shares a count with a sign-in.</summary>
    public static string LimitKey(string clientKey) => "ip:token:" + clientKey;

    /// <summary>The check inside a write's transaction (AUTH-12) for a caller that came with a token: it still holds and the person still has the role the call started with. Used by the session gate for <see cref="Via.Token"/>.</summary>
    internal static async ValueTask<bool> HoldsAsync(SqlTx tx, Caller caller, CancellationToken ct) =>
        (await tx.QueryAsync(HoldsSql, static r => r.GetInt32(0), ct, caller.SessionId, caller.Role, caller.UserId, caller.TokenScope ?? TokenScope.Tools)).Count == 1;

    /// <summary>
    /// The caller of a token. <paramref name="token"/> is the token itself (without <c>Bearer </c>). A string that cannot be a token of ours is answered without asking the database. This does not count failures: <see cref="ReadBearerAsync"/> does.
    /// </summary>
    public ValueTask<CallerRead> ReadAsync(SqlScope sql, string token, bool renew, CancellationToken ct) => ReadScopeAsync(sql, token, TokenScope.Tools, ct);

    // a key of another scope is not found, exactly as one that does not exist (decision 1088)
    private async ValueTask<CallerRead> ReadScopeAsync(SqlScope sql, string token, string scope, CancellationToken ct)
    {
        if (!AccessTokenStore.LooksLikeToken(token)) return default;
        var rows = await sql.QueryAsync(CallerSql, Read, ct, AccessTokenStore.Hash(token, scope), scope);
        if (rows.Count != 1) return default;
        var (caller, touch) = rows[0];
        if (scope != TokenScope.Tools) caller = caller with { TokenScope = scope };
        if (touch) await write.ExecAsync($"update access_tokens set last_used_at = now() where id = $1 and (last_used_at is null or last_used_at < now() - interval '{AccessTokenStore.TouchMinutes} minutes')", ct, caller.SessionId);
        return new CallerRead(caller, null);
    }

    private static (Caller Caller, bool Touch) Read(NpgsqlDataReader r) =>
        (new Caller(UserId: r.GetGuid(1), Role: r.GetString(2), Name: r.GetString(3), Language: r.TextOrNull(6) ?? Caller.DefaultLanguage, Theme: Caller.DefaultTheme, Accent: null,
            SessionId: r.GetGuid(0), FormToken: "", ViaHub: false, ConfirmedAt: null, Zone: r.TextOrNull(7) ?? Zones.Device, DeviceZone: r.TextOrNull(8),
            Via: Via.Token, Client: r.GetString(4), Approved: false, ReadOnly: r.GetBoolean(5)) { AiTools = r.TextOrNull(10) },
         r.GetBoolean(9));

    /// <summary>
    /// The caller of an <c>Authorization</c> header, with the count of wrong tokens per address (<paramref name="clientKey"/> is <see cref="ClientAddress.Key"/> of the request's address). Only the scheme <c>Bearer</c> is ours; anything else is
    /// <see cref="BearerOutcome.NoCredentials"/>. A wrong token is counted and then, once the address has failed too often, answered <see cref="BearerOutcome.Locked"/> instead of <see cref="BearerOutcome.Refused"/>; a right token is accepted always.
    /// </summary>
    public async ValueTask<BearerRead> ReadBearerAsync(SqlScope sql, string? authorization, string clientKey, CancellationToken ct)
    {
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return new BearerRead(null, BearerOutcome.NoCredentials);
        return await JudgeAsync(sql, authorization["Bearer ".Length..].Trim(), TokenScope.Tools, clientKey, ct);
    }

    /// <summary>The longest <c>Authorization</c> header a door with keys of its own looks into (a key is at most <see cref="AccessTokenStore.MaxLength"/>; the rest is room for a user name).</summary>
    public const int MaxBasicHeader = 1024;

    /// <summary>
    /// The same for a door of an app's own scope (decision 1088): <c>Bearer &lt;key&gt;</c>, or <c>Basic</c> with any user name and the key as the password (a WebDAV client can send nothing else). Never for <see cref="TokenScope.Tools"/>: the tool door takes a Bearer only.
    /// Wrong ones are counted with the wrong Bearer tokens of the address.
    /// </summary>
    public async ValueTask<BearerRead> ReadKeyAsync(SqlScope sql, string? authorization, string scope, string clientKey, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(scope) || scope == TokenScope.Tools) throw new ArgumentException("A door with keys of its own names a scope of the app, not the tool door's.", nameof(scope));
        if (authorization is not null && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return await JudgeAsync(sql, authorization["Bearer ".Length..].Trim(), scope, clientKey, ct);
        if (authorization is null || !authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return new BearerRead(null, BearerOutcome.NoCredentials);
        return await JudgeAsync(sql, PasswordOf(authorization), scope, clientKey, ct);
    }

    // the password of a Basic header, or nothing (which is judged like a wrong key) for one that is too long or not of that form
    private static string PasswordOf(string authorization)
    {
        if (authorization.Length > MaxBasicHeader) return "";
        var bytes = new byte[MaxBasicHeader];
        if (!Convert.TryFromBase64String(authorization["Basic ".Length..].Trim(), bytes, out var length)) return "";
        var pair = System.Text.Encoding.UTF8.GetString(bytes, 0, length);
        var colon = pair.IndexOf(':');
        return colon < 0 ? "" : pair[(colon + 1)..];
    }

    private async ValueTask<BearerRead> JudgeAsync(SqlScope sql, string token, string scope, string clientKey, CancellationToken ct)
    {
        var key = LimitKey(clientKey);
        if (token.Length > 0 && (await ReadScopeAsync(sql, token, scope, ct)).Caller is { } caller) return new BearerRead(caller, BearerOutcome.Accepted);
        limiter.Fail(key);
        var wait = limiter.WaitSeconds(key);
        return wait > 0 ? new BearerRead(null, BearerOutcome.Locked, wait) : new BearerRead(null, BearerOutcome.Refused);
    }
}
