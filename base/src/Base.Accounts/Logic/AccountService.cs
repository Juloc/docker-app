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
    SignInStepStore steps, RememberedDeviceStore devices, AccountOptions options, TimeProvider clock, ILogger<AccountService> log, HubSignInOffer? hubOffer = null)
{
    private static readonly Error LoginFailed = new(ErrorKind.Unauthorized, "auth.failed", "Sign-in failed. Check your entries.");
    /// <summary>The pending second step is missing, ran out, was used, had its tries used or belongs to another address: the person begins again (the page leads to the first step).</summary>
    public static readonly Error StepGone = new(ErrorKind.Unauthorized, "auth.step_gone", "The sign-in took too long or was interrupted. Please start again.");
    private static readonly Error SetupDone = Error.Conflict("setup.done", "The setup is already finished.");
    private static readonly Error BadInput = Error.Invalid("input", "The input is not valid.");
    private static readonly Error WrongCode = new(ErrorKind.Unauthorized, "totp.wrong", "The code is not right. Check the entry in the app and the clock of the phone; a code works once.");
    private static readonly Error TotpExpired = Error.Invalid("totp.expired", "The new key has expired. Please start again.");

    private static readonly Error EmergencyClosed = Error.NotFound("emergency.closed", "The emergency access is not open.");
    private static readonly Error WrongEmergencyCode = new(ErrorKind.Forbidden, "emergency.code", "The emergency code is not right. It stands in the log of the server.", new Dictionary<string, string> { ["code"] = "emergency.code" });

    private static readonly Error WrongSetupCode = new(ErrorKind.Forbidden, "setup.code", "The setup code is not right. It stands in the server log.", new Dictionary<string, string> { ["code"] = "setup.code" });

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
        if (emergencyAccess && await users.FindByNameAsync(name, ct) is { } existing && !IsUnfinishedTry(existing)) return Field("user", "people.name_taken", "This name is taken.");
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

    private static string LimitKey(bool emergencyAccess, string ip) => (emergencyAccess ? "emergency:" : "setup:") + ip;

    /// <summary>A person who began the setup (or the emergency access) and did not finish: active, no authenticator confirmed, not of the hub. The one kind of row a new try replaces.</summary>
    private static bool IsUnfinishedTry(UserRow row) => row.State == PersonState.Active && !row.TotpConfirmed && row.HubSub is null;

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

    private async Task<Result<SignInBegun>> BeginCoreAsync(string? userName, string? password, string ip, string? deviceToken, string? userAgent, CancellationToken ct)
    {
        var name = PasswordPolicy.NormalizeUserName(userName);
        string[] keys = name is null ? ["ip:" + ip] : ["ip:" + ip, "user:" + name];
        if (limiter.WaitSeconds(keys) is > 0 and var wait) return Error.TooMany(wait);
        if (password is null || password.Length is 0 or > PasswordPolicy.MaxLength) return BadInput;

        var user = name is null ? null : await users.FindByNameAsync(name, ct);
        if (user is { CanSignInLocally: false }) user = null;
        // an unknown name is checked against a dummy hash: the answer takes as long as for a known one
        var (passwordOk, needsRehash) = await hasher.VerifyAsync(password, user?.PasswordHash ?? await hasher.DummyHashAsync());

        // a person without a confirmed authenticator has no way in (AUTH-06): it is a failure like any other, never a different answer
        if (user is null || !passwordOk || !user.TotpConfirmed || user.TotpSecret.Length == 0)
        {
            foreach (var k in keys) limiter.Fail(k);
            log.LogWarning("Sign-in failed for {User} from {Ip}", name ?? "?", ip);
            if (user is not null) await AuditAsync(user.Name, "login.failed", ip);
            return LoginFailed;
        }

        if (needsRehash) await users.SetPasswordAsync(user.Id, await hasher.HashAsync(password), endSessions: false, ct);
        var now = clock.GetUtcNow();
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
        if (user is null || !user.CanSignInLocally) { await steps.DropAsync(stepToken, ct); return StepGone; }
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
            var (ok, _) = await hasher.VerifyAsync(current, user.PasswordHash);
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

    /// <summary>Sets a new password. Every other device is signed out, this one stays.</summary>
    public async Task<Result> ChangePasswordAsync(SessionIdentity who, string? current, string? next, string ip, CancellationToken ct = default)
    {
        var verified = await VerifyCurrentAsync(who, current, ip, ct);
        if (!verified.Ok) return verified.Error!;
        var user = verified.Value;
        if (PasswordPolicy.Problem(next, user.Name) is { } problem) return Field("next", problem, "The password is not strong enough.");
        if (next == current) return Field("next", "password.same", "The new password must differ from the current one.");
        await users.SetPasswordAsync(user.Id, await hasher.HashAsync(next!), endSessions: true, ct, keepSession: who.Id);
        limiter.Succeed("acct:" + user.Id);
        log.LogWarning("Account: password changed for {User} from {Ip}, other devices signed out", user.Name, ip);
        await AuditAsync(user.Name, "password.changed", ip);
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

    // ---- "Confirm it is you" before a dangerous step of an app (AUTH-15) ----

    /// <summary>So long a confirmation stands for the session it was given in: a sign-in, a press of the button of <c>/confirm</c>, or a sign-in at the hub of the last five minutes.</summary>
    public static readonly TimeSpan StepUpWindow = StepUpRule.Window;     // one rule for the logic and the service framework (1.0 step 6a)

    private static readonly Error StepUpNeeded = Error.Forbidden("stepup.needed", "Confirm it is you first.");

    private static string StepUpWay(UserRow user) =>
        user.HubSub is null ? StepUpWays.Password : user.TotpConfirmed && user.TotpSecret.Length > 0 ? StepUpWays.Totp : StepUpWays.Hub;

    /// <summary>How the person of this session confirms, and whether a proof of the last minutes stands. Null when the session's person is gone.</summary>
    public async Task<StepUpState?> StepUpStateAsync(SessionIdentity who, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(who.UserId, ct) is not { } user) return null;
        var at = await sessions.ConfirmedAtAsync(who.Id, ct);
        var fresh = IsFresh(at);
        return new StepUpState(StepUpWay(user), fresh, fresh ? at!.Value + StepUpWindow : null);
    }

    private bool IsFresh(DateTimeOffset? at)
    {
        return StepUpRule.IsFresh(at, clock.GetUtcNow());
    }

    /// <summary>
    /// The person confirms a dangerous step with a press of one button (decision 418, AUTH-15): no password, no code, no passkey. The confirmation then stands for this session for <see cref="StepUpWindow"/>. The press is written to the account's history
    /// (<c>stepup.confirmed</c>) with the purpose. The owner's choice, with its risk: a stolen session can confirm; what the press cannot do is be made by the AI, because it is a form of a page that only a session reaches (TOOL-03).
    /// </summary>
    /// <param name="purpose">what it is for, a short key of the app (<c>bank.key</c>); it stands in the history</param>
    public async Task<Result> ConfirmAsync(SessionIdentity who, string ip, string? purpose = null, CancellationToken ct = default)
    {
        var why = CleanPurpose(purpose);
        if (await users.FindByIdAsync(who.UserId, ct) is not { } user) return Error.Unauthorized();
        await sessions.SetConfirmedAsync(who.Id, clock.GetUtcNow(), ct);
        log.LogInformation("Confirmed: {User} from {Ip} for {Purpose}", user.Name, ip, why ?? "-");
        await AuditAsync(user.Name, "stepup.confirmed", ip, why);
        return Result.Success;
    }

    /// <summary>
    /// The check before a dangerous step of an app (AUTH-15): it passes only while a confirmation of the last <see cref="StepUpWindow"/> stands for this session, else <c>stepup.needed</c> (403): the page leads to <c>/confirm</c>.
    /// </summary>
    public async Task<Result> RequireConfirmedAsync(SessionIdentity who, CancellationToken ct = default) =>
        IsFresh(await sessions.ConfirmedAtAsync(who.Id, ct)) ? Result.Success : StepUpNeeded;

    private static string? CleanPurpose(string? purpose) =>
        purpose is null ? null : new string([.. purpose.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-').Take(60)]) is { Length: > 0 } p ? p : null;

    // ---- Sessions (the list of devices) ----

    /// <summary>What the hub needs to end its own session without asking (the ID token it gave this session), or null.</summary>
    public Task<string?> HubHintAsync(SessionIdentity who, CancellationToken ct = default) => who.ViaHub ? sessions.HubHintAsync(who.Id, ct) : Task.FromResult<string?>(null);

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

    public async Task<int> LogoutOthersAsync(SessionIdentity who, string ip, CancellationToken ct = default)
    {
        var ended = await sessions.DeleteOthersAsync(who.UserId, who.Id, ct);
        // "end all other devices" also forgets every remembered device: a device that was signed out must not come back by its cookie (AUTH-18)
        var forgotten = await devices.ForgetAllAsync(who.UserId, ct);
        if (ended > 0) await AuditAsync(who.UserName, "sessions.ended", ip, ended.ToString());
        if (forgotten > 0) await AuditAsync(who.UserName, "devices.forgotten", ip, forgotten.ToString());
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
