using Base.Core;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>
/// What the app wants done with the two answers of the first start's welcome step, when the first account is made (decision 802): the language and the time zone become the installation's defaults, and the language also the new person's own. The base's web layer registers the one
/// that writes the settings; an app needs none. It is called after the account exists and cannot undo it: a refusal or a failure is logged and the account stays.
/// </summary>
public interface IFirstStartDefaults
{
    /// <summary>The words the person chose (a language code of the app and a time zone name, either may be null or something the settings refuse, which is then left out).</summary>
    Task ApplyAsync(Guid person, string? language, string? zone, CancellationToken ct);
}

/// <summary>
/// The first account of an installation, the ways of the guided first start (decision 802, AUTH-09): the code of the server log is checked (wrong ones count per address, as ever), and then the account is made either with a password, while the second factor is optional
/// (the person can set an authenticator up afterwards, never forced, decision 789), or with a passkey whose ceremony is bound to the code and to the person who began (<see cref="PasskeyService"/>), as an invitation's is bound to its link (decision 788). The older two-step way of a
/// password with a first code of the authenticator stays in <see cref="AccountService"/> (<c>BeginSetupAsync</c>, <c>FinishSetupAsync</c>), for an app that requires the second factor and for the emergency access.
/// </summary>
public sealed class FirstAccountService(AccountService accounts, UserStore users, SessionStore sessions, PasswordHasher hasher, LoginLimiter limiter, SetupCode setupCode, AuditStore audit,
    AccountOptions options, TimeProvider clock, ILogger<FirstAccountService> log, IEnumerable<IFirstStartDefaults>? defaults = null)
{
    /// <summary>The gate and the code: the setup is open, the address is not locked, the code is right. A wrong code counts against the address. Nothing is changed and the code is not used up.</summary>
    internal async Task<Result<SetupCode>> OpenAsync(string? code, string ip, CancellationToken ct)
    {
        if (!await accounts.SetupNeededAsync(ct) || setupCode.IsUsed) return AccountService.SetupDone;      // used: an account is being made at this moment, or was
        var key = AccountService.LimitKey(false, ip);
        if (limiter.WaitSeconds(key) is > 0 and var wait) return Error.TooMany(wait);
        if (!setupCode.Matches(code))
        {
            limiter.Fail(key);
            log.LogWarning("Wrong setup code from {Ip}", ip);
            return AccountService.WrongSetupCode;
        }
        return setupCode;
    }

    /// <summary>Only the code: the first step of the first start asks it before the welcome page is shown.</summary>
    public async Task<Result> CheckCodeAsync(string? code, string ip, CancellationToken ct)
    {
        var open = await OpenAsync(code, ip, ct);
        return open.Ok ? Result.Success : open.Error!;
    }

    private static Error Field(string field, string code, string message) => new(ErrorKind.Invalid, code, message, new Dictionary<string, string> { [field] = code });

    /// <summary>The name the first account will have, or the error that stands at the name's field.</summary>
    private async Task<Result<string>> NameAsync(string? user, CancellationToken ct)
    {
        var name = PasswordPolicy.NormalizeUserName(user);
        if (name is null) return Field("user", "account.name", "User name: 1 to 32 characters of a-z, 0-9, dot, dash and underscore.");
        if (await users.FindByNameAsync(name, ct) is { Imported: true }) return Field("user", "people.name_taken", "This name is taken.");
        return name;
    }

    /// <summary>
    /// The first account with a password and no authenticator (only while the second factor is optional): the person is an administrator, active and signed in at once, and the authenticator is an offer afterwards. No recovery codes are made: they replace the code of an authenticator, and there is none
    /// (setting one up later makes them and shows them once). The code is used up.
    /// </summary>
    public async Task<Result<SignedIn>> CreateWithPasswordAsync(string? code, string? user, string? password, string? language, string? zone, string ip, string? userAgent, CancellationToken ct)
    {
        if (!options.SecondFactorOptional) return Error.Conflict("setup.order", "This app asks for an authenticator with the first account.");
        var open = await OpenAsync(code, ip, ct);
        if (!open.Ok) return open.Error!;
        var named = await NameAsync(user, ct);
        if (!named.Ok) return named.Error!;
        var name = named.Value;
        if (PasswordPolicy.Problem(password, name) is { } problem) return Field("password", problem, "The password is not strong enough.");

        var hash = await hasher.HashAsync(password!);          // before the lock: the lock of the first account is held only for the few statements
        UserRow? person = null;
        var taken = false;
        try { person = await users.CreateFirstConfirmedAsync(name, hash, Totp.NewSecret(), [Roles.Admin], () => taken = setupCode.TryTake(), ct); }
        finally { if (person is null && taken) setupCode.Release(); }
        if (person is null) return AccountService.SetupDone;     // somebody was faster (a double click, a script): the normal refusal, not an error
        var token = await sessions.CreateAsync(person.Id, ip, userAgent, ct, confirmedAt: clock.GetUtcNow());
        await AuditAsync(name, "setup.done", ip, "password");
        log.LogInformation("First setup finished, account {User} created.", name);
        await DefaultsAsync(person.Id, language, zone, ct);
        return new SignedIn(name, person.Roles, token, 0);
    }

    /// <summary>The person who begins the first account with a passkey: made like the one of the two-step way (active, not confirmed, no password; an earlier unfinished try is replaced). The ceremony's challenge is bound to this person.</summary>
    internal async Task<Result<UserRow>> BeginPasskeyPersonAsync(string? code, string? user, string ip, CancellationToken ct)
    {
        var open = await OpenAsync(code, ip, ct);
        if (!open.Ok) return open.Error!;
        var named = await NameAsync(user, ct);
        if (!named.Ok) return named.Error!;
        return await users.CreateAsync(named.Value, "", Totp.NewSecret(), confirmed: false, [], roles: [Roles.Admin], replacePending: true, ct);
    }

    /// <summary>The person a passkey ceremony of the first setup belongs to: the one who began with this name, still unfinished and without a password.</summary>
    internal async Task<Result<UserRow>> PendingPasskeyPersonAsync(string? code, string? user, string ip, CancellationToken ct)
    {
        var open = await OpenAsync(code, ip, ct);
        if (!open.Ok) return open.Error!;
        var name = PasswordPolicy.NormalizeUserName(user);
        if (name is null || await users.FindByNameAsync(name, ct) is not { PasswordHash.Length: 0, State: PersonState.Active, TotpConfirmed: false, Outside: false, HubLinked: false, Imported: false, NoTotp: false } pending)
            return Error.Invalid("setup.order", "Enter the name first.");
        return pending;
    }

    /// <summary>The account is complete: the passkey and the person are saved (<see cref="UserStore.ConfirmFirstWithPasskeyAsync"/>), the code is used up, the person is signed in with a passkey session and the answers of the welcome step become the defaults.</summary>
    internal async Task<Result<(SignedIn Done, string[] Recovery)>> FinishPasskeyAsync(UserRow pending, PasskeyNew key, string passkeyName, string? language, string? zone, string ip, string? userAgent, CancellationToken ct)
    {
        var (plain, hashes) = RecoveryCodes.Generate();
        var now = clock.GetUtcNow();
        var taken = false;
        var made = false;
        try { made = await users.ConfirmFirstWithPasskeyAsync(pending.Id, key, passkeyName, hashes, now, () => taken = setupCode.TryTake(), ct); }
        finally { if (!made && taken) setupCode.Release(); }
        if (!made) return AccountService.SetupDone;
        var token = await sessions.CreateAsync(pending.Id, ip, userAgent, ct, confirmedAt: now, strength: PasskeyRules.Passkey);
        await AuditAsync(pending.Name, "setup.done", ip, "passkey");
        await AuditAsync(pending.Name, "passkey.added", ip, passkeyName);
        log.LogInformation("First setup finished with a passkey, account {User} created.", pending.Name);
        await DefaultsAsync(pending.Id, language, zone, ct);
        return (new SignedIn(pending.Name, pending.Roles, token, plain.Length), plain);
    }

    /// <summary>The defaults of the welcome step for the person who just finished the two-step way (the account is found by its name).</summary>
    internal async Task DefaultsForAsync(string user, string? language, string? zone, CancellationToken ct)
    {
        if (await users.FindByNameAsync(user, ct) is { } person) await DefaultsAsync(person.Id, language, zone, ct);
    }

    private async Task DefaultsAsync(Guid person, string? language, string? zone, CancellationToken ct)
    {
        foreach (var hook in defaults ?? [])
        {
            try { await hook.ApplyAsync(person, language, zone, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "The language and the time zone of the first start could not be kept."); }
        }
    }

    private async Task AuditAsync(string user, string evt, string? ip, string? detail = null)
    {
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }
}
