using Base.Core;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Base.Accounts;

/// <summary><c>Unavailable</c>: the code and its proof were right, but none of its rights can be given now and the key holds none (decision 1057): nothing was made.</summary>
public enum ConnectRedeem { Ok, Invalid, Reused, Unavailable }

/// <summary>
/// What redeeming a code came to. <see cref="Known"/>: there was a row for the code (so the failure is worth a line in the history; a code nobody ever issued is not, an attacker would only fill the history). <see cref="Why"/> is a short
/// word for the history, never a value. <see cref="Revoked"/> is the app a replayed code took back.
/// </summary>
public sealed record ConnectRedeemResult(ConnectRedeem Outcome, ConnectRedeemed? Redeemed = null, bool Known = false, string? Why = null, ConnectedApp? Revoked = null);

/// <summary>
/// The connected apps and their one-time codes (tables <c>connected_apps</c>, <c>connect_codes</c>, CONTRACT-03). A code enters the database only as a hash, lives 60 seconds and works once. The key is made when the code is redeemed and enters the
/// database only as a hash. What a grant writes runs in the transaction of its write service (a method takes the <see cref="SqlTx"/>, SVC-01); redeeming and revoking are the work of Execute services and open a transaction of their own.
/// </summary>
public sealed class ConnectStore(NpgsqlDataSource db, TimeProvider clock, AuditStore audit, Permissions permissions, ConnectOptions options)
{
    public const string Columns = "id, origin, name, return_uri, scopes, linked_at, revoked_at, client_id, base_url";

    public static ConnectedApp Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetFieldValue<string[]>(4), r.GetFieldValue<DateTimeOffset>(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6), r.TextOrNull(7), r.TextOrNull(8));

    /// <summary>The statement that finds the connected app of an origin (case does not matter, the origin is lower case anyway).</summary>
    public const string ByOriginSql = $"select {Columns} from connected_apps where lower(origin) = lower($1)";

    /// <summary>The apps for the administrator's list: the live ones first, then the taken back, newest first; at most 200.</summary>
    public const string ListSql = $"select {Columns} from connected_apps order by (revoked_at is not null), linked_at desc limit 200";

    /// <summary>Tells the granter (<see cref="ConnectOptions.OnChanged"/>) that a grant changed, inside the transaction of the change. A failure of the hook is the failure of the change: it is not caught here.</summary>
    public ValueTask NotifyChangedAsync(SqlTx tx, ConnectedApp app, IReadOnlyList<string> scopesBefore, IReadOnlyList<string> scopesAfter, CancellationToken ct) =>
        options.OnChanged is { } hook ? hook(tx, app, scopesBefore, scopesAfter, ct) : ValueTask.CompletedTask;

    // ---- the grant: inside the write's transaction ----

    /// <summary>
    /// Issues the one-time code of a grant: older codes of this origin go (an old code can never touch what a new grant makes), so do rows long past their end; then the new row is written. Only the hash of the code is stored.
    /// </summary>
    public async Task IssueCodeAsync(SqlTx tx, ConnectGrantInput grant, Guid userId, string codeHash, CancellationToken ct, IReadOnlyList<ConnectMissing>? missing = null)
    {
        var now = clock.GetUtcNow();
        await tx.ExecAsync("delete from connect_codes where lower(origin) = lower($1) or expires_at < $2", ct, grant.Request.Origin, now - ConnectRules.CodeRetention);
        var extras = grant.Request.ExtraValues.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(grant.Request.ExtraValues);
        await tx.ExecAsync("insert into connect_codes (hash, origin, name, return_uri, challenge, scopes, user_id, base_url, created_at, expires_at, client_id, new_key, extras, missing) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13::text::jsonb, $14)", ct,
            codeHash, grant.Request.Origin, grant.Request.Name, grant.Request.Return, grant.Request.Challenge, grant.Scopes, userId, grant.Iss, now, now + ConnectRules.CodeLifetime, grant.Request.ClientId, grant.Request.NewKey, extras,
            missing is { Count: > 0 } ? missing.Select(m => m.Scope + ":" + m.Code).ToArray() : null);
    }

    /// <summary>One lock per origin, taken first by everything that changes a grant (the exchange, the revoke, the unlink, the replay): the order is always this lock, then the rows, so a "before" read under it is the state the change really changes.</summary>
    private const string LockSql = "select pg_advisory_xact_lock(hashtextextended(lower($1), 0))";

    /// <summary>The administrator takes a key back (inside the write's transaction): the hash is cleared and the time noted. Null when there is no live app with this id. The lock of its origin is taken before the row changes.</summary>
    public async Task<ConnectedApp?> RevokeByIdAsync(SqlTx tx, Guid id, CancellationToken ct)
    {
        var origin = (await tx.QueryAsync("select origin from connected_apps where id = $1", r => r.GetString(0), ct, id)).FirstOrDefault();
        if (origin is null) return null;
        await tx.ExecAsync(LockSql, ct, origin);
        return (await tx.QueryAsync($"update connected_apps set key_hash = null, revoked_at = $2 where id = $1 and revoked_at is null returning {Columns}", Read, ct, id, clock.GetUtcNow())).FirstOrDefault();
    }

    /// <summary>
    /// The granter adds rights to a live link (decision 776), inside the write's transaction and under the lock of the origin, with no reconnect and no new key: only a live row (key not taken back) of this origin, only rights this app offers
    /// (<see cref="ConnectOptions.Scopes"/>, the same set the grant and the install are cut to; the row does not record more), only rights it does not hold yet. The rights only grow, the key and its hash stay as they are. One line <c>connect.widen</c>
    /// with the rights before and after (never a key), then <see cref="NotifyChangedAsync"/> in this transaction: if the hook throws, the widen is undone. Returns the row as it is now, or null when nothing changed (no such origin, taken back, nothing new that is allowed).
    /// </summary>
    public async Task<ConnectedApp?> WidenAsync(SqlTx tx, string origin, IReadOnlyList<string> addScopes, CancellationToken ct, string by = "(connect)", string? ip = null)
    {
        var offered = options.Scopes.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var wanted = addScopes.Where(offered.Contains).Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length == 0 || string.IsNullOrEmpty(origin)) return null;
        await tx.ExecAsync(LockSql, ct, origin);
        var live = (await tx.QueryAsync($"select {Columns} from connected_apps where lower(origin) = lower($1) and key_hash is not null and revoked_at is null", Read, ct, origin)).FirstOrDefault();
        if (live is null) return null;
        var add = wanted.Where(s => !live.Scopes.Contains(s, StringComparer.Ordinal)).ToArray();
        if (add.Length == 0) return null;
        var app = (await tx.QueryAsync($"update connected_apps set scopes = scopes || $2 where id = $1 and key_hash is not null and revoked_at is null returning {Columns}", Read, ct, live.Id, add)).FirstOrDefault();
        if (app is null) return null;
        await audit.AddAsync(tx, by, "connect.widen", ip, $"{app.Name} ({app.Origin}) scopes {string.Join(",", live.Scopes)} -> {string.Join(",", app.Scopes)}", ct);
        await NotifyChangedAsync(tx, app, live.Scopes, app.Scopes, ct);
        return app;
    }

    /// <summary>
    /// Takes back the key of every app this person had allowed (their access ends): under the lock of each origin, then <see cref="ConnectOptions.OnChanged"/> in the same transaction, as an unlink. Returns the names of the apps.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> RevokeGrantedByAsync(SqlTx tx, ConnectOptions options, Guid person, CancellationToken ct)
    {
        var names = new List<string>();
        var origins = await tx.QueryAsync("select origin from connected_apps where granted_by = $1 and key_hash is not null and revoked_at is null order by lower(origin)", static r => r.GetString(0), ct, person);
        foreach (var origin in origins)
        {
            await tx.ExecAsync(LockSql, ct, origin);
            var app = (await tx.QueryAsync($"update connected_apps set key_hash = null, revoked_at = now() where lower(origin) = lower($1) and granted_by = $2 and key_hash is not null and revoked_at is null returning {Columns}", Read, ct, origin, person)).FirstOrDefault();
            if (app is null) continue;
            names.Add(app.Name);
            if (options.OnChanged is { } hook) await hook(tx, app, app.Scopes, [], ct);
        }
        return names;
    }

    // ---- the exchange: a transaction of its own ----

    /// <summary>
    /// Redeems a code in one transaction: the row is used up by one update (two simultaneous presentations do not both get it). A wrong verifier or return address uses the code up all the same. A code that was redeemed before and is shown again
    /// with its verifier AND its return address (proof that the presenter is the holder of the exchange, a real replay) takes back what it made, if that key is still the app's current one; anybody who only knows the code takes back nothing.
    /// The person who allowed it must still be an active person who may connect apps (the permission of the settings): a code of a blocked, deleted or demoted administrator is invalid. The entry of the history commits or fails together with the key.
    /// </summary>
    public async Task<ConnectRedeemResult> RedeemAsync(string codeHash, string verifier, string canonicalReturn, string ip, string? heldKey, IReadOnlyCollection<string> declared, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        const string who = "(connect)";

        async Task<ConnectRedeemResult> End(ConnectRedeemResult result)
        {
            var entry = result.Outcome switch
            {
                ConnectRedeem.Ok => ("connect.exchange", $"{result.Redeemed!.App.Name} ({result.Redeemed.App.Origin}) scopes={string.Join(",", result.Redeemed.App.Scopes)}{(result.Redeemed.KeyKept ? " key kept" : " new key")}"),
                ConnectRedeem.Reused => ("connect.reuse", result.Revoked is { } r ? $"{r.Name} ({r.Origin}) key revoked" : "key was already replaced"),
                _ when result.Known => ("connect.failed", result.Why),
                _ => (null, null),
            };
            if (entry.Item1 is not null) await audit.AddAsync(conn, tx, who, entry.Item1, ip, entry.Item2, ct);
            await tx.CommitAsync(ct);
            return result;
        }

        string origin, name, ret, challenge, baseUrl; string[] scopes; Guid userId; string? clientId; bool newKey; string? extrasJson; string[] leftOut;
        await using (var cmd = conn.Cmd(tx, "update connect_codes set used = true, used_at = $2 where hash = $1 and not used and expires_at > $2 returning origin, name, return_uri, challenge, scopes, base_url, user_id, client_id, new_key, extras::text, missing", codeHash, now))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct))
            {
                await r.DisposeAsync();
                await using var find = conn.Cmd(tx, "select used, app_id, key_hash, challenge, return_uri, origin from connect_codes where hash = $1", codeHash);
                await using var fr = await find.ExecuteReaderAsync(ct);
                if (!await fr.ReadAsync(ct)) return new ConnectRedeemResult(ConnectRedeem.Invalid);          // nothing was issued: nothing to commit, nothing to write
                var wasUsed = fr.GetBoolean(0);
                var appId = fr.IsDBNull(1) ? (Guid?)null : fr.GetGuid(1);
                var keyHash = fr.TextOrNull(2);
                var proof = string.Equals(canonicalReturn, fr.GetString(4), StringComparison.Ordinal) && ConnectRules.VerifierMatches(verifier, fr.GetString(3));
                var codeOrigin = fr.GetString(5);
                await fr.DisposeAsync();
                if (!wasUsed) return await End(new ConnectRedeemResult(ConnectRedeem.Invalid, Known: true, Why: "expired"));
                if (appId is not { } id || keyHash is null || !proof) return await End(new ConnectRedeemResult(ConnectRedeem.Invalid, Known: true, Why: appId is null ? "failed earlier" : "used"));
                await using (var lk0 = conn.Cmd(tx, LockSql, codeOrigin)) await lk0.ExecuteNonQueryAsync(ct);
                var revoked = await Revoke(conn, tx, "update connected_apps set key_hash = null, revoked_at = $3 where id = $1 and key_hash = $2 returning " + Columns, ct, id, keyHash, now);
                // a replay that takes the key back changes the grant like an unlink: the granter learns of it in the same transaction
                if (revoked is not null) await NotifyChangedAsync(SqlTx.Over(conn, tx), revoked, revoked.Scopes, [], ct);
                return await End(new ConnectRedeemResult(ConnectRedeem.Reused, Known: true, Why: "replayed", Revoked: revoked));
            }
            origin = r.GetString(0); name = r.GetString(1); ret = r.GetString(2); challenge = r.GetString(3); scopes = r.GetFieldValue<string[]>(4); baseUrl = r.GetString(5); userId = r.GetGuid(6); clientId = r.TextOrNull(7); newKey = r.GetBoolean(8); extrasJson = r.TextOrNull(9); leftOut = r.IsDBNull(10) ? [] : r.GetFieldValue<string[]>(10);
        }
        // from here the code is used up, also when it is refused
        if (!string.Equals(canonicalReturn, ret, StringComparison.Ordinal) || !ConnectRules.VerifierMatches(verifier, challenge))
            return await End(new ConnectRedeemResult(ConnectRedeem.Invalid, Known: true, Why: "proof"));
        // the person who allowed it must still be there, active, and allowed to connect apps (the code lives only a minute, but a blocked or demoted administrator's grant is not honoured)
        string? state = null, role = null;
        // for share: an ending of this person's access at the same moment comes first (then the grantor is refused) or waits and takes the key back
        await using (var who1 = conn.Cmd(tx, "select state, coalesce(roles[1], '') from users where id = $1 and hub_ended_at is null for share", userId))
        await using (var wr = await who1.ExecuteReaderAsync(ct))
            if (await wr.ReadAsync(ct)) { state = wr.GetString(0); role = wr.GetString(1); }
        if (state != "active" || role is null || !permissions.Has(role, BasePermissions.Settings))
            return await End(new ConnectRedeemResult(ConnectRedeem.Invalid, Known: true, Why: "grantor"));

        // ONE statement decides (see MakeAsync): the key is KEPT only when the asking app PROVED it holds it
        await using (var lk = conn.Cmd(tx, LockSql, origin)) await lk.ExecuteNonQueryAsync(ct);
        // a right may have become impossible since the person allowed it (decision 1057): it is left out BEFORE anything is written, so no hook ever half-writes it
        var off = await options.UnavailableAsync(scopes, origin, ct);
        var missing = leftOut.Select(m => m.Split(':', 2)).Where(p => p.Length == 2).Select(p => new ConnectMissing(p[0], p[1])).Concat(scopes.Where(off.ContainsKey).Select(s => new ConnectMissing(s, off[s].Code))).ToList();
        var asked = scopes;
        scopes = [.. scopes.Where(s => !off.ContainsKey(s))];
        if (scopes.Length == 0 && (newKey || !await HoldsAnyAsync(conn, tx, origin, asked, ct)))
            return await End(new ConnectRedeemResult(ConnectRedeem.Unavailable, Known: true, Why: "nothing to give"));
        var extras = ReadExtras(extrasJson);
        var made = await MakeAsync(conn, tx, new Make(origin, name, ret, scopes, userId, baseUrl, clientId, newKey, heldKey, ConnectGrant.Consent, extras), declared, now, ct);
        // the row of the code keeps the app and the hash of the key THIS code made (null when it made none: a replay of it then takes nothing back)
        await using (var done = conn.Cmd(tx, "update connect_codes set app_id = $2, key_hash = $3 where hash = $1", codeHash, made.App.Id, made.Key is null ? null : ConnectRules.Hash(made.Key))) await done.ExecuteNonQueryAsync(ct);
        return await End(new ConnectRedeemResult(ConnectRedeem.Ok, new ConnectRedeemed(made.App.Id, made.App.Scopes, made.Key, baseUrl, made.App, made.Extra, Left(missing, made.App.Scopes)), Known: true));
    }

    /// <summary>What the answer names as missing: a right the key holds anyway (from an earlier connect) is not missing.</summary>
    private static IReadOnlyList<ConnectMissing>? Left(List<ConnectMissing> missing, string[] holds)
    {
        var left = missing.Where(m => !holds.Contains(m.Scope, StringComparer.Ordinal)).DistinctBy(m => m.Scope).ToList();
        return left.Count == 0 ? null : left;
    }

    /// <summary>Whether the live key of this origin already holds one of these rights (under the lock of the origin): then an answer still gives something of what was asked.</summary>
    private static async Task<bool> HoldsAnyAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string origin, string[] asked, CancellationToken ct)
    {
        await using var cmd = conn.Cmd(tx, "select scopes && $2 from connected_apps where lower(origin) = lower($1) and key_hash is not null and revoked_at is null", origin, asked);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    private static IReadOnlyDictionary<string, string> ReadExtras(string? json)
    {
        if (json is null) return new Dictionary<string, string>();
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []; }
        catch (System.Text.Json.JsonException) { return new Dictionary<string, string>(); }
    }

    /// <summary>What a grant makes: one origin, the rights, who allowed it (null for an install), this app's address, the id at the hub, a new key asked for, the key the app proved it holds, and how it came.</summary>
    private sealed record Make(string Origin, string Name, string Return, string[] Scopes, Guid? GrantedBy, string BaseUrl, string? ClientId, bool NewKey, string? HeldKey, string Via, IReadOnlyDictionary<string, string> Extras);

    private sealed record Made(ConnectedApp App, string? Key, IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode?>? Extra);

    /// <summary>
    /// The write of a grant, the same for a consent and an install, inside the transaction and under the lock of the origin (the caller took it): ONE statement decides, so two exchanges of one origin at the same moment cannot both rotate the key. The origin has one row.
    /// The key is KEPT only when the asking app PROVED it holds it: it sent the marker keyKeep=1 and the live key of this origin as Bearer (compared through the stored hash), and the code did not ask for a new one (newKey=1). Anything else makes a fresh key. While the key
    /// is live and not asked to be renewed the rights only grow: the union of what it held and what this grant adds, cut to what this app declares now (a dropped scope does not live on). A revoked key, or newKey=1 (a rotation after a suspected leak must be able to
    /// narrow), leaves only the rights of this grant. An install is always a new key. Then the hooks: OnChanged when the rights changed, OnGranted always (decision 405); a throw undoes the whole exchange.
    /// </summary>
    private async Task<Made> MakeAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Make m, IReadOnlyCollection<string> declared, DateTimeOffset now, CancellationToken ct)
    {
        // the rights the origin held before (none when its key was taken back); one lock per origin, so the "before" is the state this exchange really changes
        string[] before = [];
        Guid? grantedByBefore = null;
        await using (var bc = conn.Cmd(tx, "select scopes, granted_by from connected_apps where lower(origin) = lower($1) and key_hash is not null and revoked_at is null", m.Origin))
        await using (var br = await bc.ExecuteReaderAsync(ct))
            if (await br.ReadAsync(ct)) (before, grantedByBefore) = (br.GetFieldValue<string[]>(0), br.IsDBNull(1) ? null : br.GetGuid(1));
        var key = ConnectRules.NewKey();
        var keyHashNew = ConnectRules.Hash(key);
        var heldHash = m.HeldKey is null ? null : ConnectRules.Hash(m.HeldKey);
        ConnectedApp app;
        string? keyHashNow;
        await using (var up = conn.Cmd(tx, $@"insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, granted_by, linked_at, client_id, base_url) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
            on conflict (lower(origin)) do update set name = excluded.name, return_uri = excluded.return_uri, granted_by = excluded.granted_by, linked_at = excluded.linked_at, client_id = excluded.client_id, base_url = excluded.base_url,
              scopes = case when connected_apps.key_hash is not null and connected_apps.revoked_at is null and not $11
                            then array(select t.s from unnest(connected_apps.scopes || excluded.scopes) with ordinality as t(s, n) where t.s = any($13) group by t.s order by min(t.n)) else excluded.scopes end,
              key_hash = case when connected_apps.key_hash is not null and connected_apps.revoked_at is null and not $11 and connected_apps.key_hash = $12 then connected_apps.key_hash else excluded.key_hash end,
              revoked_at = null
            returning {Columns}, key_hash",
            Ids.New(), m.Origin, m.Name, m.Return, m.Scopes, keyHashNew, m.GrantedBy, now, m.ClientId, m.BaseUrl, m.NewKey, heldHash, declared.ToArray()))
        await using (var ur = await up.ExecuteReaderAsync(ct))
        {
            await ur.ReadAsync(ct);
            app = Read(ur);
            keyHashNow = ur.TextOrNull(9);
        }
        var made = keyHashNow == keyHashNew;
        var over = SqlTx.Over(conn, tx);
        if (options.OnChanged is not null && !before.OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(app.Scopes.OrderBy(s => s, StringComparer.Ordinal), StringComparer.Ordinal))
            await NotifyChangedAsync(over, app, before, app.Scopes, ct);
        var extra = options.OnGranted is { } granted ? await granted(over, new ConnectGrant(app, made, m.Via, m.GrantedBy, m.Extras) { ScopesBefore = before, GrantedByBefore = grantedByBefore }, ct) : null;
        return new Made(app, made ? key : null, extra);
    }

    /// <summary>
    /// The install grant (decision 405, CONTRACT-03): the app the Docker app installs asks for its key with an install code of the granter, no browser and no person. One transaction under the lock of the origin: the granter's hook (<see cref="ConnectOptions.Install"/>)
    /// checks and spends the code and says what it stands for; the key is always a fresh one (an install never keeps an old key, so the app that is installed holds the only live key), made like the consent's, with the same hooks. A refusal of the hook is
    /// committed with what the hook wrote (a wrong try may burn the code) and has a history line when the code was one the granter made; a hook that throws, or a grant the rules cannot use (no right the app declares, an address that does not pass, an extra that is not declared),
    /// undoes everything: no key, the code is as it was. The history line names the app and its rights, never the code or a key.
    /// </summary>
    public async Task<ConnectRedeemResult> InstallAsync(ConnectInstallInput input, string ip, IReadOnlyCollection<string> declared, CancellationToken ct)
    {
        var hook = options.Install ?? throw new InvalidOperationException("Connect: no install hook.");
        var now = clock.GetUtcNow();
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        const string who = "(connect)";
        await using (var lk = conn.Cmd(tx, LockSql, input.Origin)) await lk.ExecuteNonQueryAsync(ct);
        ConnectedApp? existing = null;
        await using (var ec = conn.Cmd(tx, $"select {Columns} from connected_apps where lower(origin) = lower($1) and key_hash is not null and revoked_at is null", input.Origin))
        await using (var er = await ec.ExecuteReaderAsync(ct))
            if (await er.ReadAsync(ct)) existing = Read(er);
        var over = SqlTx.Over(conn, tx);
        var result = await hook(over, new ConnectInstallCall(input.Code, input.Origin, ip, existing), ct);
        if (result.Grant is not { } grant)
        {
            if (result.Known) await audit.AddAsync(conn, tx, who, "connect.failed", ip, "install: " + ReasonOf(result.Why), ct);
            await tx.CommitAsync(ct);
            return new ConnectRedeemResult(ConnectRedeem.Invalid, Known: result.Known, Why: ReasonOf(result.Why));
        }
        var scopes = grant.Scopes.Where(declared.Contains).Distinct(StringComparer.Ordinal).ToArray();
        if (scopes.Length == 0) throw new InvalidOperationException("Connect: the install grant holds no right this app declares.");
        var name = string.IsNullOrWhiteSpace(grant.Name) ? (Uri.TryCreate(input.Origin, UriKind.Absolute, out var u) ? u.Authority : input.Origin) : grant.Name.Trim();
        if (ConnectRules.NameProblem(name) is not null) throw new InvalidOperationException("Connect: the name of the install grant is not valid.");
        if (grant.ClientId is not null && !ConnectRules.ClientIdOk(grant.ClientId)) throw new InvalidOperationException("Connect: the client id of the install grant is not valid.");
        var baseUrl = grant.Base is null ? input.RequestBase : ConnectRules.OriginOf(grant.Base);
        if (baseUrl is null || ConnectRules.IssProblem(baseUrl) is not null) throw new InvalidOperationException("Connect: the address of this app for an install is not usable (name it in the grant, it must be https).");
        var extras = grant.Extras ?? new Dictionary<string, string>();
        var (checkedExtras, problem) = ConnectRules.CheckExtras(options.Extras, n => extras.TryGetValue(n, out var v) ? v : null, input.Origin);
        if (problem is not null || checkedExtras.Count != extras.Count || options.CheckExtras?.Invoke(scopes, checkedExtras) is not null)
            throw new InvalidOperationException("Connect: the extras of the install grant are not valid.");

        // what cannot be given now is left out (decision 1057); with nothing left nothing is committed, so the install code stays as it was
        var off = await options.UnavailableAsync(scopes, input.Origin, ct);
        var missing = scopes.Where(off.ContainsKey).Select(s => new ConnectMissing(s, off[s].Code)).ToList();
        scopes = [.. scopes.Where(s => !off.ContainsKey(s))];
        if (scopes.Length == 0) return new ConnectRedeemResult(ConnectRedeem.Unavailable, Known: true, Why: "nothing to give");

        // no person allowed it and no return address exists: the origin stands for it (a later consent through the page with another address then needs the person's tick)
        var made = await MakeAsync(conn, tx, new Make(input.Origin, name, input.Origin, scopes, null, baseUrl, grant.ClientId, NewKey: true, HeldKey: null, ConnectGrant.Install, checkedExtras), declared, now, ct);
        await audit.AddAsync(conn, tx, who, "connect.installed", ip, $"{made.App.Name} ({made.App.Origin}) scopes={string.Join(",", made.App.Scopes)}", ct);
        await tx.CommitAsync(ct);
        return new ConnectRedeemResult(ConnectRedeem.Ok, new ConnectRedeemed(made.App.Id, made.App.Scopes, made.Key, baseUrl, made.App, made.Extra, Left(missing, made.App.Scopes)), Known: true);
    }

    /// <summary>
    /// A key this app makes for a granter on its own (no page, no person, no code): the same row and the same write as a connect makes (<see cref="MakeAsync"/>: the one statement, then <see cref="ConnectOptions.OnChanged"/> and
    /// <see cref="ConnectOptions.OnGranted"/> with <see cref="ConnectGrant.Own"/>), in ONE transaction under the lock of the origin, with a line <c>connect.own_key</c> in the history (the name, the origin and the rights, never the key). The key is always a fresh one:
    /// a key of this origin that stood is replaced and stops working. Only rights the app declares (<see cref="ConnectOptions.Scopes"/>) may be given, at least one; <paramref name="baseUrl"/> is this app's own address (an https origin, or http for this machine).
    /// Returns the key, once, or the refusal. Used by <see cref="HubGrantKeys"/>.
    /// </summary>
    /// <summary>What the origin of an own key ends with: its row is apart from the one a connect of that granter makes.</summary>
    public const string OwnSuffix = "#own-key";

    public async Task<Result<string>> MakeOwnKeyAsync(string origin, string name, string baseUrl, IReadOnlyList<string> scopes, CancellationToken ct)
    {
        // the own key has a row of its own (the origin of the granter plus a fixed suffix), so the grant the granter holds through a connect (its rights, its client id, its key) is never touched
        var granter = origin;
        var declared = options.Scopes.Select(s => s.Key).ToArray();
        var wanted = scopes.Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length == 0 || wanted.Any(s => !declared.Contains(s, StringComparer.Ordinal))) return Error.Invalid("connect.scope", "A key can only hold rights this app declares.");
        if (ConnectRules.OriginOf(origin) != origin || ConnectRules.NameProblem(name) is not null) return Error.Invalid("connect.own_origin", "The origin or the name of the key is not valid.");
        if (ConnectRules.IssProblem(baseUrl) is not null) return Error.Conflict("connect.address", "This app has no address a key could name.");
        var now = clock.GetUtcNow();
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        origin += OwnSuffix;
        await using (var lk = conn.Cmd(tx, LockSql, origin)) await lk.ExecuteNonQueryAsync(ct);
        var made = await MakeAsync(conn, tx, new Make(origin, name + " (own key)", granter, wanted, null, baseUrl, null, NewKey: true, HeldKey: null, ConnectGrant.Own, new Dictionary<string, string>()), declared, now, ct);
        await audit.AddAsync(conn, tx, "(connect)", "connect.own_key", null, $"{name} ({granter}) scopes={string.Join(",", made.App.Scopes)}", ct);
        await tx.CommitAsync(ct);
        return made.Key ?? throw new InvalidOperationException("Connect: a new key was asked for and none was made.");
    }

    /// <summary>The short word a hook gives for a refusal, as the history may hold it: letters, digits, space, dash, underscore and dot, at most 40; anything else is "refused".</summary>
    private static string ReasonOf(string? why) => why is { Length: >= 1 and <= 40 } && why.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') ? why : "refused";

    private static async Task<ConnectedApp?> Revoke(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken ct, params object?[] args)
    {
        await using var cmd = conn.Cmd(tx, sql, args);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    /// <summary>Takes back the key of the app that holds it (the app unlinks itself): the hash is cleared and the time noted, and the history entry commits with it. Null when no live key matches.</summary>
    public async Task<ConnectedApp?> RevokeByKeyAsync(string key, string ip, CancellationToken ct)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var hash = ConnectRules.Hash(key);
        string? origin = null;
        await using (var find = conn.Cmd(tx, "select origin from connected_apps where key_hash = $1 and revoked_at is null", hash))
        await using (var fr = await find.ExecuteReaderAsync(ct))
            if (await fr.ReadAsync(ct)) origin = fr.GetString(0);
        if (origin is not null) await using (var lk = conn.Cmd(tx, LockSql, origin)) await lk.ExecuteNonQueryAsync(ct);
        var app = origin is null ? null : await Revoke(conn, tx, "update connected_apps set key_hash = null, revoked_at = $2 where key_hash = $1 and revoked_at is null returning " + Columns, ct, hash, clock.GetUtcNow());
        if (app is not null)
        {
            await audit.AddAsync(conn, tx, "(connect)", "connect.unlink", ip, $"{app.Name} ({app.Origin})", ct);
            await NotifyChangedAsync(SqlTx.Over(conn, tx), app, app.Scopes, [], ct);
        }
        await tx.CommitAsync(ct);
        return app;
    }
}

/// <summary>
/// What the app's own doors ask of a connected app's key (SEC-07, CONTRACT-03): a key of a connected app that is not revoked and holds a scope. Used inside the check of an <c>ApiDoor</c>
/// (<c>new ApiDoor("/api/things", ctx => connected.PassAsync(ctx, "things.read"), 4096)</c>): the door stays the app's own, this class only answers whether the bearer key is one this app gave. It reads the database itself (it is the check of a door,
/// not a service). The limits protect the database and never lock a right key out: a key that is a live key of this app passes whatever other callers from the same address did wrong; only requests that fail are counted (per address, in a bucket
/// of their own for each scope, apart from the sign-in's and from the unlink's) and a locked address gets its failing requests refused without a count; at most 16 checks of one bucket run at the same moment. A valid key that lacks the scope is a refusal and counts as nothing.
/// </summary>
public sealed class ConnectedApps(NpgsqlDataSource db, LoginLimiter limiter, ConnectOptions options)
{
    private const string ItemKey = "base.connected-app";
    private const int MaxRunning = 16;

    /// <summary>The bearer key of a request (<c>Authorization: Bearer …</c>), or null.</summary>
    public static string? BearerOf(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && header.Length > 7 && header.Length <= 200 ? header[7..].Trim() : null;
    }

    /// <summary>The connected app that holds this key (not revoked), whatever its scopes; null for any other value. No limit here: it is the bare lookup.</summary>
    public async ValueTask<ConnectedApp?> FindAsync(string? bearer, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(bearer) || bearer.Length > 200 || !bearer.StartsWith(ConnectRules.KeyPrefix, StringComparison.Ordinal)) return null;
        return (await db.QueryAsync($"select {ConnectStore.Columns} from connected_apps where key_hash = $1 and revoked_at is null", ConnectStore.Read, ct, ConnectRules.Hash(bearer))).FirstOrDefault();
    }

    /// <summary>
    /// The connected app that holds this key and the scope; null otherwise (a wrong key, a revoked one, a scope it does not hold). With <paramref name="client"/> (the address key of the caller) the wrong keys are counted and limited like at a door,
    /// in the bucket of this scope; without it nothing is counted (the caller has no address to count by).
    /// </summary>
    public async ValueTask<ConnectedApp?> CheckAsync(string? bearer, string scope, CancellationToken ct = default, string? client = null) =>
        client is null ? Scoped(await FindAsync(bearer, ct), scope) : await CheckLimitedAsync(bearer, scope, "ip:connect-door:" + scope + ":" + client, ct);

    // a scope the app no longer declares (ConnectOptions.Scopes) opens nothing, whatever an old row still holds (decision 369); an app that offers no connect has no declared list, so nothing is cut
    private ConnectedApp? Scoped(ConnectedApp? app, string scope) =>
        app is not null && app.Scopes.Contains(scope, StringComparer.Ordinal) && (!options.Enabled || options.Scopes.Any(s => s.Key == scope)) ? app : null;

    private async ValueTask<ConnectedApp?> CheckLimitedAsync(string? bearer, string scope, string bucket, CancellationToken ct)
    {
        if (!limiter.TryBegin(bucket, MaxRunning)) return null;
        try
        {
            var app = await FindAsync(bearer, ct);
            if (app is null)
            {
                if (limiter.Wait(bucket) <= TimeSpan.Zero) limiter.Fail(bucket);       // a locked address is not counted again
                return null;
            }
            return Scoped(app, scope);
        }
        finally { limiter.End(bucket); }
    }

    /// <summary>
    /// The check of a door: true when the request carries the key of a connected app with this scope. The app that passed is available as <see cref="Current"/> for the rest of the request.
    /// </summary>
    public async ValueTask<bool> PassAsync(HttpContext ctx, string scope)
    {
        var app = await CheckLimitedAsync(BearerOf(ctx.Request), scope, LimitKey(ctx, "door:" + scope), ctx.RequestAborted);
        if (app is null) return false;
        ctx.Items[ItemKey] = app;
        return true;
    }

    /// <summary>The connected app that passed <see cref="PassAsync"/> in this request, or null.</summary>
    public static ConnectedApp? Current(HttpContext ctx) => ctx.Items.TryGetValue(ItemKey, out var app) ? app as ConnectedApp : null;

    /// <summary>The key of the limiter for wrong keys of this client in the bucket <paramref name="kind"/> (<c>me</c> for the unlink, <c>door:&lt;scope&gt;</c> for an app's door).</summary>
    public static string LimitKey(HttpContext ctx, string kind) => "ip:connect-" + kind + ":" + (ctx.RequestServices.GetService<Base.Service.IClientReader>()?.Read(ctx).Address ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "?");
}
