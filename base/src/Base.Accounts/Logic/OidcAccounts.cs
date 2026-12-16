using Base.Core;
using Base.Data;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The accounts side of "Sign in through an outside OpenID Connect provider" (AUTH-19): the person of the provider becomes a person here by (issuer, sub) only, NEVER by name or by e-mail; an unknown pair makes a new person the way a person of the hub is made.
/// The role comes from the provider's role claim (<c>OIDC_ROLE_CLAIM</c>: <c>role</c>, <c>roles</c> or <c>groups</c>) at every sign-in: the first value that is one of the app's role keys; values that are no role of this app give the least powerful role, and no claim at all gives a new person that role and an existing one keeps theirs.
/// A blocked person stays out. Of the provider's token only the ID token stays, on the session row, as the hint for its end-session; what it says about entitlements and quotas is stored on the person for an app to read and has no other effect.
/// </summary>
public sealed class OidcAccounts(NpgsqlDataSource db, UserStore users, SessionStore sessions, AuditStore audit, AppRoles roles, ILogger<OidcAccounts> log)
{
    private static readonly Error NoAccess = Error.Forbidden("oidc.no_access", "The outside sign-in gave no access here, or you are blocked.");
    private static readonly Error NoAdminYet = Error.Forbidden("oidc.no_admin_yet", "No administrator exists yet, and the outside sign-in did not give the role admin.");

    /// <summary>The role this sign-in gives: the first value of the claim that is a role of the app (unknown ones are ignored), else the least powerful role (never admin by a guess); null when the provider sent no value.</summary>
    public string? RoleFor(IReadOnlyList<string> claims) => RoleFor(roles, claims);

    /// <summary>The same as a pure function of the app's roles and the values.</summary>
    public static string? RoleFor(AppRoles roles, IReadOnlyList<string> claims) => claims.Count == 0 ? null : claims.FirstOrDefault(roles.Knows) ?? roles.Least.Key;

    public async Task<Result<SignedIn>> SignInAsync(OidcIdentity who, string ip, string? userAgent, CancellationToken ct = default)
    {
        var given = RoleFor(who.RoleClaims);
        if (who.RoleClaims.Count > 0 && !who.RoleClaims.Any(roles.Knows)) log.LogWarning("Outside sign-in: none of the role values ('{Role}') is a role of this app, the least powerful role is given", Truncate(who.RoleClaims[0]));
        var user = await users.FindByOidcAsync(who.Issuer, who.Sub, ct);
        // the same rule as AUTH-09: while nobody administers this app, only a person who comes with the role admin may come in (and the first one becomes the administrator); nobody else is made a person before that
        if (user is null || user.State == PersonState.Active)
        {
            if (given != Roles.Admin && await users.CountActiveAdminsAsync(ct) == 0)
            {
                log.LogWarning("Outside sign-in refused: no administrator exists yet and the role is not admin");
                await AuditAsync("oidc", "oidc.refused", ip, "no administrator yet");
                return NoAdminYet;
            }
        }
        if (user is null)
        {
            user = await CreateAsync(who, given ?? roles.Least.Key, ct);
            await AuditAsync(user.Name, "oidc.created", ip, user.Role);
        }
        else if (user.State != PersonState.Active)
        {
            log.LogWarning("Outside sign-in refused: {User} is blocked here", user.Name);
            await AuditAsync(user.Name, "oidc.refused", ip);
            return NoAccess;
        }
        else if (given is not null && user.Role != given)
        {
            // the provider decides the role, as the hub does (decision 384): the protection of the last administrator is for changes made inside the app; the emergency access (AUTH-16) is the way back
            await users.SetRoleByHubAsync(user.Id, given, ct);
            await AuditAsync(user.Name, "person.role", ip, $"by the outside sign-in, {user.Role} to {given}");
            user = user with { Roles = [given] };
        }
        await users.SetOidcClaimsAsync(user.Id, who.Entitlements, who.Quotas, ct);
        var token = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: who.AuthTime, oidcSid: who.Sid, oidcHint: who.IdToken);
        await AuditAsync(user.Name, "oidc.login", ip);
        log.LogInformation("Signed in through the outside sign-in: {User} from {Ip}", user.Name, ip);
        return new SignedIn(user.Name, [user.Role!], token, 0);
    }

    private async Task<UserRow> CreateAsync(OidcIdentity who, string role, CancellationToken ct)
    {
        // the name is only a label here: no sign-in by name for these people, and never a link to an existing local account of the same name
        var baseName = PasswordPolicy.NormalizeUserName(who.Name) ?? "outside-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(who.Issuer + "\n" + who.Sub)))[..8];
        for (var i = 0; i < 20; i++)
        {
            var name = i == 0 ? baseName : (baseName.Length > 28 ? baseName[..28] : baseName) + "-" + (i + 1);
            if (await users.CreateOidcPersonAsync(name, role, who.Issuer, who.Sub, who.Entitlements, who.Quotas, ct) is { } created) return created;
            // taken: by another person, or by the same person signing in twice at once
            if (await users.FindByOidcAsync(who.Issuer, who.Sub, ct) is { } same) return same;
        }
        throw new InvalidOperationException("No free name for a person of the outside sign-in.");
    }

    /// <summary>
    /// Back-channel logout: ends the sessions made for that provider session and/or person. <paramref name="remember"/> notes the logout token's <c>jti</c> as seen (false: it was seen before) and runs in the SAME transaction
    /// as the ending, so a failure of either leaves the <c>jti</c> unused for the provider's retry (AUTH-19). Returns how many sessions ended, or null when the token was seen before (nothing is ended then).
    /// </summary>
    public async Task<int?> EndSessionsAsync(string issuer, string? sid, string? sub, Func<NpgsqlConnection, NpgsqlTransaction, Task<bool>> remember, CancellationToken ct = default)
    {
        var done = await db.InTransactionAsync<int?>(async (conn, tx) => await remember(conn, tx) ? await sessions.DeleteByOidcAsync(conn, tx, issuer, sid, sub, ct) : null, ct);
        if (done is not { } ended) return null;
        if (ended > 0 && sub is not null && await users.FindByOidcAsync(issuer, sub, ct) is { } user) await AuditAsync(user.Name, "oidc.logout", null, ended.ToString());
        log.LogInformation("Back-channel logout of the outside sign-in: {Count} session(s) ended", ended);
        return ended;
    }

    private static string Truncate(string? s) => s is null ? "" : s.Length <= 30 ? s : s[..30];

    private async Task AuditAsync(string user, string evt, string? ip, string? detail = null)
    {
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }
}
