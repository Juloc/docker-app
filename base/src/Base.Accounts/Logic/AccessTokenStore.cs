using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// Access tokens (1.3, TOOL-02, SEC-07): a person's key to the tool door. The token is 256 random bits (<see cref="SessionTokens.New"/>) behind a prefix; stored is only its SHA-256, so the table cannot be used to get in; the token is shown once, when it is made.
/// A token belongs to exactly one person and acts as that person with that person's role. It ends at a date that is required and at most <see cref="MaxDays"/> days away. Making and ending a token write inside the transaction of the service that calls
/// (a method takes a transaction and never opens one, SVC-01); the reads are statements for the request's read connection.
/// </summary>
public sealed class AccessTokenStore(NpgsqlDataSource db)
{
    /// <summary>The longest a token may live (the table says so too).</summary>
    public const int MaxDays = 365;

    /// <summary>The prefix of a token: it tells a person (and a secret scanner) what a leaked string is. It is part of what is hashed.</summary>
    public const string Prefix = "bat_";

    /// <summary>No token of ours is longer than this; a longer one is refused before anything is hashed or asked.</summary>
    public const int MaxLength = 100;

    /// <summary><c>last_used_at</c> is written at most this often.</summary>
    public const int TouchMinutes = 1;

    /// <summary>At most this many rows in a list (an installation has a handful of tokens).</summary>
    public const int ListLimit = 200;

    /// <summary>A token that ended (ran out or was revoked) stays in the list this many days, then it goes.</summary>
    public const int KeepEndedDays = 90;

    /// <summary>At most this many live keys of one scope a person gives themself (<see cref="CreateOwnKey"/>).</summary>
    public const int OwnLimit = 10;

    /// <summary>A new token: the prefix and 256 random bits, URL-safe.</summary>
    public static string NewToken() => Prefix + SessionTokens.New();

    /// <summary>The SHA-256 of a token, as stored (the same hash as a session's).</summary>
    public static string Hash(string token) => SessionTokens.Hash(token);

    /// <summary>
    /// The stored hash of a key of a scope (decision 1088): for an app's own scope the scope stands in the input (<c>drive:</c> and the key), so a program that knows no scopes and compares the hash of the bare key never finds one and never takes it for a tool token.
    /// </summary>
    public static string Hash(string token, string scope) => Hash(scope == TokenScope.Tools ? token : scope + ":" + token);

    /// <summary>Ends every key of an app's own scope a person has, never a tool token: what a new password, a new authenticator and "sign out all others" do, in their own transaction.</summary>
    internal const string EndScopedSql = "update access_tokens set revoked_at = now() where user_id = $1 and scope <> 'tools' and revoked_at is null";

    /// <summary>Ends every key a person has, tool tokens too: the box "Also end all keys" of a new password and of "sign out all others".</summary>
    internal const string EndAllSql = "update access_tokens set revoked_at = now() where user_id = $1 and revoked_at is null";

    /// <summary>Whether a string could be a token of ours at all (no database is asked for one that cannot).</summary>
    public static bool LooksLikeToken(string? token) => token is { Length: > 8 and <= MaxLength } && token.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The one condition on the person that makes a token usable: the same as a session's (<see cref="SessionStore.Valid"/>), alias <c>u</c>: active, not ended at the hub, and set up or of the hub.</summary>
    internal const string PersonUsable = "u.state = 'active' and u.hub_ended_at is null and (u.totp_confirmed or u.outside or u.hub_linked)";

    // the first parameter says whether the caller sees everybody's (an administrator); the second is the caller
    internal const string ListSql = """
        select t.id, t.user_id, u.name, t.name, t.read_only, t.created_at, cb.name, t.expires_at, t.last_used_at, t.revoked_at,
               case when t.revoked_at is not null then 'revoked' when t.expires_at <= now() then 'expired' else 'active' end, t.scope
        from access_tokens t join users u on u.id = t.user_id left join users cb on cb.id = t.created_by
        where $1 or t.user_id = $2
        order by (t.revoked_at is null and t.expires_at > now()) desc, t.created_at desc
        limit 200
        """;

    internal static AccessTokenRow ReadRow(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.Time(5), r.TextOrNull(6), r.Time(7), r.IsDBNull(8) ? null : r.Time(8), r.IsDBNull(9) ? null : r.Time(9), r.GetString(10), r.GetString(11));

    /// <summary>
    /// Makes a token for a person inside the caller's transaction and returns it (the only time it exists in clear). The person is read with a share lock, so one who is blocked or deleted at the same moment cannot be given a token; null when there is
    /// no such active person.
    /// </summary>
    public async Task<AccessTokenCreated?> CreateAsync(SqlTx tx, Guid creator, Guid person, string name, int days, bool readOnly, DateTimeOffset now, CancellationToken ct, string scope = TokenScope.Tools)
    {
        var names = await tx.QueryAsync($"select u.name from users u where u.id = $1 and {PersonUsable} for share of u", static r => r.GetString(0), ct, person);
        if (names.Count != 1) return null;
        var token = NewToken();
        var id = Ids.New();
        var expires = now.AddDays(days);
        await tx.ExecAsync("insert into access_tokens (id, user_id, name, hash, read_only, created_at, created_by, expires_at, scope) values ($1, $2, $3, $4, $5, $6, $7, $8, $9)", ct, id, person, name, Hash(token, scope), readOnly, now, creator, expires, scope);
        return new AccessTokenCreated(id, token, name, expires, readOnly, names[0]);
    }

    /// <summary>
    /// Takes a token back inside the caller's transaction: it stops at once and stays in the list as revoked. <paramref name="everybody"/> (an administrator) reaches any token, anyone else only their own. Null when there is no such live token for the
    /// caller (an id of another person's token is "not found" for them, as an id that does not exist).
    /// </summary>
    public async Task<(string Name, string PersonName, Guid PersonId)?> RevokeAsync(SqlTx tx, Guid id, bool everybody, Guid caller, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await tx.QueryAsync(
            "update access_tokens t set revoked_at = $2 where t.id = $1 and t.revoked_at is null and ($3 or t.user_id = $4) returning t.name, (select name from users where id = t.user_id), t.user_id",
            static r => (Name: r.GetString(0), PersonName: r.GetString(1), PersonId: r.GetGuid(2)), ct, id, now, everybody, caller);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>
    /// How many live keys of a scope a person has, inside the transaction that may make one more: it first takes a lock of that person and scope until the commit, so two requests at once cannot both pass the limit.
    /// </summary>
    public async Task<long> LockOwnAsync(SqlTx tx, Guid person, string scope, CancellationToken ct)
    {
        await tx.ExecAsync("select pg_advisory_xact_lock(hashtextextended('token:' || $1::text || ':' || $2, 0))", ct, person, scope);
        return (await tx.QueryAsync("select count(*) from access_tokens where user_id = $1 and scope = $2 and revoked_at is null and expires_at > now()", static r => r.GetInt64(0), ct, person, scope))[0];
    }

    internal const string OwnListSql = """
        select id, name, created_at, expires_at, last_used_at from access_tokens
        where user_id = $1 and scope = $2 and revoked_at is null and expires_at > now()
        order by created_at desc
        limit 200
        """;

    internal static OwnKey ReadOwn(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.Time(2), r.Time(3), r.IsDBNull(4) ? null : r.Time(4));

    /// <summary>Takes back one of the caller's OWN keys of an app's scope (never a tool token, never another person's); its name, or null when there is no such live one.</summary>
    public async Task<string?> RevokeOwnAsync(SqlTx tx, Guid id, Guid caller, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await tx.QueryAsync("update access_tokens set revoked_at = $3 where id = $1 and user_id = $2 and scope <> $4 and revoked_at is null returning name", static r => r.GetString(0), ct, id, caller, now, TokenScope.Tools);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>Removes tokens that ended more than <see cref="KeepEndedDays"/> days ago (the hourly purge of the accounts).</summary>
    public Task<int> PurgeAsync(CancellationToken ct = default) =>
        db.ExecAsync($"delete from access_tokens where coalesce(revoked_at, expires_at) < now() - interval '{KeepEndedDays} days' or expires_at < now() - interval '{KeepEndedDays} days'", ct);
}
