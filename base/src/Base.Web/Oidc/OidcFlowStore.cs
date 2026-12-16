using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Web;

public sealed record OidcFlow(string Nonce, string Verifier, string RedirectUri, string BrowserHash, string? Back = null);

/// <summary>
/// The outside sign-ins that are under way (AUTH-19), as the hub's are (<see cref="HubFlowStore"/>) but in a table of their own, so a flow of one can never be taken as the other: a random state (only its hash is stored), the nonce, the PKCE verifier (encrypted)
/// and the hash of a cookie that binds the flow to the browser that started it. A flow lives ten minutes and is used once: it is deleted in the same statement that reads it. The logout tokens seen are kept here too, until they could no longer be accepted.
/// </summary>
public sealed class OidcFlowStore(NpgsqlDataSource db, SecretBox box, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = HubFlowStore.Lifetime;

    public static string Hash(string value) => HubFlowStore.Hash(value);

    /// <param name="back">where the page goes after the sign-in (a path of this server, checked by the caller)</param>
    public async Task CreateAsync(string state, string browser, string nonce, string verifier, string redirectUri, string? back, CancellationToken ct = default)
    {
        var id = Ids.New();
        var now = clock.GetUtcNow();
        await db.ExecAsync("delete from oidc_flows where expires_at < $1", ct, now);
        await db.ExecAsync("insert into oidc_flows (id, state_hash, browser_hash, nonce, verifier, redirect_uri, expires_at, back) values ($1, $2, $3, $4, $5, $6, $7, $8)", ct,
            id, Hash(state), Hash(browser), nonce, Convert.ToBase64String(box.Encrypt(verifier, id)), redirectUri, now + Lifetime, back);
    }

    /// <summary>Takes the flow for this state (and removes it), or null when there is none, it is used, or it ran out.</summary>
    public async Task<OidcFlow?> TakeAsync(string state, CancellationToken ct = default)
    {
        await using var cmd = db.Cmd("delete from oidc_flows where state_hash = $1 returning id, browser_hash, nonce, verifier, redirect_uri, expires_at, back", Hash(state));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct) || r.Time(5) < clock.GetUtcNow()) return null;
        string? verifier;
        try { verifier = box.Decrypt(Convert.FromBase64String(r.GetString(3)), r.GetGuid(0)); } catch (FormatException) { return null; }
        return verifier is null ? null : new OidcFlow(r.GetString(2), verifier, r.GetString(4), r.GetString(1), r.TextOrNull(6));
    }

    /// <summary>Notes a logout token's <c>jti</c> until <paramref name="until"/> plus five minutes. False when it was seen before (a repeated token ends nothing).</summary>
    public Task<bool> RememberLogoutAsync(string jti, DateTimeOffset until, CancellationToken ct = default) =>
        db.InTransactionAsync((conn, tx) => RememberLogoutAsync(conn, tx, jti, until, ct), ct);

    /// <summary>The same inside a transaction of the caller: the back-channel logout notes the token and ends the sessions in one, so a failure leaves the <c>jti</c> unused for the provider's retry.</summary>
    public async Task<bool> RememberLogoutAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, string jti, DateTimeOffset until, CancellationToken ct = default)
    {
        await conn.ExecAsync(tx, "delete from oidc_logout_tokens where expires_at < $1", ct, clock.GetUtcNow());
        return await conn.ExecAsync(tx, "insert into oidc_logout_tokens (jti_hash, expires_at) values ($1, $2) on conflict do nothing", ct, Hash(jti), until + TimeSpan.FromMinutes(5)) == 1;
    }
}
