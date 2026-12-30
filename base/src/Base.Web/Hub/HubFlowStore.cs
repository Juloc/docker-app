using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Web;

public sealed record HubFlow(string Nonce, string Verifier, string RedirectUri, string BrowserHash, string? Back = null, bool Silent = false, Guid? JoinUser = null);

/// <summary>
/// The sign-ins that are under way: a random state (only its hash is stored), the nonce, the PKCE verifier (encrypted) and the hash of a cookie that binds the
/// flow to the browser that started it. A flow lives ten minutes and is used once: it is deleted in the same statement that reads it.
/// </summary>
public sealed class HubFlowStore(NpgsqlDataSource db, SecretBox box, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <param name="back">where the page goes after the sign-in (a path of this server, checked by the caller)</param>
    /// <param name="silent">the hub was asked with <c>prompt=none</c> (decision 758): an answer that says the person has to be asked is no failure</param>
    /// <param name="join">the signed-in person who began the flow from their settings ("Connect"): only that account may be joined by what comes back</param>
    public async Task CreateAsync(string state, string browser, string nonce, string verifier, string redirectUri, CancellationToken ct = default, string? back = null, bool silent = false, Guid? join = null)
    {
        var id = Ids.New();
        var now = clock.GetUtcNow();
        await db.ExecAsync("delete from hub_flows where expires_at < $1", ct, now);
        await db.ExecAsync("insert into hub_flows (id, state_hash, browser_hash, nonce, verifier, redirect_uri, expires_at, back, silent, join_user) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)", ct,
            id, Hash(state), Hash(browser), nonce, Convert.ToBase64String(box.Encrypt(verifier, id)), redirectUri, now + Lifetime, back, silent, join);
    }

    /// <summary>Takes the flow for this state (and removes it), or null when there is none, it is used, or it ran out.</summary>
    public async Task<HubFlow?> TakeAsync(string state, CancellationToken ct = default)
    {
        await using var cmd = db.Cmd("delete from hub_flows where state_hash = $1 returning id, browser_hash, nonce, verifier, redirect_uri, expires_at, back, silent, join_user", Hash(state));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct) || r.Time(5) < clock.GetUtcNow()) return null;
        string? verifier;
        try { verifier = box.Decrypt(Convert.FromBase64String(r.GetString(3)), r.GetGuid(0)); } catch (FormatException) { return null; }
        return verifier is null ? null : new HubFlow(r.GetString(2), verifier, r.GetString(4), r.GetString(1), r.TextOrNull(6), r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetGuid(8));
    }

    /// <summary>Notes a token of the hub's order about its Google grant (decision 892). False when it was seen before. The same table as the logout tokens, the ids kept apart.</summary>
    public Task<bool> RememberGrantAsync(string jti, DateTimeOffset until, CancellationToken ct = default) => RememberLogoutAsync("google-grant\n" + jti, until, ct);

    /// <summary>The same for the hub's order about a person's AI switches (decision 1064).</summary>
    public Task<bool> RememberAiChoiceAsync(string jti, DateTimeOffset until, CancellationToken ct = default) => RememberLogoutAsync("ai-choice\n" + jti, until, ct);

    /// <summary>Notes a logout token. False when it was seen before (a repeated token ends nothing).</summary>
    public async Task<bool> RememberLogoutAsync(string jti, DateTimeOffset until, CancellationToken ct = default)
    {
        await db.ExecAsync("delete from hub_logout_tokens where expires_at < $1", ct, clock.GetUtcNow());
        return await db.ExecAsync(RememberSql, ct, Hash(jti), until + TimeSpan.FromMinutes(5)) == 1;
    }

    private const string RememberSql = "insert into hub_logout_tokens (jti_hash, expires_at) values ($1, $2) on conflict do nothing";

    /// <summary>The same inside a transaction of the caller: the note stays only if what the token does is committed.</summary>
    public async Task<bool> RememberLogoutAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string jti, DateTimeOffset until, CancellationToken ct = default) =>
        await conn.ExecAsync(tx, RememberSql, ct, Hash(jti), until + TimeSpan.FromMinutes(5)) == 1;
}
