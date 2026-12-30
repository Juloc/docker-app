using System.Collections.Concurrent;
using Base.Core;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>
/// First setup, sign-in, sessions and the account of a signed-in person. An answer never tells whether the user name, the password or the code was wrong (AUTH-08).
/// Every failure counts against the address and the account (AUTH-05); every change of an account is written to the history (AUTH-10).
/// </summary>
public sealed class AccountService(UserStore users, SessionStore sessions, PasswordHasher hasher, LoginLimiter limiter, SetupCode setupCode, EmergencyAccess emergency, AuditStore audit,
    SignInStepStore steps, RememberedDeviceStore devices, AccountOptions options, TimeProvider clock, ILogger<AccountService> log, HubSignInOffer? hubOffer = null, IEnumerable<IPersonChanged>? changed = null)
{
    private static readonly Error LoginFailed = new(ErrorKind.Unauthorized, "auth.failed", "Sign-in failed. Check your entries.");
    /// <summary>The pending second step is missing, ran out, was used, had its tries used or belongs to another address: the person begins again (the page leads to the first step).</summary>
    public static readonly Error StepGone = new(ErrorKind.Unauthorized, "auth.step_gone", "The sign-in took too long or was interrupted. Please start again.");
    internal static readonly Error SetupDone = Error.Conflict("setup.done", "The setup is already finished.");
    private static readonly Error BadInput = Error.Invalid("input", "The input is not valid.");
    private static readonly Error WrongCode = new(ErrorKind.Unauthorized, "totp.wrong", "The code is not right. Check the entry in the app and the clock of the phone; a code works once.");
    private static readonly Error TotpExpired = Error.Invalid("totp.expired", "The new key has expired. Please start again.");

    private static readonly Error EmergencyClosed = Error.NotFound("emergency.closed", "The emergency access is not open.");
    private static readonly Error WrongEmergencyCode = new(ErrorKind.Forbidden, "emergency.code", "The emergency code is not right. It stands in the log of the server.", new Dictionary<string, string> { ["code"] = "emergency.code" });

    internal static readonly Error WrongSetupCode = new(ErrorKind.Forbidden, "setup.code", "The setup code is not right. It stands in the server log.", new Dictionary<string, string> { ["code"] = "setup.code" });

    private static Error Field(string field, string code, string message) =>
        new(ErrorKind.Invalid, code, message, new Dictionary<string, string> { [field] = code });

    /// <summary>Is the first setup open: no account can sign in AND no hub sign-in is offered (AUTH-09, decision 463). The one place that says so; <see cref="ReadSetupState"/> uses the same rule on the request's connection.</summary>
    public async Task<bool> SetupNeededAsync(CancellationToken ct = default) => !(hubOffer?.On ?? false) && !await users.AnyCanSignInAsync(ct);

    // ---- First setup: the first account, protected by the code from the server log (AUTH-09) ----

    public Task<Result<SetupStart>> BeginSetupAsync(string? code, string? user, string? password, string ip, CancellationToken ct = default) =>
        BeginFirstAdminAsync(emergencyAccess: false, code, user, password, ip, ct);

    public Task<Result<SignedIn>> FinishSetupAsync(string? code, string? user, string? totp, string ip, string? userAgent, CancellationToken ct = default) =>
        FinishFirstAdminAsync(emergencyAccess: false, code, user, totp, ip, userAgent, ct);

    // ---- Emergency access: a new local administrator, by the code of the log while the window is open (decision 384, AUTH-16) ----

    /// <summary>Is the window of the emergency access open now. The page asks it before anything else: closed, there is no page.</summary>
    public bool EmergencyOpen => emergency.Current is not null;

    public Task<Result<SetupStart>> BeginEmergencyAsync(string? code, string? user, string? password, string ip, CancellationToken ct = default) =>
        BeginFirstAdminAsync(emergencyAccess: true, code, user, password, ip, ct);

    public Task<Result<SignedIn>> FinishEmergencyAsync(string? code, string? user, string? totp, string ip, string? userAgent, CancellationToken ct = default) =>
        FinishFirstAdminAsync(emergencyAccess: true, code, user, totp, ip, userAgent, ct);

    /// <summary>
    /// The one way a person with a code of the server's log becomes an administrator, for the first setup (AUTH-09) and for the emergency access (AUTH-16): the gate (setup: no account can sign in yet; emergency: the window is open),
    /// the code, the counting of wrong ones per address, and a NEW local account with the role admin. The two differ only in these places, so they share the rest.
    /// </summary>
    private async Task<Result<SetupStart>> BeginFirstAdminAsync(bool emergencyAccess, string? code, string? user, string? password, string ip, CancellationToken ct)
    {
        var door = await OpenDoorAsync(emergencyAccess, ct);
        if (!door.Ok) return door.Error!;
        var key = LimitKey(emergencyAccess, ip);
        if (limiter.WaitSeconds(key) is > 0 and var wait) return Error.TooMany(wait);
        if (!door.Value.Matches(code))
        {
            limiter.Fail(key);
            log.LogWarning(emergencyAccess ? "Wrong emergency code from {Ip}" : "Wrong setup code from {Ip}", ip);
            return emergencyAccess ? WrongEmergencyCode : WrongSetupCode;
        }

        var name = PasswordPolicy.NormalizeUserName(user);
        if (name is null) return Field("user", "account.name", "User name: 1 to 32 characters of a-z, 0-9, dot, dash and underscore.");
        // an emergency administrator is always a NEW person: a name that somebody has is refused (a begun, unconfirmed try of the same name is the one thing that is replaced below)
        if (await users.FindByNameAsync(name, ct) is { } existing && (existing.Imported || emergencyAccess && !IsUnfinishedTry(existing))) return Field("user", "people.name_taken", "This name is taken.");
        if (PasswordPolicy.Problem(password, name) is { } problem) return Field("password", problem, "The password is not strong enough.");

        var secret = Totp.NewSecret();
        var (plain, hashes) = RecoveryCodes.Generate();
        await users.CreateAsync(name, await hasher.HashAsync(password!), secret, confirmed: false, hashes, roles: [Roles.Admin], replacePending: true, ct);
        return new SetupStart(secret, Totp.Uri(options.Issuer, name, secret), plain);
    }

    private async Task<Result<SignedIn>> FinishFirstAdminAsync(bool emergencyAccess, string? code, string? user, string? totp, string ip, string? userAgent, CancellationToken ct)
    {
        var door = await OpenDoorAsync(emergencyAccess, ct);
        if (!door.Ok) return door.Error!;
        var key = LimitKey(emergencyAccess, ip);
        if (limiter.WaitSeconds(key) is > 0 and var wait) return Error.TooMany(wait);
        if (!door.Value.Matches(code)) { limiter.Fail(key); return emergencyAccess ? WrongEmergencyCode : WrongSetupCode; }

        var name = PasswordPolicy.NormalizeUserName(user);
        var pending = name is null ? null : await users.FindByNameAsync(name, ct);
        if (pending is null || !IsUnfinishedTry(pending)) return Error.Invalid("setup.order", "Enter user name and password first.");
        var step = Totp.Check(pending.TotpSecret, Clean(totp), pending.TotpLastStep, clock.GetUtcNow());
        if (step is null || !await users.TryAdvanceTotpStepAsync(pending.Id, step.Value, ct))
        {
            limiter.Fail(key);
            return WrongCode;
        }

        await users.ConfirmAsync(pending.Id, ct);
        door.Value.MarkUsed();
        if (emergencyAccess) emergency.Close();
        var token = await sessions.CreateAsync(pending.Id, ip, userAgent, ct, confirmedAt: clock.GetUtcNow());
        if (emergencyAccess)
        {
            log.LogWarning("Emergency access used: the administrator {User} was made from {Ip}.", pending.Name, ip);
            await AuditAsync(pending.Name, "emergency.admin", ip);
        }
        else
        {
            log.LogInformation("First setup finished, account {User} created.", pending.Name);
            await AuditAsync(pending.Name, "setup.done", ip);
        }
        return new SignedIn(pending.Name, pending.Roles, token, RecoveryCodes.Count);
    }

    /// <summary>The code and the gate of one of the two ways: the setup while no account can sign in, the emergency access while its window is open.</summary>
    private async Task<Result<SetupCode>> OpenDoorAsync(bool emergencyAccess, CancellationToken ct)
    {
        if (emergencyAccess) return emergency.Current is { } open ? open : EmergencyClosed;
        if (!await SetupNeededAsync(ct)) return SetupDone;
        return setupCode;
    }

    internal static string LimitKey(bool emergencyAccess, string ip) => (emergencyAccess ? "emergency:" : "setup:") + ip;

    /// <summary>A person who began the setup (or the emergency access) and did not finish: active, no authenticator confirmed, not of the hub. The one kind of row a new try replaces.</summary>
    private static bool IsUnfinishedTry(UserRow row) => row.State == PersonState.Active && !row.TotpConfirmed && !row.Outside && !row.HubLinked && !row.Imported && !row.NoTotp;

    // ---- Sign-in ----

    /// <summary>So many sign-ins of one address may be checked at the same time (the password check needs 64 MiB per attempt).</summary>
    public const int MaxLoginsInFlightPerAddress = 3;

    /// <summary>
    /// The first step of the sign-in: name and password only (AUTH-01, AUTH-05, AUTH-08). A wrong name or password answers the same words and takes as long as ever (the hash is always computed, an unknown name against a dummy); the person's second factor is not
    /// looked at before the password is right, so the answer never tells whether an account has one. With a right password and an authenticator the answer is a pending step (<see cref="SignInBegun.StepToken"/>, no session yet); the failures of this step count
    /// as before and the counters are NOT reset here, only by a finished sign-in, so a password that is known gives no way round the limit on codes. The password is never kept.
    /// </summary>
    public async Task<Result<SignInBegun>> BeginLoginAsync(string? userName, string? password, string ip, CancellationToken ct = default, string? deviceToken = null, string? userAgent = null)
    {
        var busy = "busy:" + ip;
        if (!limiter.TryBegin(busy, MaxLoginsInFlightPerAddress)) return Error.TooMany(5);
        try { return await BeginCoreAsync(userName, password, ip, deviceToken, userAgent, ct); }
        finally { limiter.End(busy); }
    }

    // the old hash of an imported person is read only for that person, only with its prefix, and only by the framework's own check (decision 757); every other hash is read as before
    private Task<(bool Ok, bool NeedsRehash)> CheckPasswordAsync(UserRow? user, string password, string stored) =>
        user is { Imported: true } && LegacyHashes.Is(stored) ? hasher.VerifyLegacyAsync(password, stored) : hasher.VerifyAsync(password, stored);

    private async Task<Result<SignInBegun>> BeginCoreAsync(string? userName, string? password, string ip, string? deviceToken, string? userAgent, CancellationToken ct)
    {
        var name = PasswordPolicy.NormalizeUserName(userName);
        string[] keys = name is null ? ["ip:" + ip] : ["ip:" + ip, "user:" + name];
        if (limiter.WaitSeconds(keys) is > 0 and var wait) return Error.TooMany(wait);
        if (password is null || password.Length is 0 or > PasswordPolicy.MaxLength) return BadInput;

        var user = name is null ? null : await users.FindByNameAsync(name, ct);
        var now = clock.GetUtcNow();
        // an import that ran out (BaseAppOptions.ImportValidFor, decision 757) is refused like a wrong password; the person becomes an invited one. The sweep keeps the last administrator, who then goes on here
        if (user is not null && ImportExpired(user, now)) { await users.ExpireImportsAsync(now - options.ImportWindow, ct); user = await users.FindByNameAsync(user.Name, ct); }
        // an imported person who is not blocked and has not set the authenticator up yet is the one exception: their right password leads into its setup (decision 757)
        if (user is { CanSignInLocally: false, SetupPending: false }) user = null;
        // an unknown name is checked against a dummy hash: the answer takes as long as for a known one
        // a person who has no password (a passkey alone) is checked against the dummy too: the answer takes as long as for any other name (AUTH-08)
        var stored = user is { PasswordHash.Length: > 0 } ? user.PasswordHash : await hasher.DummyHashAsync();
        var (passwordOk, needsRehash) = await CheckPasswordAsync(user, password, stored);

        // a person without a confirmed authenticator has no way in (AUTH-06): it is a failure like any other, never a different answer. The one exception is an app whose second factor is optional (BaseAppOptions.SecondFactor, decisions 769 and 789):
        // there a person who set no authenticator up is let in by the right password, and only there; a person who has one is still asked for its code.
        var codeWay = user is { TotpConfirmed: true, NoTotp: false } && user.TotpSecret.Length > 0;
        var passwordAlone = options.SecondFactorOptional && user is { TotpConfirmed: true, NoTotp: true };
        if (user is null || user.PasswordHash.Length == 0 || !passwordOk || !user.SetupPending && !codeWay && !passwordAlone)
        {
            foreach (var k in keys) limiter.Fail(k);
            log.LogWarning("Sign-in failed for {User} from {Ip}", name ?? "?", ip);
            if (user is not null) await AuditAsync(user.Name, "login.failed", ip);
            return LoginFailed;
        }

        if (needsRehash) await users.SetPasswordAsync(user.Id, await hasher.HashAsync(password), endSessions: false, ct);
        if (user.SetupPending) return options.SecondFactorOptional ? await ImportPasswordOnlyAsync(user, ip, userAgent, now, ct) : await BeginImportSetupAsync(user, ip, now, ct);
        if (passwordAlone)
        {
            limiter.Succeed("user:" + user.Name);
            var alone = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: now);
            log.LogInformation("Signed in: {User} from {Ip} (password only)", user.Name, ip);
            await AuditAsync(user.Name, "login.ok", ip, "password only");
            // an administrator whose password is all there is gets a notice on the first page (decision 789): never a block
            var notice = AdminHint.Applies(user.Roles, user.PasswordHash.Length > 0, await users.HasPasskeyAsync(user.Id, ct), hasAuthenticator: false);
            return new SignInBegun(null, new SignedIn(user.Name, user.Roles, alone, RecoveryCodes.Count, AdminNotice: notice));
        }
        // a right password and a remembered device of THIS person (AUTH-18, decision 419): the code is not asked again; the session says so (its strength) and the history too. Only after the password is right, so nothing is told to a guesser.
        if (await devices.UseAsync(deviceToken, user.Id, now, ct))
        {
            limiter.Succeed("user:" + user.Name);
            var session = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: now, strength: PasskeyRules.PasswordDevice);
            log.LogInformation("Signed in: {User} from {Ip} (remembered device)", user.Name, ip);
            await AuditAsync(user.Name, "signin.remembered_device", ip);
            return new SignInBegun(null, new SignedIn(user.Name, user.Roles, session, await users.RecoveryLeftAsync(user.Id, ct)));
        }
        var token = await steps.IssueAsync(user.Id, ip, now, ct);
        return new SignInBegun(token);
    }

    /// <summary>
    /// The way back for a person who has no password and lost the passkey (AUTH-07, AUTH-17): the name and one recovery code of the invitation. It works only for a person without a password; for everyone else, an unknown name and a wrong code the answer is
    /// the same failure as any other (AUTH-08): the same words, and the same time (the dummy hash is checked first in every case), and it counts toward the lockout of the address and the person (AUTH-05). A right code is spent in the same statement that checks
    /// there is still no password; the session it makes has the fresh window open (<c>confirmedAt</c> now), so a new passkey or a password can be added at once. The history says so.
    /// </summary>
    public async Task<Result<SignedIn>> LostPasskeyAsync(string? userName, string? code, string ip, string? userAgent, CancellationToken ct = default)
    {
        var busy = "busy:" + ip;
        if (!limiter.TryBegin(busy, MaxLoginsInFlightPerAddress)) return Error.TooMany(5);
        try { return await LostPasskeyCoreAsync(userName, code, ip, userAgent, ct); }
        finally { limiter.End(busy); }
    }

    private async Task<Result<SignedIn>> LostPasskeyCoreAsync(string? userName, string? code, string ip, string? userAgent, CancellationToken ct)
    {
        var name = PasswordPolicy.NormalizeUserName(userName);
        string[] keys = name is null ? ["ip:" + ip] : ["ip:" + ip, "user:" + name];
        if (limiter.WaitSeconds(keys) is > 0 and var wait) return Error.TooMany(wait);
        if (string.IsNullOrWhiteSpace(code) || code.Length > 40) return BadInput;

        // the cost of the sign-in's password check is paid in every case, so no answer is faster than another (AUTH-08)
        await hasher.VerifyAsync(code, await hasher.DummyHashAsync());
        var user = name is null ? null : await users.FindByNameAsync(name, ct);
        var ok = user is { PasswordHash.Length: 0, CanSignInLocally: true, SetupPending: false } && RecoveryCodes.LooksLikeRecoveryCode(code)
            && await users.ConsumeRecoveryCodeOfPasswordlessAsync(user.Id, RecoveryCodes.Hash(code), ct);
        if (!ok)
        {
            foreach (var k in keys) limiter.Fail(k);
            log.LogWarning("Sign-in failed for {User} from {Ip}", name ?? "?", ip);
            if (user is not null) await AuditAsync(user.Name, "login.failed", ip);
            return LoginFailed;
        }

        limiter.Succeed("user:" + user!.Name);
        var token = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: clock.GetUtcNow());
        log.LogWarning("Signed in: {User} from {Ip} (recovery code, no password: a lost passkey)", user.Name, ip);
        await AuditAsync(user.Name, "signin.passkey_lost", ip);
        return new SignedIn(user.Name, user.Roles, token, await users.RecoveryLeftAsync(user.Id, ct));
    }

    /// <summary>
    /// The first right password of an imported person in an app that signs in with a password alone (<c>BaseAppOptions.SecondFactor</c>, decision 769): no second factor is forced. The person is a normal one without an authenticator (it can be added in the account) and the session is made at once.
    /// The hash is Argon2id already (the caller re-hashed it). Somebody faster at the same moment makes this a failure like any other.
    /// </summary>
    private async Task<Result<SignInBegun>> ImportPasswordOnlyAsync(UserRow user, string ip, string? userAgent, DateTimeOffset now, CancellationToken ct)
    {
        if (!await users.ConfirmImportedPasswordOnlyAsync(user.Id, ct)) return LoginFailed;
        limiter.Succeed("user:" + user.Name);
        var session = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: now);
        log.LogInformation("Import: {User} signed in with the old password from {Ip}, no second factor (password only)", user.Name, ip);
        await AuditAsync(user.Name, "import.done", ip, "password only");
        return new SignInBegun(null, new SignedIn(user.Name, user.Roles, session, RecoveryCodes.Count));
    }

    /// <summary>
    /// The password of an imported person was right (and its hash is Argon2id now): no session. The person gets a new authenticator key and new recovery codes, shown once, and a step of the purpose "setup" (decision 757, AUTH-06): the session
    /// comes only with the first right code (<see cref="FinishImportSetupAsync"/>). Starting again after an abandoned try gives new ones; the old key never counts.
    /// </summary>
    private async Task<Result<SignInBegun>> BeginImportSetupAsync(UserRow user, string ip, DateTimeOffset now, CancellationToken ct)
    {
        // every start with the right old password counts, as a failure does (AUTH-05): the setup cannot be restarted without limit
        var key = "import:" + user.Id;
        if (limiter.WaitSeconds(key) is > 0 and var wait) return Error.TooMany(wait);
        limiter.Fail(key);
        SetupStart start;
        if (await steps.HasOpenAsync(user.Id, SignInStepStore.Setup, now, ct))
        {
            // a setup step of this person is still valid: whoever knows the old password gets the SAME key (no new key, no new codes, nothing overwritten), so the person who is in the middle of it is not locked out. The codes were shown once and are not shown again.
            start = new SetupStart(user.TotpSecret, Totp.Uri(options.Issuer, user.Name, user.TotpSecret), []);
        }
        else
        {
            var secret = Totp.NewSecret();
            var (plain, hashes) = RecoveryCodes.Generate();
            if (!await users.SetUpImportedAsync(user.Id, secret, hashes, ct)) return LoginFailed;
            start = new SetupStart(secret, Totp.Uri(options.Issuer, user.Name, secret), plain);
        }
        var token = await steps.IssueAsync(user.Id, ip, now, ct, SignInStepStore.Setup);
        log.LogInformation("Import: {User} signed in with the old password from {Ip}, the second factor follows", user.Name, ip);
        await AuditAsync(user.Name, "import.password_ok", ip);
        return new SignInBegun(token, null, start);
    }

    /// <summary>An imported person whose time ran out: not finished within <see cref="AccountOptions.ImportWindow"/> of the import (decision 757).</summary>
    private bool ImportExpired(UserRow user, DateTimeOffset now) => user is { Imported: true, TotpConfirmed: false, ImportedAt: { } at } && at + options.ImportWindow <= now;

    /// <summary>Whether the setup step of this cookie is still open for this address (nothing is counted): the page of the setup asks it before it shows the field.</summary>
    public Task<bool> SignInSetupOpenAsync(string? stepToken, string ip, CancellationToken ct = default) =>
        string.IsNullOrEmpty(stepToken) || stepToken.Length > 100 ? Task.FromResult(false) : steps.IsOpenAsync(stepToken, ip, clock.GetUtcNow(), ct, SignInStepStore.Setup);

    /// <summary>
    /// The first code of the new authenticator of an imported person, for the setup step of the cookie (decision 757): counted against the address, the person and the step like a code of the second step (AUTH-05), and a step that is gone says
    /// <see cref="StepGone"/>. A right code spends the step, makes the person a normal one (the flag goes, the authenticator is confirmed, its time step is spent) and only then the session. A recovery code does not count here: the codes were just made.
    /// </summary>
    public async Task<Result<SignedIn>> FinishImportSetupAsync(string? stepToken, string? code, string ip, string? userAgent, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(stepToken) || stepToken.Length > 100) return StepGone;
        var now = clock.GetUtcNow();
        if (limiter.WaitSeconds("ip:" + ip) is > 0 and var ipWait) return Error.TooMany(ipWait);
        var tried = await steps.TryAsync(stepToken, ip, now, ct, SignInStepStore.Setup);
        if (tried is null) { limiter.Fail("ip:" + ip); return StepGone; }
        var user = await users.FindByIdAsync(tried.Value.User, ct);
        if (user is not null && ImportExpired(user, now)) { await users.ExpireImportsAsync(now - options.ImportWindow, ct); user = await users.FindByIdAsync(user.Id, ct); }
        if (user is not { SetupPending: true }) { await steps.DropAsync(stepToken, ct); return StepGone; }
        string[] keys = ["ip:" + ip, "user:" + user.Name];
        if (limiter.WaitSeconds(keys) is > 0 and var wait) return Error.TooMany(wait);

        var step = string.IsNullOrWhiteSpace(code) || code.Length > 40 ? null : Totp.Check(user.TotpSecret, Clean(code), user.TotpLastStep, now);
        // the step is used up in the same breath, then the person is confirmed in one statement that also spends the time step: two requests at once make one session at most
        var done = step is { } s && await steps.UseAsync(stepToken, ip, now, ct, SignInStepStore.Setup) && await users.ConfirmImportedAsync(user.Id, s, ct);
        if (!done)
        {
            foreach (var k in keys) limiter.Fail(k);
            log.LogWarning("Sign-in failed for {User} from {Ip}", user.Name, ip);
            await AuditAsync(user.Name, "login.failed", ip);
            if (tried.Value.Tries >= SignInStepStore.MaxTries) await steps.DropAsync(stepToken, ct);
            return step is null ? WrongCode : LoginFailed;
        }

        limiter.Succeed("user:" + user.Name);
        limiter.Succeed("import:" + user.Id);
        var token = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: now);
        log.LogInformation("Import: {User} finished the second factor and signed in from {Ip}", user.Name, ip);
        await AuditAsync(user.Name, "import.done", ip);
        return new SignedIn(user.Name, user.Roles, token, RecoveryCodes.Count);
    }

    /// <summary>Whether the pending step of this cookie is still open for this address (nothing is counted): the page of the second step asks it before it shows the field.</summary>
    public Task<bool> SignInStepOpenAsync(string? stepToken, string ip, CancellationToken ct = default) =>
        string.IsNullOrEmpty(stepToken) || stepToken.Length > 100 ? Task.FromResult(false) : steps.IsOpenAsync(stepToken, ip, clock.GetUtcNow(), ct);

    /// <summary>
    /// The second step: the code (of the authenticator, or a recovery code, AUTH-07) for the pending step of the cookie. A wrong code counts against the address and the person like a wrong password (AUTH-05) and against the step, which allows
    /// <see cref="SignInStepStore.MaxTries"/> and is then gone (<see cref="StepGone"/>: the person begins again). A step that is missing, ran out, was used or belongs to another address is the same <see cref="StepGone"/>. A right code uses the step up, then
    /// the session is made as the one-form sign-in made it. The words of a wrong code are those of any failed sign-in (AUTH-08).
    /// </summary>
    public async Task<Result<SignedIn>> FinishLoginAsync(string? stepToken, string? code, string ip, string? userAgent, CancellationToken ct = default, bool remember = false)
    {
        if (string.IsNullOrEmpty(stepToken) || stepToken.Length > 100) return StepGone;
        var now = clock.GetUtcNow();
        // the address first: a lockout of the address stops guessing before a step is even looked at
        if (limiter.WaitSeconds("ip:" + ip) is > 0 and var ipWait) return Error.TooMany(ipWait);
        var tried = await steps.TryAsync(stepToken, ip, now, ct);
        if (tried is null) { limiter.Fail("ip:" + ip); return StepGone; }
        var user = await users.FindByIdAsync(tried.Value.User, ct);
        // a person without an authenticator has nothing to answer a step with (the step may be older than the removal of the authenticator)
        if (user is null || !user.CanSignInLocally || user.NoTotp) { await steps.DropAsync(stepToken, ct); return StepGone; }
        string[] keys = ["ip:" + ip, "user:" + user.Name];
        if (limiter.WaitSeconds(keys) is > 0 and var wait) return Error.TooMany(wait);

        var secondOk = false; var byRecovery = false;
        if (!string.IsNullOrWhiteSpace(code) && code.Length <= 40)
        {
            // the step that spends the code is atomic: the same code works once, also with two requests at the same moment
            if (RecoveryCodes.LooksLikeRecoveryCode(code)) secondOk = byRecovery = await users.ConsumeRecoveryCodeAsync(user.Id, RecoveryCodes.Hash(code), ct);
            else if (Totp.Check(user.TotpSecret, Clean(code), user.TotpLastStep, now) is { } step) secondOk = await users.TryAdvanceTotpStepAsync(user.Id, step, ct);
        }
        // the step is used up in the same breath: a second request with the same cookie finds nothing
        if (secondOk && !await steps.UseAsync(stepToken, ip, now, ct)) secondOk = false;

        if (!secondOk)
        {
            foreach (var k in keys) limiter.Fail(k);
            log.LogWarning("Sign-in failed for {User} from {Ip}", user.Name, ip);
            await AuditAsync(user.Name, "login.failed", ip);
            // the last try is spent: the step goes with it (the person begins again), it does not wait to run out
            if (tried.Value.Tries >= SignInStepStore.MaxTries) await steps.DropAsync(stepToken, ct);
            return LoginFailed;
        }

        limiter.Succeed("user:" + user.Name);
        var token = await sessions.CreateAsync(user.Id, ip, userAgent, ct, confirmedAt: clock.GetUtcNow());
        log.LogInformation("Signed in: {User} from {Ip}{Recovery}", user.Name, ip, byRecovery ? " (recovery code)" : "");
        await AuditAsync(user.Name, "login.ok", ip, byRecovery ? "recovery code" : null);
        // the box "Remember this device for 30 days" (AUTH-18): only after the code was right
        string? device = null;
        if (remember)
        {
            device = await devices.IssueAsync(user.Id, DeviceLabels.Of(userAgent), clock.GetUtcNow(), ct);
            await AuditAsync(user.Name, "device.remembered", ip);
        }
        return new SignedIn(user.Name, user.Roles, token, await users.RecoveryLeftAsync(user.Id, ct), device);
    }

    /// <summary>Both steps in one call, for a caller that holds name, password and code together (tests, tools). The page never uses it: it asks for the code only after the password.</summary>
    public async Task<Result<SignedIn>> LoginAsync(string? userName, string? password, string? code, string ip, string? userAgent, CancellationToken ct = default)
    {
        var begun = await BeginLoginAsync(userName, password, ip, ct);
        if (!begun.Ok) return begun.Error!;
        if (begun.Value.Done is { } done) return done;
        return await FinishLoginAsync(begun.Value.StepToken, code, ip, userAgent, ct);
    }

    private static string Clean(string? code) => (code ?? "").Replace(" ", "");

    private async Task AuditAsync(string user, string evt, string? ip, string? detail = null)
    {
        // the history must not be the reason a sign-in fails
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }

    // ---- The account of a signed-in person: always with a valid session AND the current password ----

    /// <summary>So long a new, not yet confirmed authenticator key stays valid.</summary>
    public static readonly TimeSpan TotpChangeLifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<Guid, (string Secret, DateTimeOffset Until)> _pendingTotp = new();

    /// <summary>Checks the current password of a signed-in person. Failures count per account and per address; the expensive check runs once at a time per account.</summary>
    private async Task<Result<UserRow>> VerifyCurrentAsync(SessionIdentity who, string? current, string ip, CancellationToken ct)
    {
        string[] keys = ["acct:" + who.UserId, "ip:" + ip];
        if (limiter.WaitSeconds(keys) is > 0 and var wait) return Error.TooMany(wait);
        if (current is null || current.Length is 0 or > PasswordPolicy.MaxLength) return Field("current", "input", "The input is not valid.");
        var busy = "acct-busy:" + who.UserId;
        if (!limiter.TryBegin(busy, 1)) return Error.TooMany(5);
        try
        {
            var user = await users.FindByIdAsync(who.UserId, ct);
            if (user is null) return Error.Unauthorized();
            var (ok, _) = await CheckPasswordAsync(user, current, user.PasswordHash);
            if (!ok)
            {
                foreach (var k in keys) limiter.Fail(k);
                log.LogWarning("Account: wrong current password for {User} from {Ip}", user.Name, ip);
                return new Error(ErrorKind.Forbidden, "password.current", "The current password is not right.", new Dictionary<string, string> { ["current"] = "password.current" });
            }
            return user;
        }
        finally { limiter.End(busy); }
    }

    /// <summary>Sets a new password. Every other device is signed out, this one stays. <paramref name="endAllKeys"/>: every key of the person ends with it, the tool door's too.</summary>
    public async Task<Result> ChangePasswordAsync(SessionIdentity who, string? current, string? next, string ip, CancellationToken ct = default, bool endAllKeys = false)
    {
        var verified = await VerifyCurrentAsync(who, current, ip, ct);
        if (!verified.Ok) return verified.Error!;
        var user = verified.Value;
        if (PasswordPolicy.Problem(next, user.Name) is { } problem) return Field("next", problem, "The password is not strong enough.");
        if (next == current) return Field("next", "password.same", "The new password must differ from the current one.");
        await users.SetPasswordAsync(user.Id, await hasher.HashAsync(next!), endSessions: true, ct, keepSession: who.Id, endAllKeys: endAllKeys);
        limiter.Succeed("acct:" + user.Id);
        log.LogWarning("Account: password changed for {User} from {Ip}, other devices signed out", user.Name, ip);
        await AuditAsync(user.Name, "password.changed", ip, endAllKeys ? "every key ended" : null);
        await PersonChangedHooks.NotifyAsync(changed, new PersonChange(user.Id, PersonChangeKind.PasswordChanged), log, ct);       // after the commit (IPersonChanged)
        return Result.Success;
    }

    /// <summary>So long after a sign-in with a passkey a person who has no password may add one (the proof of that sign-in is fresh, AUTH-17, decision 788).</summary>
    public static readonly TimeSpan PasswordAddWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// A person who has no password (an invitation finished with a passkey, decision 788) adds one. There is no current password to ask for, so the proof is the sign-in itself: only within <see cref="PasswordAddWindow"/> of it (the session's confirmed time, which a passkey sign-in sets);
    /// later the person signs in with the passkey again ("password.fresh"). Only a local person without a password; one who has one changes it with the current one (<see cref="ChangePasswordAsync"/>). Every other device is signed out, this one stays (AUTH-10).
    /// </summary>
    public async Task<Result> AddPasswordAsync(SessionIdentity who, DateTimeOffset? confirmedAt, string? next, string ip, CancellationToken ct = default)
    {
        if (who.ViaHub) return Error.Forbidden("password.none_here", "A person of the central sign-in has no password here.");
        var user = await users.FindByIdAsync(who.UserId, ct);
        if (user is null || user.Outside) return Error.Forbidden("password.none_here", "A person of the central sign-in has no password here.");
        if (user.PasswordHash.Length > 0) return Error.Conflict("password.exists", "There is a password already: change it with the current one.");
        if (confirmedAt is not { } proof || clock.GetUtcNow() - proof > PasswordAddWindow)
            return new Error(ErrorKind.Forbidden, "password.fresh", "Sign in with the passkey again, then add the password.");
        if (PasswordPolicy.Problem(next, user.Name) is { } problem) return Field("next", problem, "The password is not strong enough.");
        await users.SetPasswordAsync(user.Id, await hasher.HashAsync(next!), endSessions: true, ct, keepSession: who.Id);
        log.LogWarning("Account: a password was added for {User} from {Ip}, other devices signed out", user.Name, ip);
        await AuditAsync(user.Name, "password.added", ip);
        await PersonChangedHooks.NotifyAsync(changed, new PersonChange(user.Id, PersonChangeKind.PasswordChanged), log, ct);
        return Result.Success;
    }

    /// <summary>Step 1 of a new authenticator: ask for a new key with the current password. It only counts after <see cref="FinishTotpChangeAsync"/>.</summary>
    public async Task<Result<TotpStart>> BeginTotpChangeAsync(SessionIdentity who, string? current, string ip, CancellationToken ct = default)
    {
        var verified = await VerifyCurrentAsync(who, current, ip, ct);
        if (!verified.Ok) return verified.Error!;
        var user = verified.Value;
        var now = clock.GetUtcNow();
        foreach (var (id, p) in _pendingTotp) if (p.Until < now) _pendingTotp.TryRemove(id, out _);
        var secret = Totp.NewSecret();
        _pendingTotp[user.Id] = (secret, now + TotpChangeLifetime);
        log.LogWarning("Account: new authenticator requested for {User} from {Ip}", user.Name, ip);
        return new TotpStart(secret, Totp.Uri(options.Issuer, user.Name, secret));
    }

    /// <summary>Step 2: the first code of the new authenticator. Then the new key and new recovery codes apply (the old ones are gone) and other devices are signed out.</summary>
    public async Task<Result<string[]>> FinishTotpChangeAsync(SessionIdentity who, string? code, string ip, CancellationToken ct = default)
    {
        string[] keys = ["acct:" + who.UserId, "ip:" + ip];
        if (limiter.WaitSeconds(keys) is > 0 and var wait) return Error.TooMany(wait);
        var now = clock.GetUtcNow();
        if (!_pendingTotp.TryGetValue(who.UserId, out var pending) || pending.Until < now)
        {
            _pendingTotp.TryRemove(who.UserId, out _);
            return TotpExpired;
        }
        var step = Totp.Check(pending.Secret, Clean(code), 0, now);
        if (step is null)
        {
            foreach (var k in keys) limiter.Fail(k);
            return WrongCode;
        }
        // only the owner of this entry may redeem it, and only once
        if (!_pendingTotp.TryRemove(new KeyValuePair<Guid, (string, DateTimeOffset)>(who.UserId, pending))) return TotpExpired;
        var (plain, hashes) = RecoveryCodes.Generate();
        await users.ReplaceTotpAsync(who.UserId, pending.Secret, hashes, ct, keepSession: who.Id, lastStep: step.Value);
        limiter.Succeed("acct:" + who.UserId);
        log.LogWarning("Account: authenticator replaced for {User} from {Ip}, new recovery codes, other devices signed out", who.UserName, ip);
        await AuditAsync(who.UserName, "totp.changed", ip);
        return plain;
    }

    /// <summary>
    /// Takes the authenticator away, with the current password (<c>BaseAppOptions.SecondFactor</c>, decision 769, AUTH-10). Only an app that signs in with a password alone allows it: elsewhere the last second factor cannot go (AUTH-06). The recovery codes go with it, the other devices are signed out,
    /// every remembered device is forgotten and the history says so. A person of the hub has none here, and a person who has none has nothing to remove.
    /// </summary>
    public async Task<Result> RemoveTotpAsync(SessionIdentity who, string? current, string ip, CancellationToken ct = default)
    {
        if (!options.SecondFactorOptional || who.ViaHub) return Error.Forbidden("totp.required", "This app needs a second factor.");
        var verified = await VerifyCurrentAsync(who, current, ip, ct);
        if (!verified.Ok) return verified.Error!;
        var user = verified.Value;
        _pendingTotp.TryRemove(user.Id, out _);
        if (!await users.RemoveTotpAsync(user.Id, who.Id, ct)) return Error.Conflict("totp.none", "There is no authenticator to remove.");
        limiter.Succeed("acct:" + user.Id);
        log.LogWarning("Account: authenticator removed for {User} from {Ip}, other devices signed out", user.Name, ip);
        await AuditAsync(user.Name, "totp.removed", ip);
        return Result.Success;
    }

    // ---- Sessions (the list of devices) ----

    /// <summary>What the hub needs to end its own session without asking (the ID token it gave this session), or null.</summary>
    public Task<string?> HubHintAsync(SessionIdentity who, CancellationToken ct = default) => who.ViaHub ? sessions.HubHintAsync(who.Id, ct) : Task.FromResult<string?>(null);

    /// <summary>Whether this session was made by a hand-over for an app in a cross-site frame (decision 759): its sign-out does not go on to the hub (the desk that frames the app stays as it is).</summary>
    public Task<bool> IsFramedSessionAsync(Guid sessionId, CancellationToken ct = default) => sessions.IsFramedAsync(sessionId, ct);

    public Task<SessionIdentity?> ResolveSessionAsync(string token, bool rotate, CancellationToken ct = default) => sessions.ResolveAsync(token, rotate, ct);

    public async Task LogoutAsync(SessionIdentity who, string ip, CancellationToken ct = default)
    {
        await sessions.DeleteAsync(who.Hash, ct);
        await AuditAsync(who.UserName, "logout", ip);
    }

    /// <summary>
    /// The same sign-out for the pages of 1.0 (AUTH-04): the caller of a page knows the id of its session, not the hash of the cookie (which may be a renewed value inside the
    /// grace time of the old one), so the session is ended by its id, of this person only. The history gets the same event as for <see cref="LogoutAsync"/>.
    /// </summary>
    public async Task LogoutSessionAsync(Guid userId, string userName, Guid sessionId, string ip, CancellationToken ct = default)
    {
        await sessions.DeleteByIdAsync(userId, sessionId, ct);
        await AuditAsync(userName, "logout", ip);
    }

    public async Task<int> LogoutOthersAsync(SessionIdentity who, string ip, CancellationToken ct = default, bool endAllKeys = false)
    {
        var ended = await sessions.DeleteOthersAsync(who.UserId, who.Id, ct, endAllKeys);
        // "end all other devices" also forgets every remembered device: a device that was signed out must not come back by its cookie (AUTH-18)
        var forgotten = await devices.ForgetAllAsync(who.UserId, ct);
        if (ended > 0 || endAllKeys) await AuditAsync(who.UserName, "sessions.ended", ip, ended + (endAllKeys ? ", every key ended" : ""));
        if (forgotten > 0) await AuditAsync(who.UserName, "devices.forgotten", ip, forgotten.ToString());
        await PersonChangedHooks.NotifyAsync(changed, new PersonChange(who.UserId, PersonChangeKind.SignedOutEverywhere), log, ct);       // after the commit (IPersonChanged)
        return ended;
    }

    /// <summary>Ends one device of the person. False when the session is not one of theirs.</summary>
    public async Task<bool> EndSessionAsync(SessionIdentity who, Guid sessionId, string ip, CancellationToken ct = default)
    {
        var ended = await sessions.DeleteByIdAsync(who.UserId, sessionId, ct);
        if (ended) await AuditAsync(who.UserName, "session.ended", ip);
        return ended;
    }

    /// <summary>Forgets one remembered device of the person (AUTH-18). False when it is not one of theirs.</summary>
    public async Task<bool> ForgetRememberedDeviceAsync(SessionIdentity who, Guid id, string ip, CancellationToken ct = default)
    {
        var forgotten = await devices.ForgetAsync(who.UserId, id, ct);
        if (forgotten) await AuditAsync(who.UserName, "device.forgotten", ip);
        return forgotten;
    }

    /// <summary>Forgets every remembered device of the person (AUTH-18) and says how many there were.</summary>
    public async Task<int> ForgetRememberedDevicesAsync(SessionIdentity who, string ip, CancellationToken ct = default)
    {
        var forgotten = await devices.ForgetAllAsync(who.UserId, ct);
        if (forgotten > 0) await AuditAsync(who.UserName, "devices.forgotten", ip, forgotten.ToString());
        return forgotten;
    }

    public Task<IReadOnlyList<SessionListItem>> ListSessionsAsync(SessionIdentity who, CancellationToken ct = default) => sessions.ListAsync(who.UserId, who.Id, ct);

    public Task<int> RecoveryLeftAsync(SessionIdentity who, CancellationToken ct = default) => users.RecoveryLeftAsync(who.UserId, ct);

    public Task<IReadOnlyList<AuditEntry>> HistoryAsync(SessionIdentity who, int limit = 50, CancellationToken ct = default) => audit.ListForUserAsync(who.UserId, limit, ct);
}
