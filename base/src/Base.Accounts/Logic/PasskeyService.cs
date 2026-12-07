using System.Text.Json;
using Base.Core;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>
/// Passkeys: register, sign in with one, confirm a step with one, rename and remove (AUTH-17). The WebAuthn check is <see cref="IPasskeys"/>'s; the rules around it stand here: who may do what and when, challenges (once, 5 minutes, bound to the person
/// and the session that asked), the lock and the throttle, one answer for every failure of a sign-in, and the history. Local accounts only: a person of the hub signs in and confirms at the hub.
/// </summary>
public sealed class PasskeyService(IPasskeys keys, PasskeyStore store, UserStore users, SessionStore sessions, AuditStore audit, LoginLimiter limiter, PasskeyThrottle throttle, PasskeySite site,
    TimeProvider clock, ILogger<PasskeyService> log)
{
    // a failed sign-in or confirmation says the same whatever was wrong: nothing tells whether the passkey or the person exists (AUTH-08)
    private static readonly Error Failed = new(ErrorKind.Unauthorized, "passkey.failed", "The passkey was not accepted.");
    private static readonly Error RegisterFailed = Error.Invalid("passkey.failed", "The passkey could not be set up.");
    private static readonly Error Unavailable = new(ErrorKind.Unavailable, "passkey.unavailable", "Passkeys need the address of this app as a host name (Installation settings).");
    private static readonly Error LocalOnly = Error.Forbidden("passkey.local_only", "Passkeys belong to accounts of this app; sign in and confirm at the hub.");
    private static readonly Error LimitReached = Error.Conflict("passkey.limit", "At most 20 passkeys.");
    private static readonly Error NoneYet = Error.Invalid("passkey.none", "No passkey is set up yet.");

    private async Task AuditAsync(string user, string evt, string? ip, string? detail = null)
    {
        // the history must not be the reason a ceremony fails
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }

    /// <summary>The throttle per address, then the address of the app: without one there are no passkeys (503), and the place passkeys count never comes from a request.</summary>
    private Error? Gate(string ip, out PasskeyWhere? where)
    {
        where = site.Where;
        if (!throttle.Allow("pk:" + ip, out var retry)) return new Error(ErrorKind.TooMany, "too_many", "Too many attempts. Try again later.", RetryAfter: retry);
        return where is null ? Unavailable : null;
    }

    private Error? Locked(params string[] lockKeys) => limiter.WaitSeconds(lockKeys) is > 0 and var wait ? Error.TooMany(wait) : null;

    /// <summary>Whether the person has a local account (not of the hub): only those have passkeys here.</summary>
    private async Task<UserRow?> LocalPersonAsync(Guid userId, CancellationToken ct) =>
        await users.FindByIdAsync(userId, ct) is { CanSignInLocally: true, HubSub: null } user ? user : null;

    /// <summary>Whether this person has a passkey and may use it here: the confirm page offers the passkey only then.</summary>
    public async Task<bool> CanConfirmAsync(Guid userId, CancellationToken ct) =>
        site.Available && await LocalPersonAsync(userId, ct) is not null && await store.AnyAsync(userId, ct);

    // ---- rename and remove ----

    public async Task<Result> RenameAsync(SessionIdentity who, Guid id, string? name, CancellationToken ct) =>
        PasskeyRules.CleanName(name) is not { } clean ? Error.Invalid("invalid", "The name is not valid.")
        : await store.RenameAsync(who.UserId, id, clean, ct) ? Result.Success : Error.NotFound();

    /// <summary>
    /// Removes a passkey of the person (the service asks for a fresh proof before: AUTH-15). The other sessions that began with a passkey end: a stolen device must not stay signed in. This session stays. The way with password and authenticator is always
    /// there for a local account, so the last way in cannot go.
    /// </summary>
    public async Task<Result> RemoveAsync(SessionIdentity who, Guid id, string ip, CancellationToken ct)
    {
        var name = await store.DeleteAsync(who.UserId, id, ct);
        if (name is null) return Error.NotFound();
        var ended = await sessions.DeleteByStrengthAsync(who.UserId, PasskeyRules.Passkey, who.Id, ct);
        await AuditAsync(who.UserName, "passkey.deleted", ip, $"{name}; {ended} session(s) ended");
        log.LogWarning("Passkey removed: {User}, {Name}", who.UserName, name);
        return Result.Success;
    }

    // ---- register ----

    public async Task<Result<PasskeyOptions>> BeginRegistrationAsync(SessionIdentity who, string ip, CancellationToken ct)
    {
        if (Gate(ip, out var where) is { } refused) return refused;
        if (await LocalPersonAsync(who.UserId, ct) is not { } user) return LocalOnly;
        var existing = await store.CredentialIdsAsync(who.UserId, ct);
        if (existing.Count >= PasskeyRules.MaxPerUser) return LimitReached;
        var (challenge, options) = keys.RegistrationOptions(where!, PasskeyRules.UserHandle(who.UserId), user.Name, existing);
        await store.IssueChallengeAsync(PasskeyRules.ChallengeHash(challenge), PasskeyRules.Register, who.UserId, who.Id, null, clock.GetUtcNow(), ct);
        return new PasskeyOptions(options);
    }

    public async Task<Result<PasskeyAdded>> FinishRegistrationAsync(SessionIdentity who, PasskeyAnswer answer, string ip, CancellationToken ct)
    {
        if (Gate(ip, out var where) is { } refused) return refused;
        if (Locked("acct:" + who.UserId, "ip:" + ip) is { } locked) return locked;
        if (PasskeyRules.CleanName(answer.Name) is not { } name) return Error.Invalid("invalid", "The name is not valid.");
        if (await LocalPersonAsync(who.UserId, ct) is not { } user) return LocalOnly;

        async Task<Error> Refused(string why)
        {
            limiter.Fail("acct:" + who.UserId); limiter.Fail("ip:" + ip);
            log.LogWarning("Passkey registration refused for {User} from {Ip}: {Why}", who.UserName, ip, why);
            await AuditAsync(who.UserName, "passkey.register_failed", ip, why);
            return RegisterFailed;
        }

        if (Parse(answer.Credential) is not { } p) return await Refused("answer incomplete");
        var taken = await store.TakeChallengeAsync(PasskeyRules.ChallengeHash(p.Challenge), clock.GetUtcNow(), ct);
        // the same person and the same session that asked for the options: another session or person cannot redeem it
        if (taken is not { Purpose: PasskeyRules.Register } || taken.UserId != who.UserId || taken.SessionId != who.Id) return await Refused("challenge unknown, used, expired or foreign");

        PasskeyNew made;
        try { made = await keys.VerifyRegistrationAsync(where!, answer.Credential, p.Challenge, PasskeyRules.UserHandle(who.UserId), user.Name, async id => !await store.CredentialExistsAsync(id, ct), ct); }
        catch (PasskeyRejectedException e) { return await Refused(e.Message); }

        var added = await store.AddAsync(who.UserId, name, made, clock.GetUtcNow(), ct);
        if (added is null) return LimitReached;
        limiter.Succeed("acct:" + who.UserId);
        await AuditAsync(who.UserName, "passkey.added", ip, name);
        log.LogWarning("Passkey set up: {User}, {Name}", who.UserName, name);
        return added;
    }

    // ---- sign in ----

    public async Task<Result<PasskeyOptions>> BeginLoginAsync(string ip, CancellationToken ct)
    {
        if (Gate(ip, out var where) is { } refused) return refused;
        if (Locked("ip:" + ip) is { } locked) return locked;
        var (challenge, options) = keys.AssertionOptions(where!, []);        // an empty list: any passkey of this address may answer (no user name)
        await store.IssueChallengeAsync(PasskeyRules.ChallengeHash(challenge), PasskeyRules.Login, null, null, ip, clock.GetUtcNow(), ct);
        return new PasskeyOptions(options);
    }

    public async Task<Result<SignedIn>> FinishLoginAsync(PasskeyAnswer answer, string ip, string? userAgent, CancellationToken ct)
    {
        if (Gate(ip, out var where) is { } refused) return refused;
        if (Locked("ip:" + ip) is { } locked) return locked;

        // every failure looks the same and counts for the ADDRESS, never for the account: whoever knows a credential id must not be able to lock the person out
        Error Refused(string why, string? user = null)
        {
            limiter.Fail("ip:" + ip);
            log.LogWarning("Sign-in with a passkey failed from {Ip}: {Why}{User}", ip, why, user is null ? "" : " (" + user + ")");
            return Failed;
        }

        if (Parse(answer.Credential) is not { UserHandle: not null } p) return Refused("answer incomplete");
        var taken = await store.TakeChallengeAsync(PasskeyRules.ChallengeHash(p.Challenge), clock.GetUtcNow(), ct);
        if (taken is not { Purpose: PasskeyRules.Login }) return Refused("challenge unknown, used or expired");
        if (await store.FindByCredentialAsync(p.CredentialId, ct) is not { } key) return Refused("passkey unknown");
        // the user handle must belong to the owner of the credential id (else a passkey could appear as the account of somebody else)
        if (!PasskeyRules.HandleMatches(p.UserHandle, key.UserId)) return Refused("user handle does not belong to the owner");
        if (await LocalPersonAsync(key.UserId, ct) is not { } user) return Refused("not a local account that can sign in");

        PasskeyProof proof;
        try { proof = await keys.VerifyAssertionAsync(where!, answer.Credential, p.Challenge, key.PublicKey, (uint)key.SignCount, PasskeyRules.UserHandle(key.UserId), ct); }
        catch (PasskeyRejectedException e)
        {
            if (e.Clone) await CloneAsync(user.Name, ip, key.SignCount, "sign-in refused");
            return Refused(e.Message, user.Name);
        }
        // the counter moves on only if nobody was faster: the same answer twice at once does not succeed twice
        if (!proof.CredentialId.AsSpan().SequenceEqual(key.CredentialId) || !await store.TouchAsync(key.Id, key.SignCount, proof.Counter, proof.BackedUp, clock.GetUtcNow(), ct)) return Refused("counter changed at the same time", user.Name);

        // a sign-in with a passkey is itself a fresh proof (user verification was required): the window of AUTH-15 opens
        var token = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: clock.GetUtcNow(), strength: PasskeyRules.Passkey);
        await AuditAsync(user.Name, "passkey.login", ip);
        log.LogInformation("Signed in with a passkey: {User} from {Ip}", user.Name, ip);
        return new SignedIn(user.Name, user.Roles, token, await users.RecoveryLeftAsync(user.Id, ct));
    }

    private async Task CloneAsync(string user, string ip, long stored, string what)
    {
        await AuditAsync(user, "passkey.clone_suspected", ip, $"counter did not grow (stored {stored}); {what}");
        log.LogError("Passkey of {User}: the counter did not grow, a copy is possible. {What} from {Ip}.", user, what, ip);
    }

    // ---- confirm a step (AUTH-15) ----

    public async Task<Result<PasskeyOptions>> BeginConfirmAsync(SessionIdentity who, string ip, CancellationToken ct)
    {
        if (Gate(ip, out var where) is { } refused) return refused;
        if (await LocalPersonAsync(who.UserId, ct) is null) return LocalOnly;
        if (Locked("acct:" + who.UserId, "ip:" + ip) is { } locked) return locked;
        var own = await store.CredentialIdsAsync(who.UserId, ct);
        if (own.Count == 0) return NoneYet;
        var (challenge, options) = keys.AssertionOptions(where!, own);
        await store.IssueChallengeAsync(PasskeyRules.ChallengeHash(challenge), PasskeyRules.Confirm, who.UserId, who.Id, null, clock.GetUtcNow(), ct);
        return new PasskeyOptions(options);
    }

    public async Task<Result<PasskeyConfirmed>> FinishConfirmAsync(SessionIdentity who, PasskeyAnswer answer, string ip, CancellationToken ct)
    {
        if (Gate(ip, out var where) is { } refused) return refused;
        string[] lockKeys = ["acct:" + who.UserId, "ip:" + ip];
        if (Locked(lockKeys) is { } locked) return locked;

        async Task<Error> Refused(string why)
        {
            foreach (var k in lockKeys) limiter.Fail(k);
            log.LogWarning("Confirmation with a passkey refused for {User} from {Ip}: {Why}", who.UserName, ip, why);
            await AuditAsync(who.UserName, "stepup.failed", ip, "passkey");
            return Failed;
        }

        if (Parse(answer.Credential) is not { } p) return await Refused("answer incomplete");
        var taken = await store.TakeChallengeAsync(PasskeyRules.ChallengeHash(p.Challenge), clock.GetUtcNow(), ct);
        if (taken is not { Purpose: PasskeyRules.Confirm } || taken.UserId != who.UserId || taken.SessionId != who.Id) return await Refused("challenge unknown, used, expired or foreign");
        if (await LocalPersonAsync(who.UserId, ct) is null) return await Refused("not a local account");
        var key = await store.FindByCredentialAsync(p.CredentialId, ct);
        if (key is null || key.UserId != who.UserId) return await Refused("passkey does not belong to this person");
        if (p.UserHandle is not null && !PasskeyRules.HandleMatches(p.UserHandle, who.UserId)) return await Refused("user handle does not belong to the owner");

        PasskeyProof proof;
        try { proof = await keys.VerifyAssertionAsync(where!, answer.Credential, p.Challenge, key.PublicKey, (uint)key.SignCount, PasskeyRules.UserHandle(who.UserId), ct); }
        catch (PasskeyRejectedException e)
        {
            if (e.Clone) await CloneAsync(who.UserName, ip, key.SignCount, "confirmation refused");
            return await Refused(e.Message);
        }
        if (!proof.CredentialId.AsSpan().SequenceEqual(key.CredentialId) || !await store.TouchAsync(key.Id, key.SignCount, proof.Counter, proof.BackedUp, clock.GetUtcNow(), ct)) return await Refused("counter");
        foreach (var k in lockKeys) limiter.Succeed(k);
        var now = clock.GetUtcNow();
        await sessions.SetConfirmedAsync(who.Id, now, ct);
        await AuditAsync(who.UserName, "stepup.ok", ip, "passkey");
        return new PasskeyConfirmed(now + StepUpRule.Window);
    }

    // ---- the browser's answer: only the fields to look things up; what is believed is what the library checks ----

    private sealed record Parsed(byte[] Challenge, byte[] CredentialId, byte[]? UserHandle);

    private static Parsed? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("response", out var response) || response.ValueKind != JsonValueKind.Object) return null;
            if (!response.TryGetProperty("clientDataJSON", out var client) || client.ValueKind != JsonValueKind.String || PasskeyRules.ChallengeOf(client.GetString()) is not { } challenge) return null;
            if (!root.TryGetProperty("rawId", out var raw) || raw.ValueKind != JsonValueKind.String || PasskeyRules.FromBase64Url(raw.GetString()) is not { Length: > 0 } id) return null;
            byte[]? handle = null;
            if (response.TryGetProperty("userHandle", out var h) && h.ValueKind == JsonValueKind.String) handle = PasskeyRules.FromBase64Url(h.GetString());
            return new Parsed(challenge, id, handle);
        }
        catch (JsonException) { return null; }
    }
}
