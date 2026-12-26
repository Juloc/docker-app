using System.Security.Cryptography;
using System.Text;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>What kind of granter a connection is: the hub (JulOS: its key and its sign-in client are the hub's settings) or another app of the family (its key is kept here, sealed).</summary>
public static class ConnectionKind
{
    public const string Hub = "hub", App = "app";
    public static bool Known(string? kind) => kind is Hub or App;
}

/// <summary>What this app is connected to (a row of <c>app_connections</c>), never with a key. <see cref="SigninIssuer"/>, <see cref="SigninClientId"/> and <see cref="AiBase"/> are set only when this connect made the hub's sign-in client or the AI's own connection; <see cref="KeyHash"/> and <see cref="AiKeyHash"/> (SHA-256) let a later step recognise the keys it stored, so something the administrator set by hand since is never taken for it.</summary>
public sealed record ConnectionRow(Guid Id, string Origin, string Kind, string Name, string BaseUrl, string[] Scopes, string? SigninIssuer, string? AiBase, DateTimeOffset LinkedAt, string? SigninClientId = null, string? KeyHash = null, string? AiKeyHash = null);

/// <summary>A connect that was started and waits for its way back: what the exchange needs, the verifier opened here and used once.</summary>
public sealed record PendingAsk(Guid Id, string Granter, string Kind, string[] Want, string ReturnUri, string Verifier);

/// <summary>What an app reads of a connection to another app of the family: where to call (<see cref="Base"/>), the key and the scopes it was given. Returned by <see cref="AppConnections.GetAsync"/>.</summary>
public sealed record AppConnection(string Origin, string Base, string Key, string[] Scopes);

/// <summary>The hub's address and key as this app's settings hold them (<c>hub.api_url</c>, <c>hub.app_key</c>), for <see cref="AppConnections"/> to hand out when the hub's connection still holds exactly that key. Implemented in Base.Web (the settings live there).</summary>
public interface IHubKeySource
{
    /// <summary>The public address, the address the server calls (the inner one when set) and the opened key; each null when not set.</summary>
    Task<(string? Url, string? CallUrl, string? Key)> GetAsync(CancellationToken ct);
}

/// <summary>
/// The connects this app asked for and what they made (tables <c>connect_asks</c>, <c>app_connections</c>, CONTRACT-03, the asking half). The state enters the database only as a hash and the verifier only sealed with the key that is not in
/// the database (<see cref="SecretBox"/>, bound to its row), so a copy of the tables opens nothing. An ask lives ten minutes and is taken once: <see cref="TakeAskAsync"/> deletes the row it returns.
/// </summary>
public sealed class AppConnectionStore(NpgsqlDataSource db, SecretBox box, TimeProvider clock)
{
    public static readonly TimeSpan AskLifetime = TimeSpan.FromMinutes(10);

    public const string Columns = "id, origin, kind, name, base_url, scopes, signin_issuer, ai_base, linked_at, signin_client_id, key_hash, ai_key_hash";

    public const string ListSql = $"select {Columns} from app_connections order by linked_at desc limit 100";
    public const string ByIdSql = $"select {Columns} from app_connections where id = $1";
    public const string ByOriginSql = $"select {Columns} from app_connections where lower(origin) = lower($1)";
    public const string HubSql = $"select {Columns} from app_connections where kind = 'hub' order by linked_at desc limit 1";

    public static ConnectionRow Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetFieldValue<string[]>(5), r.TextOrNull(6), r.TextOrNull(7), r.GetFieldValue<DateTimeOffset>(8), r.TextOrNull(9), r.TextOrNull(10), r.TextOrNull(11));

    /// <summary>The owner id that binds a sealed value to what it belongs to (a hash of a name), so it cannot be moved to another row.</summary>
    internal static Guid OwnerOf(string purpose, string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes(purpose + "|" + name))[..16]);

    // ---- the start: inside the write's transaction ----

    /// <summary>Writes the ask of a person: their older asks go (one open ask per person) and so do all that ran out; the verifier is sealed here.</summary>
    public async Task AddAskAsync(SqlTx tx, Guid userId, Guid sessionId, string stateHash, string verifier, string granter, string kind, string[] want, string returnUri, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await tx.ExecAsync("delete from connect_asks where user_id = $1 or expires_at < $2", ct, userId, now);
        await tx.ExecAsync("insert into connect_asks (id, state_hash, user_id, session_id, granter, kind, want, return_uri, verifier_sealed, created_at, expires_at) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)", ct,
            Base.Core.Ids.New(), stateHash, userId, sessionId, granter, kind, want, returnUri, Convert.ToBase64String(box.Encrypt(verifier, OwnerOf("ask", stateHash))), now, now + AskLifetime);
    }

    // ---- the way back ----

    /// <summary>
    /// Takes the ask of this state: only for the session and the person it was made for, only while it lives, and only once (the row is deleted by the statement that returns it). Null when there is none, it ran out, it was taken, or it belongs to another session.
    /// </summary>
    public async Task<PendingAsk?> TakeAskAsync(string stateHash, Guid sessionId, Guid userId, CancellationToken ct)
    {
        var row = (await db.QueryAsync("delete from connect_asks where state_hash = $1 and session_id = $2 and user_id = $3 and expires_at > $4 returning id, granter, kind, want, return_uri, verifier_sealed",
            r => (Id: r.GetGuid(0), Granter: r.GetString(1), Kind: r.GetString(2), Want: r.GetFieldValue<string[]>(3), Return: r.GetString(4), Sealed: r.GetString(5)), ct, stateHash, sessionId, userId, clock.GetUtcNow())).FirstOrDefault();
        if (row.Granter is null) return null;
        string? verifier;
        try { verifier = box.Decrypt(Convert.FromBase64String(row.Sealed), OwnerOf("ask", stateHash)); }
        catch (FormatException) { verifier = null; }
        return verifier is null ? null : new PendingAsk(row.Id, row.Granter, row.Kind, row.Want, row.Return, verifier);
    }

    // ---- what a connect made ----

    /// <summary>
    /// Saves the connection to a granter, or updates the one of the same origin, inside the transaction of the connect that also writes what belongs to it (decision 369). A key of another app is sealed, bound to the origin; the hub's key is null
    /// here (it is the hub's setting). <paramref name="key"/> null for another app means the granter KEPT the key: the sealed key that is stored stays as it is (the scopes passed are then the merged ones).
    /// </summary>
    public async Task<bool> SaveAsync(SqlTx tx, string origin, string kind, string name, string baseUrl, string? key, string[] scopes, string? appId, string? signinIssuer, string? signinClientId, string? aiBase, string? hubKeyHash, string? aiKeyHash, Guid? linkedBy, CancellationToken ct)
    {
        var sealedKey = key is null ? null : Convert.ToBase64String(box.Encrypt(key, OwnerOf("connection", origin.ToLowerInvariant())));
        // ONE row per origin, never of two kinds (decision 416): the kind is never changed by the upsert, and a row of the other kind is left as it is (false: nothing was written, the caller refuses and rolls back)
        return await tx.ExecAsync("insert into app_connections (id, origin, kind, name, base_url, key_sealed, scopes, app_id, signin_issuer, signin_client_id, ai_base, key_hash, ai_key_hash, linked_by, linked_at) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15) " +
            "on conflict (lower(origin)) do update set name = excluded.name, base_url = excluded.base_url, " +
            "key_sealed = case when excluded.kind = 'app' then coalesce(excluded.key_sealed, case when app_connections.kind = 'app' then app_connections.key_sealed end) end, scopes = excluded.scopes, app_id = excluded.app_id, " +
            "signin_issuer = excluded.signin_issuer, signin_client_id = excluded.signin_client_id, ai_base = excluded.ai_base, key_hash = excluded.key_hash, ai_key_hash = excluded.ai_key_hash, linked_by = excluded.linked_by, linked_at = excluded.linked_at where app_connections.kind = excluded.kind", ct,
            Base.Core.Ids.New(), origin, kind, name, baseUrl, sealedKey, scopes, appId, signinIssuer, signinClientId, aiBase, hubKeyHash, aiKeyHash, linkedBy, clock.GetUtcNow()) > 0;
    }

    /// <summary>Whether this app holds a key it can open for the connection to another app at this origin (the one a kept key must be). Inside the connect's transaction.</summary>
    public async Task<bool> HoldsAppKeyAsync(SqlTx tx, string origin, CancellationToken ct)
    {
        var row = (await tx.QueryAsync("select origin, key_sealed from app_connections where lower(origin) = lower($1) and kind = 'app'", r => (Origin: r.GetString(0), Sealed: r.TextOrNull(1)), ct, origin)).FirstOrDefault();
        return Open(row.Origin, row.Sealed) is not null;
    }

    /// <summary>The key this app holds for the connection to another app at this origin, opened here (null: none). It goes only to that granter, as Bearer with the marker of a reconnect (decision 369).</summary>
    public async Task<string?> HeldAppKeyAsync(string origin, CancellationToken ct) => (await FindByOriginAsync(origin, ct))?.Key;

    /// <summary>The connection to a hub (kind <c>hub</c>), if there is one: at most one hub is connected at a time.</summary>
    public async Task<ConnectionRow?> FindHubAsync(CancellationToken ct) =>
        (await db.QueryAsync($"select {Columns} from app_connections where kind = 'hub' order by linked_at desc limit 1", Read, ct)).FirstOrDefault();

    /// <summary>
    /// Adds or removes ONE right of the hub's connection (decision 1060), only while it is the hub's row with exactly this key hash. True when the row changed.
    /// </summary>
    public async Task<bool> SetScopeAsync(SqlTx tx, Guid id, string keyHash, string scope, bool on, CancellationToken ct) =>
        await tx.ExecAsync(on
            ? "update app_connections set scopes = array_append(scopes, $3::text) where id = $1 and kind = 'hub' and key_hash = $2 and not ($3::text = any(scopes))"
            : "update app_connections set scopes = array_remove(scopes, $3::text) where id = $1 and kind = 'hub' and key_hash = $2 and $3::text = any(scopes)", ct, id, keyHash, scope) > 0;

    /// <summary>Whether the hub of this origin is the one this app's settings hold and switched on (<c>hub.url</c> is exactly this origin, <c>hub.enabled</c> is true).</summary>
    public async Task<bool> HubIsActiveAsync(string origin, CancellationToken ct) =>
        await db.ScalarAsync<bool>("select exists (select 1 from instance_settings u, instance_settings e where u.key = 'hub.url' and u.value #>> '{}' = $1 and e.key = 'hub.enabled' and e.value::text = 'true')", ct, origin);

    /// <summary>The connection of this origin whatever its kind (one row per origin), if there is one.</summary>
    public async Task<ConnectionRow?> FindRowByOriginAsync(string origin, CancellationToken ct) => (await db.QueryAsync(ByOriginSql, Read, ct, origin)).FirstOrDefault();

    public async Task<ConnectionRow?> FindAsync(Guid id, CancellationToken ct) => (await db.QueryAsync(ByIdSql, Read, ct, id)).FirstOrDefault();

    /// <summary>The key of the connection of another app, opened here (null: there is none, or it is the hub's, or it cannot be opened).</summary>
    public async Task<string?> KeyOfAsync(Guid id, CancellationToken ct)
    {
        var (origin, sealedKey) = (await db.QueryAsync("select origin, key_sealed from app_connections where id = $1", r => (r.GetString(0), r.TextOrNull(1)), ct, id)).FirstOrDefault();
        return Open(origin, sealedKey);
    }

    /// <summary>The connection of another app by its origin, with its key (null: none, or the hub's).</summary>
    internal async Task<AppConnection?> FindByOriginAsync(string origin, CancellationToken ct)
    {
        var row = (await db.QueryAsync($"select {Columns}, key_sealed from app_connections where lower(origin) = lower($1) and kind = 'app'", r => (Row: Read(r), Sealed: r.TextOrNull(12)), ct, origin)).FirstOrDefault();
        if (row.Row is null || Open(row.Row.Origin, row.Sealed) is not { } key) return null;
        return new AppConnection(row.Row.Origin, row.Row.BaseUrl, key, row.Row.Scopes);
    }

    private string? Open(string? origin, string? sealedKey)
    {
        if (origin is null || sealedKey is null) return null;
        try { return box.Decrypt(Convert.FromBase64String(sealedKey), OwnerOf("connection", origin.ToLowerInvariant())); }
        catch (FormatException) { return null; }
    }

    /// <summary>Deletes the connection inside the write's transaction of the service that forgets it.</summary>
    public async Task<bool> DeleteAsync(SqlTx tx, Guid id, CancellationToken ct) => await tx.ExecAsync("delete from app_connections where id = $1", ct, id) > 0;
}

/// <summary>
/// The one small API an app reads a connection to another app of the family through: <c>await connections.GetAsync("https://other.example", ct)</c> gives the address to call, the key and the scopes the connect granted, or null when this app is not
/// connected to that origin. The key is opened here and never leaves the server; send it only to <see cref="AppConnection.Base"/>. The hub (JulOS) is one connection that carries ALL its rights (decision 416): its key is the hub's setting
/// (<c>hub.app_key</c>), and <see cref="GetAsync"/> hands it out for the hub's origin only while the stored hub connection still holds exactly that key (the SHA-256 matches; a key or address typed by hand since is not this connection's), with the scopes
/// the connect granted (<c>ai</c>, <c>signin</c>, <c>notify</c> and the app's declared <c>BaseAppOptions.HubScopes</c>).
/// </summary>
public sealed class AppConnections(AppConnectionStore store, IHubKeySource? hub = null)
{
    /// <summary>The connection to the app at this origin (the hub's too, when its connection is at that origin); null when this app is not connected there.</summary>
    public async Task<AppConnection?> GetAsync(string origin, CancellationToken ct = default)
    {
        if (ConnectRules.OriginOf(origin) is not { } canonical) return null;
        if (await store.FindRowByOriginAsync(canonical, ct) is not { } row) return null;
        return row.Kind == ConnectionKind.App ? await store.FindByOriginAsync(canonical, ct) : await HubOfAsync(row, ct);
    }

    /// <summary>
    /// The connection to the hub this app is connected to, without knowing its origin (decision 580): <see cref="AppConnection.Base"/> is the address to call (the inner one when the hub has one), <see cref="AppConnection.Origin"/> its public address.
    /// The same answer, with the same check of the key, as <see cref="GetAsync"/> gives for the hub's origin; null when this app is connected to no hub, or when the key in the settings is no longer the one the connect made.
    /// </summary>
    public async Task<AppConnection?> GetHubAsync(CancellationToken ct = default) =>
        await store.FindHubAsync(ct) is { } row ? await HubOfAsync(row, ct) : null;

    private async Task<AppConnection?> HubOfAsync(ConnectionRow row, CancellationToken ct)
    {
        if (hub is null || row.KeyHash is null) return null;
        var (url, callUrl, key) = await hub.GetAsync(ct);
        if (key is null || url != row.BaseUrl || ConnectRules.Hash(key) != row.KeyHash) return null;
        return new AppConnection(row.Origin, callUrl ?? url, key, row.Scopes);
    }
}
