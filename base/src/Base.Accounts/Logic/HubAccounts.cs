using Base.Core;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>
/// The accounts side of "Sign in through the hub" (AUTH-13): the person of the centre becomes a person here, by <c>sub</c> only (never by name or mail),
/// the role comes from the centre at every sign-in, and then the app makes its OWN session, exactly as after a password. Of the centre's token only the ID token stays, as the hint for its sign-out (AUTH-14).
/// </summary>
public sealed class HubAccounts(UserStore users, SessionStore sessions, AuditStore audit, AppRoles roles, ILogger<HubAccounts> log)
{
    private static readonly Error NoAccess = Error.Forbidden("hub.no_access", "The central sign-in gave no role this app knows.");
    private static readonly Error NoAdminYet = Error.Forbidden("hub.no_admin_yet", "No administrator exists yet, and the central sign-in did not give the role admin.");
    private static readonly Error Other = Error.Forbidden("hub.other", "The hub signed in another person than the one who asked to confirm.");

    /// <param name="confirm">set when the sign-in only confirms the person of a session (AUTH-15): the hub must have signed in that same person, and their old
    /// session is replaced by the new one</param>
    public async Task<Result<SignedIn>> SignInAsync(HubIdentity who, string ip, string? userAgent, CancellationToken ct = default, HubConfirm? confirm = null)
    {
        if (confirm is not null && (await users.FindByHubSubAsync(who.Sub, ct))?.Id != confirm.UserId)
        {
            log.LogWarning("Central confirmation refused: the hub signed in another person");
            return Other;
        }
        if (!roles.Knows(who.Role))
        {
            log.LogWarning("Central sign-in refused: the role '{Role}' is not known to this app", Truncate(who.Role));
            return NoAccess;
        }
        // AUTH-09: while nobody administers this app, only the role admin (the owner of the hub) may come in, and the first one becomes the administrator; nobody else is made a person before that
        if (who.Role != Base.Service.Permissions.AdminRole && await users.CountActiveAdminsAsync(ct) == 0)
        {
            log.LogWarning("Central sign-in refused: no administrator exists yet and the role '{Role}' is not admin", Truncate(who.Role));
            await AuditAsync("hub", "hub.refused", ip, "no administrator yet");
            return NoAdminYet;
        }
        var user = await users.FindByHubSubAsync(who.Sub, ct);
        if (user is null)
        {
            user = await CreateAsync(who, ct);
            await AuditAsync(user.Name, "hub.created", ip, who.Role);
        }
        else if (user.State != PersonState.Active)
        {
            log.LogWarning("Central sign-in refused: {User} is blocked here", user.Name);
            await AuditAsync(user.Name, "hub.refused", ip);
            return NoAccess;
        }
        else if (user.Role != who.Role)
        {
            // the hub always decides the role, also for the last active administrator (decision 384, AUTH-12): the protection of the last administrator is for changes made inside the app.
            // When the hub takes admin from the last one, nobody administers the app until the hub gives the role admin to somebody (AUTH-09 lets only that in) or the emergency access is used (AUTH-16)
            await users.SetRoleByHubAsync(user.Id, who.Role!, ct);
            await AuditAsync(user.Name, "person.role", ip, $"by the central sign-in, {user.Role} to {who.Role}");
        }
        var token = await sessions.CreateAsync(user.Id, ip, userAgent, ct, hubSid: who.Sid, hubHint: who.Hint, confirmedAt: who.AuthTime);
        if (confirm is not null)
        {
            await sessions.DeleteByIdAsync(user.Id, confirm.SessionId, ct);
            await AuditAsync(user.Name, "stepup.hub", ip, confirm.Purpose);
            log.LogInformation("Confirmed through the central sign-in: {User} from {Ip}", user.Name, ip);
            return new SignedIn(user.Name, [who.Role!], token, 0);
        }
        await AuditAsync(user.Name, "hub.login", ip);
        log.LogInformation("Signed in through the central sign-in: {User} from {Ip}", user.Name, ip);
        return new SignedIn(user.Name, [who.Role!], token, 0);
    }

    private async Task<UserRow> CreateAsync(HubIdentity who, CancellationToken ct)
    {
        // the name is only a label here: no sign-in by name for these people, and never a link to an existing local account of the same name
        var baseName = PasswordPolicy.NormalizeUserName(who.Name) ?? "hub-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(who.Sub)))[..8];
        for (var i = 0; i < 20; i++)
        {
            var name = i == 0 ? baseName : (baseName.Length > 28 ? baseName[..28] : baseName) + "-" + (i + 1);
            if (await users.CreateHubPersonAsync(name, who.Role!, who.Sub, ct) is { } created) return created;
            // taken: by another person, or by the same person signing in twice at once
            if (await users.FindByHubSubAsync(who.Sub, ct) is { } same) return same;
        }
        throw new InvalidOperationException("No free name for a person of the central sign-in.");
    }

    /// <summary>Back-channel logout: ends the sessions made for that central session. Returns how many.</summary>
    public async Task<int> EndSessionsAsync(string? sid, string? sub, CancellationToken ct = default)
    {
        var ended = await sessions.DeleteByHubAsync(sid, sub, ct);
        if (ended > 0 && sub is not null && await users.FindByHubSubAsync(sub, ct) is { } user) await AuditAsync(user.Name, "hub.logout", null, ended.ToString());
        log.LogInformation("Back-channel logout: {Count} session(s) ended", ended);
        return ended;
    }

    private static string Truncate(string? s) => s is null ? "" : s.Length <= 30 ? s : s[..30];

    private async Task AuditAsync(string user, string evt, string? ip, string? detail = null)
    {
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }
}
