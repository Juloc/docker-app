using System.Security.Cryptography;
using System.Text;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>The waits and hashes of the outside accounts, as pure functions so a test can check them without a clock or a database.</summary>
public static class OutsideRules
{
    /// <summary>A flow lives ten minutes and is used once.</summary>
    public static readonly TimeSpan FlowLifetime = TimeSpan.FromMinutes(10);

    /// <summary>A token that the provider never answered for is dropped after a week (a provider expires unused tokens too).</summary>
    public static readonly TimeSpan RevokeKeep = TimeSpan.FromDays(7);

    /// <summary>How long a queued token waits while it cannot be told whether it is on the hub's client (decision 892).</summary>
    public static readonly TimeSpan HubWait = TimeSpan.FromMinutes(5);

    /// <summary>A second 401 within this time of the first, on the token made after it, ends the connection (<c>needs_reconnect</c>).</summary>
    public static readonly TimeSpan SecondRejection = TimeSpan.FromMinutes(10);

    /// <summary>The wait before the next try of a revoke after <paramref name="attempts"/> failed ones: a minute, doubling up to an hour.</summary>
    public static TimeSpan Backoff(int attempts) =>
        attempts <= 1 ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(Math.Min(60, 1L << Math.Min(attempts - 1, 6)));

    /// <summary>The hash of a session id the flow is bound to (never the cookie value): only the session that began a connect may finish it.</summary>
    public static string SessionHash(Guid sessionId) => ConnectRules.Hash("outside-session:" + sessionId.ToString("D"));

    /// <summary>The hash a state is stored by (256 random bits, so a fast hash is enough).</summary>
    public static string StateHash(string state) => ConnectRules.Hash(state);

    /// <summary>True only when the scopes the provider granted are exactly the ones asked for (as sets): more is refused and revoked, less cannot do what the app needs.</summary>
    public static bool ScopesMatch(string granted, IEnumerable<string> asked) =>
        granted.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal).SetEquals(asked);
}

/// <summary>
/// The tables of the outside accounts (migration 013, decision 367; several accounts per person: migration 038, decision 912. Every method that names a person and a provider and no account id means the person's DEFAULT account): the installation's clients, the flows under way, the connections of the people and the queue of tokens to revoke. Every token, code, verifier and client secret enters the database only
/// sealed by the <see cref="SecretBox"/> (the key is not in the database), bound to the person's id (the client secret to its provider), so a copy of the tables opens nothing and a value moved to another person's row does not open there. A state enters
/// only as a hash. Nothing here makes a network call.
/// </summary>
public sealed class OutsideStore(NpgsqlDataSource db, SecretBox box, TimeProvider clock)
{
    /// <summary>
    /// What a sealed value is bound to (the associated data of the <see cref="SecretBox"/>): the provider, the PURPOSE of the value (<c>refresh</c>, <c>access</c>, <c>verifier</c>, <c>code</c>, <c>revoke</c>, <c>client</c>) and the person (none for a client
    /// secret), hashed to the 16 bytes the box takes. A value moved to another column, another provider or another person's row does not open (decision 367).
    /// </summary>
    public static Guid Owner(string purpose, string provider, Guid? person) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"outside:{provider}:{purpose}:{person?.ToString("D")}"))[..16]);

    private string Seal(string plain, Guid owner) => box.SealText(plain, owner);

    /// <summary>The value, or null when it cannot be opened (another key, another owner, damaged): a lost token then fails the connection and never the server.</summary>
    private string? Open(string? stored, Guid owner) => box.OpenText(stored, owner);

    // ---------- the installation's client ----------

    public async Task<OutsideClientRow?> GetClientAsync(string provider, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync("select client_id, secret_sealed from outside_clients where provider = $1", r => (Id: r.GetString(0), Sealed: r.GetString(1)), ct, provider);
        return rows.Count == 1 && Open(rows[0].Sealed, Owner("client", provider, null)) is { } secret ? new OutsideClientRow(rows[0].Id, secret) : null;
    }

    /// <summary>The id of the installation's own client of this provider, also when its secret cannot be opened; null when none is stored.</summary>
    public Task<string?> OwnClientIdAsync(string provider, CancellationToken ct = default) =>
        db.ScalarAsync<string?>("select client_id from outside_clients where provider = $1", ct, provider);

    /// <summary>Sets the client as entered by hand: the return addresses are unknown (null) then.</summary>
    public Task SetClientAsync(string provider, string clientId, string clientSecret, CancellationToken ct = default) =>
        SetClientAsync(provider, clientId, clientSecret, null, ct);

    /// <summary>Sets the client with the return addresses of the client file it came from (<c>null</c> = unknown). The guide page warns when they do not hold the app's callback.</summary>
    public Task SetClientAsync(string provider, string clientId, string clientSecret, IReadOnlyList<string>? redirectUris, CancellationToken ct = default) =>
        db.ExecAsync("""
            insert into outside_clients (provider, client_id, secret_sealed, redirect_uris) values ($1, $2, $3, $4)
            on conflict (provider) do update set client_id = $2, secret_sealed = $3, redirect_uris = $4, updated_at = now()
            """, ct, provider, clientId, Seal(clientSecret, Owner("client", provider, null)), redirectUris?.ToArray());

    /// <summary>
    /// Takes the installation's client of this provider away (decision 581), the counterpart of <see cref="SetClientAsync"/>: the client row goes, and so does everything that was made with it, in ONE statement: the open flows of the provider and
    /// every person's connection to it. A connection's token goes into the revoke queue FIRST (as in <see cref="ForgetAsync(Guid, string, CancellationToken)"/>), so the provider is still told to end the grant; the queue needs no client. Except a connection on the hub's client: it is only forgotten here. True when a client was stored.
    /// Nothing is audited here: <see cref="SetClientAsync"/> writes no history line either (the service that calls it decides).
    /// </summary>
    public async Task<bool> RemoveClientAsync(string provider, CancellationToken ct = default) =>
        (await db.QueryAsync(RemoveClientSql, r => r.GetBoolean(0), ct, provider, clock.GetUtcNow()))[0];

    /// <summary>The same inside a transaction of the caller, and it says whose connection went (the person and the account's id), so an app's own rows can go in the same transaction.</summary>
    public async Task<(bool Had, List<(Guid UserId, Guid Account)> Forgot)> RemoveClientAsync(SqlTx tx, string provider, CancellationToken ct = default)
    {
        var rows = await tx.QueryAsync(RemoveClientSql, r => (Had: r.GetBoolean(0), User: r.IsDBNull(1) ? (Guid?)null : r.GetGuid(1), Account: r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2)), ct, provider, clock.GetUtcNow());
        return (rows[0].Had, [.. rows.Where(x => x.Account is not null).Select(x => (x.User!.Value, x.Account!.Value))]);
    }

    private static readonly string RemoveClientSql = $"""
        with q as ({QueueInsert} select user_id, provider, {HeldToken}, account_label, $2, $2, {ClientOf("client_id", "$1")} from outside_accounts where provider = $1 and {HasHeldToken} and not {OnHubClient}),
             f as (delete from outside_flows where provider = $1),
             a as (delete from outside_accounts where provider = $1 returning user_id, id),
             c as (delete from outside_clients where provider = $1 returning 1)
        select exists (select 1 from c), a.user_id, a.id from (select 1) one left join a on true
        """;

    /// <summary>Whether a client that is not a stand-in's (its id does not start with <c>standin-</c>) is stored: the stand-in refuses to start then. The copy of the hub's client (<see cref="HubRow"/>) does not count: it is never used while the stand-in is on.</summary>
    public async Task<bool> HasRealClientAsync(CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select exists (select 1 from outside_clients where client_id not like 'standin-%' and provider not like '%-hub')", ct);

    // ---------- the hub's copy of the client (the client of a linked hub, kept sealed like the installation's own) ----------

    /// <summary>The row of the table <c>outside_clients</c> that holds the copy of the hub's client for this provider: its name and a dash and <c>hub</c> (<c>google-hub</c>). It is never the row of the installation's own client, which always wins; a provider of an app may not end in <c>-hub</c>.</summary>
    public static string HubRow(string provider) => provider + "-hub";

    /// <summary>Whether a row of the installation's own client of this provider exists, whether or not it can be opened (a row sealed under another key exists and is not readable: the hub's client must never stand in for it).</summary>
    public async Task<bool> HasClientAsync(string provider, CancellationToken ct = default) =>
        await db.ScalarAsync<bool>("select exists (select 1 from outside_clients where provider = $1)", ct, provider);

    /// <summary>The copy of the hub's client of this provider, only when it was fetched through this <paramref name="link"/> (sealed like the own one, bound to its own row name); null when there is none, it is of another link or it cannot be opened.</summary>
    public async Task<OutsideClientRow?> GetHubClientAsync(string provider, string link, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync("select client_id, secret_sealed from outside_clients where provider = $1 and link = $2", r => (Id: r.GetString(0), Sealed: r.GetString(1)), ct, HubRow(provider), link);
        return rows.Count == 1 && Open(rows[0].Sealed, Owner("client", HubRow(provider), null)) is { } secret ? new OutsideClientRow(rows[0].Id, secret) : null;
    }

    /// <summary>Keeps the hub's client fetched through <paramref name="link"/> (replaces the copy). Nothing else changes: no connection of a person is touched.</summary>
    public Task SetHubClientAsync(string provider, string clientId, string clientSecret, string link, CancellationToken ct = default) =>
        db.ExecAsync(SetHubClientSql, ct, HubClientArgs(provider, clientId, clientSecret, link));

    /// <summary>The same inside a transaction (decision 1060: with the right the connection gets).</summary>
    public async Task SetHubClientAsync(SqlTx tx, string provider, string clientId, string clientSecret, string link, CancellationToken ct = default) =>
        await tx.ExecAsync(SetHubClientSql, ct, HubClientArgs(provider, clientId, clientSecret, link));

    private const string SetHubClientSql = """
        insert into outside_clients (provider, client_id, secret_sealed, redirect_uris, link) values ($1, $2, $3, null, $4)
        on conflict (provider) do update set client_id = $2, secret_sealed = $3, redirect_uris = null, link = $4, updated_at = now()
        """;

    private object?[] HubClientArgs(string provider, string clientId, string clientSecret, string link) => [HubRow(provider), clientId, Seal(clientSecret, Owner("client", HubRow(provider), null)), link];

    /// <summary>Drops the copy of the hub's client; true when there was one. The own client, the flows and the connections are not touched (a connection that was made with another client id goes to needs_reconnect when its token is next asked for).</summary>
    public async Task<bool> RemoveHubClientAsync(string provider, CancellationToken ct = default) =>
        await db.ExecAsync("delete from outside_clients where provider = $1", ct, HubRow(provider)) > 0;

    /// <summary>Drops the copy of the hub's client when it was fetched through another link than <paramref name="link"/> (another hub, another key); true when one went.</summary>
    public async Task<bool> RemoveHubClientOfOtherLinkAsync(string provider, string link, CancellationToken ct = default) =>
        await db.ExecAsync("delete from outside_clients where provider = $1 and link is distinct from $2", ct, HubRow(provider), link) > 0;

    /// <summary>
    /// Moves an app from its OWN client to the hub's (decision 892, only on the administrator's press): the own client and the open flows go, nothing is revoked. A connection made with the very same client id goes on (and counts as one on the hub's client from now);
    /// one made with another is kept and marked <c>needs_reconnect</c>. False, and nothing changed, when there is no own client or the copy of the hub's client does not have <paramref name="hubClientId"/> any more.
    /// </summary>
    public async Task<bool> MoveToHubClientAsync(string provider, string hubClientId, CancellationToken ct = default) =>
        await db.ExecAsync("""
            with own as (select client_id from outside_clients where provider = $1),
                 go as (select exists (select 1 from own) and exists (select 1 from outside_clients where provider = $1 || '-hub' and client_id = $2) as yes),
                 a as (update outside_accounts x set client_id = coalesce(x.client_id, (select client_id from own)),
                         hub_client = x.hub_client or coalesce(x.client_id, (select client_id from own)) = $2,
                         state = case when coalesce(x.client_id, (select client_id from own)) = $2 then x.state else 'needs_reconnect' end,
                         state_reason = case when coalesce(x.client_id, (select client_id from own)) = $2 then x.state_reason else 'client_changed' end
                       where x.provider = $1 and (select yes from go)),
                 f as (delete from outside_flows where provider = $1 and (select yes from go))
            delete from outside_clients where provider = $1 and (select yes from go)
            """, ct, provider, hubClientId) > 0;

    // ---------- the flows ----------

    /// <summary>Starts a flow; a person's older flow of this provider and every flow that ran out go. The verifier is sealed for the person.</summary>
    public Task SaveFlowAsync(string provider, string stateHash, Guid userId, string sessionHash, string verifier, string redirectUri, CancellationToken ct = default) =>
        SaveFlowAsync(provider, stateHash, userId, sessionHash, verifier, redirectUri, null, ct);

    /// <summary>Starts a flow that remembers the id of the client its authorize step used (<paramref name="clientId"/>), so the finish can tell that the client changed meanwhile.</summary>
    public Task SaveFlowAsync(string provider, string stateHash, Guid userId, string sessionHash, string verifier, string redirectUri, string? clientId, CancellationToken ct = default) =>
        SaveFlowAsync(provider, stateHash, userId, sessionHash, verifier, redirectUri, clientId, null, null, null, ct);

    /// <summary>
    /// Starts a flow that says what it is for (decision 912): <paramref name="kind"/> (<see cref="OutsideFlowKind"/>, null: the default account's way), the account of a <see cref="OutsideFlowKind.Reconnect"/> (it must be this person's) and the scopes asked
    /// (null: the provider's own). False, and no flow, when the account is not this person's. One open flow per person and provider: an older one goes.
    /// </summary>
    public async Task<bool> SaveFlowAsync(string provider, string stateHash, Guid userId, string sessionHash, string verifier, string redirectUri, string? clientId, string? kind, Guid? accountId, string? scopes, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await db.ExecAsync("""
            with purge as (delete from outside_flows where expires_at < $7 or (user_id = $3 and provider = $2))
            insert into outside_flows (state_hash, provider, user_id, session_hash, verifier_sealed, redirect_uri, created_at, expires_at, client_id, kind, account_id, scopes)
            select $1, $2, $3, $4, $5, $6, $7::timestamptz, $8::timestamptz, $9::text, $10::text, $11::uuid, $12::text
             where $11::uuid is null or exists (select 1 from outside_accounts where id = $11::uuid and user_id = $3 and provider = $2)
            """, ct, stateHash, provider, userId, sessionHash, Seal(verifier, Owner("verifier", provider, userId)), redirectUri, now, now + OutsideRules.FlowLifetime, clientId, kind, accountId, scopes) == 1;
    }

    /// <summary>The code that came back waits in the flow until the person's own session finishes it. Only an open flow of this provider without a code takes one; true when it was taken.</summary>
    public async Task<bool> SetFlowCodeAsync(string provider, string stateHash, string code, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var user = await db.ScalarAsync<Guid?>("select user_id from outside_flows where state_hash = $1 and provider = $2 and code_sealed is null and expires_at > $3", ct, stateHash, provider, now);
        if (user is not { } id) return false;
        return await db.ExecAsync("update outside_flows set code_sealed = $2 where state_hash = $1 and code_sealed is null and expires_at > $3", ct, stateHash, Seal(code, Owner("code", provider, id)), now) == 1;
    }

    /// <summary>Spends a flow: the state of the way back is used up on its first look, whatever comes of it.</summary>
    public Task SpendFlowAsync(string stateHash, CancellationToken ct = default) =>
        db.ExecAsync("delete from outside_flows where state_hash = $1", ct, stateHash);

    /// <summary>Takes (and deletes) the person's flow of this provider that was begun by THIS session, holds a code and is younger than ten minutes. Null when there is none.</summary>
    public async Task<OutsideFlowRow?> TakeFinishableFlowAsync(Guid userId, string provider, string sessionHash, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync("""
            delete from outside_flows where state_hash = (
              select state_hash from outside_flows where user_id = $1 and provider = $2 and session_hash = $3 and code_sealed is not null and expires_at > $4 order by created_at desc limit 1)
            returning verifier_sealed, redirect_uri, code_sealed, client_id, kind, account_id, scopes
            """, r => (Verifier: r.GetString(0), Redirect: r.GetString(1), Code: r.GetString(2), ClientId: r.TextOrNull(3), Kind: r.TextOrNull(4), Account: r.IsDBNull(5) ? (Guid?)null : r.GetGuid(5), Scopes: r.TextOrNull(6)), ct, userId, provider, sessionHash, clock.GetUtcNow());
        if (rows.Count == 0) return null;
        var row = rows[0];
        return Open(row.Verifier, Owner("verifier", provider, userId)) is { } verifier && Open(row.Code, Owner("code", provider, userId)) is { } code ? new OutsideFlowRow(userId, provider, verifier, row.Redirect, code, row.ClientId) { Kind = row.Kind, AccountId = row.Account, Scopes = row.Scopes } : null;
    }

    // ---------- the connection of a person ----------

    private const string AccountColumns = "user_id, provider, account_label, refresh_sealed, access_sealed, access_expires_at, scopes, state, state_reason, connected_at, rejected_at, generation, client_id, id, is_default";

    /// <summary>Which of a person's accounts a statement means: the one with the id in parameter <paramref name="n"/>, or with a null there the default one. Always written beside the person and the provider, so an id of another person matches nothing.</summary>
    private static string Which(int n) => $"(case when ${n}::uuid is null then is_default else id = ${n}::uuid end)";

    private OutsideAccountRow ReadAccount(NpgsqlDataReader r)
    {
        var id = r.GetGuid(0);
        var provider = r.GetString(1);
        return new(id, provider, r.GetString(2), Open(r.TextOrNull(3), Owner("refresh", provider, id)), Open(r.TextOrNull(4), Owner("access", provider, id)), r.IsDBNull(5) ? null : r.Time(5), r.GetString(6), r.GetString(7), r.TextOrNull(8), r.Time(9), r.IsDBNull(10) ? null : r.Time(10), r.GetInt64(11), r.TextOrNull(12)) { Id = r.GetGuid(13), IsDefault = r.GetBoolean(14) };
    }

    /// <summary>The person's default account with its tokens opened. Server code only.</summary>
    public Task<OutsideAccountRow?> GetAsync(Guid userId, string provider, CancellationToken ct = default) => GetOneAsync(userId, provider, null, ct);

    /// <summary>The person's account with this id, with its tokens opened; null when the person has no such account (also when another person has it). Server code only.</summary>
    public Task<OutsideAccountRow?> GetAsync(Guid userId, string provider, Guid accountId, CancellationToken ct = default) => GetOneAsync(userId, provider, accountId, ct);

    private Task<OutsideAccountRow?> GetOneAsync(Guid userId, string provider, Guid? accountId, CancellationToken ct) =>
        db.FirstAsync($"select {AccountColumns} from outside_accounts where user_id = $1 and provider = $2 and {Which(3)}", ReadAccount, ct, userId, provider, accountId);

    private const string ViewColumns = $"provider, account_label, scopes, state, state_reason, connected_at, {OnHubClient}, id, is_default";

    /// <summary>What a person may see of the default account, for a read service on the request's read connection: no token is read.</summary>
    public const string ViewSql = $"select {ViewColumns} from outside_accounts where user_id = $1 and provider = $2 and is_default";

    /// <summary>The same for every account of the person at this provider, the longest connected first.</summary>
    public const string ListSql = $"select {ViewColumns} from outside_accounts where user_id = $1 and provider = $2 order by connected_at, id";

    public static OutsideAccountView ReadView(NpgsqlDataReader r) =>
        new(r.GetString(0), true, r.GetString(1), r.GetString(2).Split(' ', StringSplitOptions.RemoveEmptyEntries), r.GetString(3), r.TextOrNull(4), r.Time(5)) { HubClient = r.GetBoolean(6), Id = r.GetGuid(7), IsDefault = r.GetBoolean(8) };

    /// <summary>What there is to see when the person has no connection.</summary>
    public static OutsideAccountView NoView(string provider) => new(provider, false, null, [], "none", null, null);

    public async Task<OutsideAccountView> ViewAsync(Guid userId, string provider, CancellationToken ct = default) =>
        (await db.QueryAsync(ViewSql, ReadView, ct, userId, provider)).FirstOrDefault() ?? NoView(provider);

    /// <summary>The person's account with this id as they may see it; <see cref="NoView"/> when the person has no such account.</summary>
    public async Task<OutsideAccountView> ViewAsync(Guid userId, string provider, Guid accountId, CancellationToken ct = default) =>
        (await db.QueryAsync($"select {ViewColumns} from outside_accounts where user_id = $1 and provider = $2 and id = $3", ReadView, ct, userId, provider, accountId)).FirstOrDefault() ?? NoView(provider);

    /// <summary>Every account of the person at this provider (none: an empty list), the longest connected first. No token is read.</summary>
    public Task<List<OutsideAccountView>> ListAsync(Guid userId, string provider, CancellationToken ct = default) => db.QueryAsync(ListSql, ReadView, ct, userId, provider);

    /// <summary>The same inside a transaction of the caller.</summary>
    public async Task<List<OutsideAccountView>> ListAsync(SqlTx tx, Guid userId, string provider, CancellationToken ct = default) => await tx.QueryAsync(ListSql, ReadView, ct, userId, provider);

    /// <summary>
    /// Holds the person's accounts at this provider until the transaction ends: whatever counts them or moves the default (a connect, a disconnect) takes it first, so two at the same moment cannot pass the limit or leave the person without a default.
    /// </summary>
    public async Task LockAsync(SqlTx tx, Guid userId, string provider, CancellationToken ct = default) =>
        await tx.ExecAsync("select pg_advisory_xact_lock(hashtextextended('outside:' || $1::text || ':' || $2::text, 0))", ct, userId, provider);

    /// <summary>The person who holds the account with this label at the provider, if any (one person per account).</summary>
    public Task<Guid?> HolderOfAsync(string provider, string label, CancellationToken ct = default) =>
        db.ScalarAsync<Guid?>("select user_id from outside_accounts where provider = $1 and lower(account_label) = lower($2)", ct, provider, label);

    /// <summary>The revoke queue's insert and the token a connection holds, written once for every statement that queues one (the save, a refresh, the forgetting of a connection, the removal of a client).</summary>
    private const string QueueColumns = "user_id, provider, token_sealed, purpose, account_label, next_at, created_at, client_id";
    private const string QueueInsert = $"insert into outside_revoke_queue ({QueueColumns})";

    /// <summary>The token to revoke of an <c>outside_accounts</c> row and the purpose it was sealed for: the refresh token, else the access token.</summary>
    private const string HeldToken = "coalesce(refresh_sealed, access_sealed), case when refresh_sealed is not null then 'refresh' else 'access' end";

    private const string HasHeldToken = "coalesce(refresh_sealed, access_sealed) is not null";

    /// <summary>A connection on the hub's client (migration 036): nothing done in this app queues its token, since a revoke at Google would end the grant of every app on that client (decision 892).</summary>
    private const string OnHubClient = "(hub_client or outside_is_hub_client(provider, client_id))";

    /// <summary>The client a queued token was made with: <paramref name="clientId"/>, else the own client's id of this moment. The worker asks before it sends (<see cref="OutsideRevokeRow.ClientId"/>).</summary>
    private static string ClientOf(string clientId, string provider) => $"coalesce({clientId}, (select o.client_id from outside_clients o where o.provider = {provider}))";

    /// <summary>The same for a token that has no row yet (a fresh grant that is not kept): the refresh token, else the access token, as the parameters hold them sealed.</summary>
    private static string NewToken(string refresh, string access) => $"coalesce({refresh}::text, {access}::text), case when {refresh}::text is not null then 'refresh' else 'access' end";

    /// <summary>Whether the client a token was made with is still there: the installation's own row of the provider, or the copy of the hub's client (<see cref="HubRow"/>) when it has that very id.</summary>
    private static string ClientThere(string clientId) => $"select exists (select 1 from outside_clients where provider = $2 or (provider = $2 || '-hub' and client_id = {clientId}::text)) as yes";

    // the client must still exist (it is read in the same statement): an administrator who removed it while a connect was between its flow and this save leaves nothing behind but the new grant in the revoke queue
    private static readonly string SaveSql = $"""
        with has as ({ClientThere("$9")}),
             q as ({QueueInsert} select user_id, provider, {HeldToken}, account_label, $8, $8, {ClientOf("client_id", "$2")}
                      from outside_accounts, has where user_id = $1 and provider = $2 and is_default and lower(account_label) <> lower($3) and {HasHeldToken} and has.yes and not {OnHubClient}),
             x as (delete from outside_accounts where user_id = $1 and provider = $2 and is_default and lower(account_label) <> lower($3) and (select yes from has) returning 1),
             d as (delete from outside_revoke_queue where provider = $2 and lower(account_label) = lower($3) and (select yes from has)),
             n as ({QueueInsert} select $1, $2, {NewToken("$4", "$5")}, $3::text, $8, $8, {ClientOf("$9::text", "$2")} from has where not yes and not ($10::boolean or outside_is_hub_client($2, $9::text)))
        insert into outside_accounts (user_id, provider, account_label, refresh_sealed, access_sealed, access_expires_at, scopes, state, connected_at, client_id, hub_client)
        select $1, $2, $3, $4, $5, $6, $7, 'connected', $8, $9, $10::boolean or outside_is_hub_client($2, $9::text) from has, (select count(*) from x) gone where yes
        on conflict (user_id, provider) where is_default do update set
          refresh_sealed = case when lower(outside_accounts.account_label) = lower($3) then coalesce($4, outside_accounts.refresh_sealed) else $4 end,
          connected_at = case when lower(outside_accounts.account_label) = lower($3) then outside_accounts.connected_at else $8 end,
          account_label = $3, access_sealed = $5, access_expires_at = $6, scopes = $7, state = 'connected', state_reason = null, rejected_at = null,
          generation = nextval('outside_generation'), client_id = $9,
          hub_client = excluded.hub_client or ($4 is null and lower(outside_accounts.account_label) = lower($3) and (outside_accounts.hub_client or outside_is_hub_client(outside_accounts.provider, outside_accounts.client_id)))
        """;

    private object?[] SaveArgs(Guid userId, string provider, string label, string? refreshToken, string accessToken, DateTimeOffset accessExpiresAt, string scopes, string? clientId = null, bool hubClient = false) =>
        [userId, provider, label, refreshToken is null ? null : Seal(refreshToken, Owner("refresh", provider, userId)), Seal(accessToken, Owner("access", provider, userId)), accessExpiresAt, scopes, clock.GetUtcNow(), clientId, hubClient];

    /// <summary>
    /// Saves a finished connect, when the provider's client still exists (decision 581): false and NOTHING saved when an administrator removed it meanwhile, and then the new token goes into the revoke queue in the same statement, so the grant does not outlive the client.
    /// When the person's default account was ANOTHER one at this provider, its token goes into the revoke queue in the same statement (the old grant is revoked, not just overwritten), its row goes and the new account starts fresh with a number of its own;
    /// for the same account the refresh token stays when the answer brought none. A revoke still waiting for THIS account (an earlier disconnect the provider did not answer, a deleted person who held it) is dropped in the same statement: a provider
    /// revokes by grant, so the late revoke would end the grant that was just made. The generation is the next number of a database sequence (never a per-row counter: a deleted and re-made row would repeat one), so a refresh that began before this connect changes nothing after it. The unique label per provider refuses an account another person holds
    /// (23505); a person who is gone is refused by the foreign key (23503).
    /// </summary>
    /// <returns>True when the connection was saved; false when the provider has no client any more (the token is queued for revoking).</returns>
    public async Task<bool> SaveAsync(Guid userId, string provider, string label, string? refreshToken, string accessToken, DateTimeOffset accessExpiresAt, string scopes, CancellationToken ct = default) =>
        await db.ExecAsync(SaveSql, ct, SaveArgs(userId, provider, label, refreshToken, accessToken, accessExpiresAt, scopes)) > 0;

    /// <summary>The same inside a write transaction, so the check that the session still holds (AUTH-12) and the save are one commit. False (and the token queued, to be committed with the transaction) when the provider has no client any more.</summary>
    public async Task<bool> SaveAsync(SqlTx tx, Guid userId, string provider, string label, string? refreshToken, string accessToken, DateTimeOffset accessExpiresAt, string scopes, CancellationToken ct = default) =>
        await tx.ExecAsync(SaveSql, ct, SaveArgs(userId, provider, label, refreshToken, accessToken, accessExpiresAt, scopes)) > 0;

    /// <summary>The same, and the connection remembers the id of the client it was made with (<paramref name="clientId"/>): a refresh under another client id is not tried (<see cref="OutsideAccountRow.ClientId"/>).</summary>
    public Task<bool> SaveAsync(SqlTx tx, Guid userId, string provider, string label, string? refreshToken, string accessToken, DateTimeOffset accessExpiresAt, string scopes, string? clientId, CancellationToken ct) =>
        SaveAsync(tx, userId, provider, label, refreshToken, accessToken, accessExpiresAt, scopes, clientId, false, ct);

    /// <summary>The same, and <paramref name="hubClient"/> says the client came from the hub: the connection is marked and nothing done in this app ever revokes it (decision 892).</summary>
    public async Task<bool> SaveAsync(SqlTx tx, Guid userId, string provider, string label, string? refreshToken, string accessToken, DateTimeOffset accessExpiresAt, string scopes, string? clientId, bool hubClient, CancellationToken ct) =>
        await tx.ExecAsync(SaveSql, ct, SaveArgs(userId, provider, label, refreshToken, accessToken, accessExpiresAt, scopes, clientId, hubClient)) > 0;

    // the statements of an app that opted in (decision 912): a further account, and the new connect of exactly one
    private static readonly string AddSql = $"""
        with has as ({ClientThere("$9")}),
             d as (delete from outside_revoke_queue where provider = $2 and lower(account_label) = lower($3) and (select yes from has)),
             n as ({QueueInsert} select $1, $2, {NewToken("$4", "$5")}, $3::text, $8, $8, {ClientOf("$9::text", "$2")} from has where not yes and not ($10::boolean or outside_is_hub_client($2, $9::text)))
        insert into outside_accounts (user_id, provider, account_label, refresh_sealed, access_sealed, access_expires_at, scopes, state, connected_at, client_id, hub_client, is_default)
        select $1, $2, $3, $4, $5, $6, $7, 'connected', $8, $9, $10::boolean or outside_is_hub_client($2, $9::text), not exists (select 1 from outside_accounts where user_id = $1 and provider = $2 and is_default) from has where yes
        returning id
        """;

    private static readonly string ReconnectSql = $"""
        with has as ({ClientThere("$9")}),
             d as (delete from outside_revoke_queue where provider = $2 and lower(account_label) = lower($3) and (select yes from has)),
             u as (update outside_accounts set account_label = $3, refresh_sealed = coalesce($4, refresh_sealed), access_sealed = $5, access_expires_at = $6, scopes = $7, state = 'connected', state_reason = null, rejected_at = null,
                        generation = nextval('outside_generation'), client_id = $9, hub_client = $10::boolean or outside_is_hub_client($2, $9::text) or ($4 is null and (hub_client or outside_is_hub_client(provider, client_id)))
                    where id = $11 and user_id = $1 and provider = $2 and lower(account_label) = lower($3) and (select yes from has) returning 1),
             n as ({QueueInsert} select $1, $2, {NewToken("$4", "$5")}, $3::text, $8, $8, {ClientOf("$9::text", "$2")} where not exists (select 1 from u) and not ($10::boolean or outside_is_hub_client($2, $9::text)))
        select count(*) from u
        """;

    /// <summary>
    /// One MORE account of the person (decision 912), under <see cref="LockAsync"/>: nothing is saved when the person has this account already (<see cref="OutsideAddResult.Already"/>) or <paramref name="maxAccounts"/> of them (<see cref="OutsideAddResult.Full"/>);
    /// the first one is the default. When the provider's client is gone the new token is queued for revoking (<see cref="OutsideAddResult.NoClient"/>, commit the transaction). An account another person holds is refused (23505).
    /// </summary>
    public async Task<OutsideAdded> AddAsync(SqlTx tx, Guid userId, string provider, string label, string? refreshToken, string accessToken, DateTimeOffset accessExpiresAt, string scopes, string? clientId, bool hubClient, int maxAccounts, CancellationToken ct = default)
    {
        await LockAsync(tx, userId, provider, ct);
        var mine = await tx.QueryAsync("select id, lower(account_label) = lower($3) from outside_accounts where user_id = $1 and provider = $2", r => (Id: r.GetGuid(0), Same: r.GetBoolean(1)), ct, userId, provider, label);
        if (mine.FirstOrDefault(a => a.Same) is { Same: true } same) return new(OutsideAddResult.Already, same.Id);
        if (mine.Count >= maxAccounts) return new(OutsideAddResult.Full, null);
        var added = await tx.QueryAsync(AddSql, r => r.GetGuid(0), ct, SaveArgs(userId, provider, label, refreshToken, accessToken, accessExpiresAt, scopes, clientId, hubClient));
        return added.Count == 1 ? new(OutsideAddResult.Added, added[0]) : new(OutsideAddResult.NoClient, null);
    }

    /// <summary>
    /// The new connect of exactly the account <paramref name="accountId"/> of this person: its id stays, the refresh token too when the answer brought none. False, and the connection unchanged, when the person has no such account, when
    /// <paramref name="label"/> names another account than it, or when the provider's client is gone; the new token is queued for revoking then (commit the transaction), never one on the hub's client.
    /// </summary>
    public async Task<bool> SaveAsync(SqlTx tx, Guid userId, string provider, Guid accountId, string label, string? refreshToken, string accessToken, DateTimeOffset accessExpiresAt, string scopes, string? clientId, bool hubClient, CancellationToken ct) =>
        (await tx.QueryAsync(ReconnectSql, r => r.GetInt64(0), ct, [.. SaveArgs(userId, provider, label, refreshToken, accessToken, accessExpiresAt, scopes, clientId, hubClient), accountId]))[0] == 1;

    private static readonly string SaveAccessSql = $"""
        with has as ({ClientThere("$8")}),
             n as ({QueueInsert} select $1, $2, {NewToken("$6", "$4")}, null::text, $7, $7, {ClientOf("$8::text", "$2")} from has where not yes and not ($9::boolean or outside_is_hub_client($2, $8::text))),
             u as (update outside_accounts set access_sealed = $4, access_expires_at = $5, refresh_sealed = coalesce($6, refresh_sealed)
                    where user_id = $1 and provider = $2 and {Which(10)} and generation = $3 and state = 'connected' and refresh_sealed is not null and (select yes from has) returning 1)
        select count(*) from u
        """;

    /// <summary>
    /// Keeps a refreshed access token (and the refresh token the provider rotated, when it sent one) ONLY while the row is still the connect the refresh began under (<paramref name="generation"/>) and still connected: a stale refresh never overwrites a
    /// fresh reconnect. True when it was kept. When the provider's client was removed meanwhile (decision 581) nothing is kept and what the provider just made (the rotated refresh token, else the access token) goes into the revoke queue in the same statement.
    /// </summary>
    public Task<bool> SaveAccessAsync(Guid userId, string provider, long generation, string accessToken, DateTimeOffset expiresAt, string? rotatedRefreshToken, CancellationToken ct = default) =>
        SaveAccessAsync(userId, provider, generation, accessToken, expiresAt, rotatedRefreshToken, null, false, ct);

    /// <summary>The same, naming the client the refresh was made with (<paramref name="clientId"/>; the copy of the hub's client counts as that client being there) and whether it came from the hub (<paramref name="hubClient"/>): what it made is then never queued.</summary>
    public Task<bool> SaveAccessAsync(Guid userId, string provider, long generation, string accessToken, DateTimeOffset expiresAt, string? rotatedRefreshToken, string? clientId, bool hubClient, CancellationToken ct) =>
        SaveAccessOneAsync(userId, provider, null, generation, accessToken, expiresAt, rotatedRefreshToken, clientId, hubClient, ct);

    /// <summary>The same for the account with this id.</summary>
    public Task<bool> SaveAccessAsync(Guid userId, string provider, Guid accountId, long generation, string accessToken, DateTimeOffset expiresAt, string? rotatedRefreshToken, string? clientId, bool hubClient, CancellationToken ct) =>
        SaveAccessOneAsync(userId, provider, accountId, generation, accessToken, expiresAt, rotatedRefreshToken, clientId, hubClient, ct);

    private async Task<bool> SaveAccessOneAsync(Guid userId, string provider, Guid? accountId, long generation, string accessToken, DateTimeOffset expiresAt, string? rotatedRefreshToken, string? clientId, bool hubClient, CancellationToken ct) =>
        await db.ScalarAsync<long>(SaveAccessSql, ct,
            userId, provider, generation, Seal(accessToken, Owner("access", provider, userId)), expiresAt, rotatedRefreshToken is null ? null : Seal(rotatedRefreshToken, Owner("refresh", provider, userId)), clock.GetUtcNow(), clientId, hubClient, accountId) == 1;

    /// <summary>The saved access token counts as run out: the next call for an access token refreshes it. Notes when, so a second 401 soon after can end the connection. Only for the connect it was read under.</summary>
    public Task RejectAccessAsync(Guid userId, string provider, long generation, CancellationToken ct = default) => RejectOneAsync(userId, provider, null, generation, ct);

    /// <summary>The same for the account with this id.</summary>
    public Task RejectAccessAsync(Guid userId, string provider, Guid accountId, long generation, CancellationToken ct = default) => RejectOneAsync(userId, provider, accountId, generation, ct);

    private Task RejectOneAsync(Guid userId, string provider, Guid? accountId, long generation, CancellationToken ct) =>
        db.ExecAsync($"update outside_accounts set access_expires_at = null, rejected_at = $4 where user_id = $1 and provider = $2 and {Which(5)} and generation = $3", ct, userId, provider, generation, clock.GetUtcNow(), accountId);

    /// <summary>Sets the state of the connect the caller read (<paramref name="generation"/>): a stale answer never flips a fresh reconnect to <c>needs_reconnect</c>. True when it was set.</summary>
    public Task<bool> SetStateAsync(Guid userId, string provider, long generation, string state, string? reason, CancellationToken ct = default) => SetStateOneAsync(userId, provider, null, generation, state, reason, ct);

    /// <summary>The same for the account with this id.</summary>
    public Task<bool> SetStateAsync(Guid userId, string provider, Guid accountId, long generation, string state, string? reason, CancellationToken ct = default) => SetStateOneAsync(userId, provider, accountId, generation, state, reason, ct);

    private async Task<bool> SetStateOneAsync(Guid userId, string provider, Guid? accountId, long generation, string state, string? reason, CancellationToken ct) =>
        await db.ExecAsync($"update outside_accounts set state = $4, state_reason = $5 where user_id = $1 and provider = $2 and {Which(6)} and generation = $3", ct, userId, provider, generation, state, reason, accountId) == 1;

    /// <summary>When the default account goes (the rows of <paramref name="gone"/>), the longest connected one that is <c>connected</c> takes its place (else the longest connected one), in the same statement.</summary>
    private static string NextDefault(string gone) => $"""
        update outside_accounts set is_default = true where id = (
          select o.id from outside_accounts o where o.user_id = $1 and o.provider = $2 and o.id not in (select id from {gone}) and exists (select 1 from {gone} where is_default)
          order by (o.state = 'connected') desc, o.connected_at, o.id limit 1)
        """;

    /// <summary>
    /// Forgets ONE connection (the id in $4, null: the default): its token goes into the revoke queue FIRST (never one on the hub's client, decision 892), the open flow that is for it and the connection go, and the default moves on, all in one statement.
    /// Answers the id of the account that went.
    /// </summary>
    private static readonly string ForgetSql = $"""
        with d as (delete from outside_accounts where user_id = $1 and provider = $2 and {Which(4)} returning id, user_id, provider, account_label, refresh_sealed, access_sealed, client_id, hub_client, is_default),
             q as ({QueueInsert} select user_id, provider, {HeldToken}, account_label, $3, $3, coalesce(client_id, (select o.client_id from outside_clients o where o.provider = $2)) from d where {HasHeldToken} and not {OnHubClient}),
             f as (delete from outside_flows where user_id = $1 and provider = $2 and (($4::uuid is null and kind is null) or account_id in (select id from d))),
             n as ({NextDefault("d")})
        select id from d
        """;

    /// <summary>Forgets the person's default account (the token is queued for revoking, the rows go; the next account becomes the default). True when there was one.</summary>
    public Task<bool> ForgetAsync(Guid userId, string provider, CancellationToken ct = default) => ForgetOwnAsync(userId, provider, null, ct);

    /// <summary>The same for the account with this id; false, and nothing changed, when the person has no such account.</summary>
    public Task<bool> ForgetAsync(Guid userId, string provider, Guid accountId, CancellationToken ct = default) => ForgetOwnAsync(userId, provider, accountId, ct);

    /// <summary>The same as <see cref="ForgetAsync(Guid, string, CancellationToken)"/> inside a transaction of the caller, so an app can forget its own rows of the person and the connection in ONE transaction.</summary>
    public async Task<bool> ForgetAsync(SqlTx tx, Guid userId, string provider, CancellationToken ct = default) => await ForgetAccountAsync(tx, userId, provider, null, ct) is not null;

    /// <summary>The same for the account with this id, inside a transaction of the caller.</summary>
    public async Task<bool> ForgetAsync(SqlTx tx, Guid userId, string provider, Guid accountId, CancellationToken ct = default) => await ForgetAccountAsync(tx, userId, provider, accountId, ct) is not null;

    /// <summary>Forgets one account (<paramref name="accountId"/>, null: the default) inside the caller's transaction and answers which one went, or null. Takes <see cref="LockAsync"/> first.</summary>
    public async Task<Guid?> ForgetAccountAsync(SqlTx tx, Guid userId, string provider, Guid? accountId, CancellationToken ct = default)
    {
        await LockAsync(tx, userId, provider, ct);
        var gone = await tx.QueryAsync(ForgetSql, r => r.GetGuid(0), ct, userId, provider, clock.GetUtcNow(), accountId);
        return gone.Count == 0 ? null : gone[0];
    }

    private async Task<bool> ForgetOwnAsync(Guid userId, string provider, Guid? accountId, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var gone = await ForgetAccountAsync(tx, userId, provider, accountId, ct);
        await tx.CommitAsync(ct);
        return gone is not null;
    }

    /// <summary>Whether this client id is the hub's (the copy of it is kept here): a grant made with it is shared with other apps and is not revoked from here.</summary>
    public Task<bool> IsHubClientAsync(string provider, string clientId, CancellationToken ct = default) =>
        db.ScalarAsync<bool>("select outside_is_hub_client($1, $2)", ct, provider, clientId);

    // ---------- the hub's order about its own grant (decision 892) ----------

    /// <summary>Whether ANY of the person's accounts at this provider is on the hub's client: what the hub asks before it ends the whole grant.</summary>
    public Task<bool> IsOnHubClientAsync(Guid userId, string provider, CancellationToken ct = default) =>
        db.ScalarAsync<bool>($"select exists (select 1 from outside_accounts where user_id = $1 and provider = $2 and {OnHubClient})", ct, userId, provider);

    /// <summary>Whether the account with this id of this person is on the hub's client.</summary>
    public Task<bool> IsOnHubClientAsync(Guid userId, string provider, Guid accountId, CancellationToken ct = default) =>
        db.ScalarAsync<bool>($"select exists (select 1 from outside_accounts where user_id = $1 and provider = $2 and id = $3 and {OnHubClient})", ct, userId, provider, accountId);

    /// <summary>
    /// The hub's order to end its grant, the ONE case where a token on the hub's client is queued for revoking: the person's default account goes (and the person's open flow) and its token is queued, in one statement. <c>Forgot</c> says whether there was a connection; the row is the
    /// queued token for the caller to try at once (its next try by the worker is set as after a first failure, so the two do not send it at the same moment), null when there is no token to send. A connection on another client is not touched.
    /// </summary>
    public Task<(bool Forgot, OutsideRevokeRow? Row)> ForgetForHubAsync(Guid userId, string provider, CancellationToken ct = default) => ForgetOneForHubAsync(userId, provider, null, ct);

    /// <summary>The same for the account with this id.</summary>
    public Task<(bool Forgot, OutsideRevokeRow? Row)> ForgetForHubAsync(Guid userId, string provider, Guid accountId, CancellationToken ct = default) => ForgetOneForHubAsync(userId, provider, accountId, ct);

    /// <summary>The same for the account with this id inside a transaction of the caller, so what an app keeps for it can go with it.</summary>
    public async Task<(bool Forgot, OutsideRevokeRow? Row)> ForgetForHubAsync(SqlTx tx, Guid userId, string provider, Guid accountId, CancellationToken ct = default)
    {
        var gone = await ForgetHubAsync(tx, userId, provider, accountId, ct);
        return gone.Count == 0 ? (false, null) : (true, gone[0].Row);
    }

    private async Task<(bool, OutsideRevokeRow?)> ForgetOneForHubAsync(Guid userId, string provider, Guid? accountId, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var gone = await ForgetHubAsync(tx, userId, provider, accountId, ct);
        await tx.CommitAsync(ct);
        return gone.Count == 0 ? (false, null) : (true, gone[0].Row);
    }

    private static readonly string ForgetHubSql = $"""
        with a as (delete from outside_accounts where user_id = $1 and provider = $2 and {Which(5)} and {OnHubClient} returning id, user_id, provider, refresh_sealed, access_sealed, account_label, client_id, is_default),
             f as (delete from outside_flows where user_id = $1 and provider = $2 and exists (select 1 from a)),
             n as ({NextDefault("a")}),
             q as (insert into outside_revoke_queue ({QueueColumns}, by_hub) select user_id, provider, {HeldToken}, account_label, $3, $4, {ClientOf("client_id", "$2")}, true from a where {HasHeldToken} returning id, token_sealed, purpose, account_label)
        select a.id, q.id, q.token_sealed, q.purpose from a left join q on q.account_label = a.account_label
        """;

    private async Task<List<(Guid Account, OutsideRevokeRow? Row)>> ForgetHubAsync(SqlTx tx, Guid userId, string provider, Guid? accountId, CancellationToken ct)
    {
        await LockAsync(tx, userId, provider, ct);
        var now = clock.GetUtcNow();
        var rows = await tx.QueryAsync(ForgetHubSql, r => (Account: r.GetGuid(0), Id: r.IsDBNull(1) ? (long?)null : r.GetInt64(1), Token: r.TextOrNull(2), Purpose: r.TextOrNull(3)), ct,
            userId, provider, now + OutsideRules.Backoff(1), now, accountId);
        var gone = new List<(Guid, OutsideRevokeRow?)>();
        foreach (var r in rows)
        {
            if (r.Id is not { } queued) gone.Add((r.Account, null));
            else if (Open(r.Token, Owner(r.Purpose!, provider, userId)) is { Length: > 0 } token) gone.Add((r.Account, new OutsideRevokeRow(queued, userId, provider, token, 0) { ByHub = true }));
            else
            {
                await tx.ExecAsync("delete from outside_revoke_queue where id = $1", ct, queued);          // sealed under another key: there is nothing to revoke with
                gone.Add((r.Account, null));
            }
        }
        return gone;
    }

    // ---------- the queue of tokens to revoke ----------

    /// <summary>
    /// A token that must die at the provider is queued first (a refused grant, a disconnect) and leaves the queue only when the provider has answered (<see cref="RevokeDoneAsync"/>). <paramref name="label"/> is the account it belongs to, when known: a revoke
    /// is dropped when a live connection of that account exists by then.
    /// </summary>
    public Task QueueRevokeAsync(Guid userId, string provider, string token, string? label = null, CancellationToken ct = default) =>
        QueueRevokeAsync(userId, provider, token, label, null, ct);

    /// <summary>The same, naming the client the token was made with (<paramref name="clientId"/>; null: the own client of this moment).</summary>
    public Task QueueRevokeAsync(Guid userId, string provider, string token, string? label, string? clientId, CancellationToken ct) =>
        db.ExecAsync($"{QueueInsert} values ($1, $2, $3, 'revoke', $5, $4, $4, {ClientOf("$6::text", "$2")})", ct, userId, provider, Seal(token, Owner("revoke", provider, userId)), clock.GetUtcNow(), label, clientId);

    /// <summary>
    /// The rows whose time has come, tokens opened (of one person when <paramref name="forUser"/> is given). A row that cannot be opened (another key) is dropped: there is nothing to revoke with. A row that a live connection has overtaken is dropped too:
    /// its account is connected again (or by another person), or the token IS a live token, and a provider revokes by grant, so sending it would end the live grant (<see cref="IsLiveAsync"/>).
    /// </summary>
    public async Task<List<OutsideRevokeRow>> DueRevokesAsync(int max, CancellationToken ct = default, Guid? forUser = null)
    {
        var rows = await db.QueryAsync("select id, user_id, provider, token_sealed, purpose, account_label, attempts, client_id, by_hub from outside_revoke_queue where next_at <= $1 and ($3::uuid is null or user_id = $3) order by id limit $2",
            r => (Id: r.GetInt64(0), User: r.GetGuid(1), Provider: r.GetString(2), Token: r.GetString(3), Purpose: r.GetString(4), Label: r.TextOrNull(5), Attempts: r.GetInt32(6), ClientId: r.TextOrNull(7), ByHub: r.GetBoolean(8)), ct, clock.GetUtcNow(), max, forUser);
        var open = new List<OutsideRevokeRow>();
        foreach (var r in rows)
            if (Open(r.Token, Owner(r.Purpose, r.Provider, r.User)) is { Length: > 0 } token && !await IsLiveAsync(r.User, r.Provider, r.Label, token, ct)) open.Add(new(r.Id, r.User, r.Provider, token, r.Attempts) { ClientId = r.ClientId, ByHub = r.ByHub });
            else await RevokeDoneAsync(r.Id, ct);
        return open;
    }

    /// <summary>
    /// Whether a connection at this provider is alive for the account (<paramref name="label"/>, any person, one SQL look by label) or holds this very token. A token is made per grant per person, so it can be live only in the row of the SAME
    /// person (<paramref name="userId"/>) at the same provider: only that one row is opened and compared (the sealed values carry a random nonce, so they cannot be compared as stored).
    /// </summary>
    public async Task<bool> IsLiveAsync(Guid userId, string provider, string? label, string token, CancellationToken ct = default)
    {
        if (label is not null && await db.ScalarAsync<bool>("select exists (select 1 from outside_accounts where provider = $1 and lower(account_label) = lower($2))", ct, provider, label)) return true;
        var rows = await db.QueryAsync("select refresh_sealed, access_sealed from outside_accounts where user_id = $1 and provider = $2", r => (Refresh: r.TextOrNull(0), Access: r.TextOrNull(1)), ct, userId, provider);
        foreach (var r in rows)
            if (Open(r.Refresh, Owner("refresh", provider, userId)) == token || Open(r.Access, Owner("access", provider, userId)) == token) return true;
        return false;
    }

    public Task RevokeDoneAsync(long id, CancellationToken ct = default) => db.ExecAsync("delete from outside_revoke_queue where id = $1", ct, id);

    /// <summary>The provider did not answer: the next try is later, doubling from a minute up to an hour (<see cref="OutsideRules.Backoff"/>).</summary>
    public Task RevokeFailedAsync(long id, int attempts, CancellationToken ct = default) =>
        db.ExecAsync("update outside_revoke_queue set attempts = $2, next_at = $3 where id = $1", ct, id, attempts + 1, clock.GetUtcNow() + OutsideRules.Backoff(attempts + 1));

    /// <summary>The row waits without having been sent (the hub's client is not known now, decision 892): the next look is later and no try is counted. The week still ends it.</summary>
    public Task PostponeRevokeAsync(long id, CancellationToken ct = default) =>
        db.ExecAsync("update outside_revoke_queue set next_at = $2 where id = $1", ct, id, clock.GetUtcNow() + OutsideRules.HubWait);

    /// <summary>
    /// The hub's client was learned: every connection made with that very id (a connection without one counts as the own client's) is marked as on the hub's client, so it stays protected when the copy is dropped later (decision 892).
    /// </summary>
    public Task MarkHubConnectionsAsync(string provider, string hubClientId, CancellationToken ct = default) =>
        db.ExecAsync($"update outside_accounts set hub_client = true where provider = $1 and not hub_client and {ClientOf("client_id", "$1")} = $2", ct, provider, hubClientId);

    /// <summary>The last resort: a row the provider never answered for in a week is dropped.</summary>
    public Task PurgeRevokeQueueAsync(CancellationToken ct = default) =>
        db.ExecAsync("delete from outside_revoke_queue where created_at < $1", ct, clock.GetUtcNow() - OutsideRules.RevokeKeep);
}
