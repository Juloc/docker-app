using Base.Core;
using Base.Data;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// How a person comes into an app by themselves (decision 401, AUTH-11): a member's invitation (mode 2), a stranger's registration in two steps like the first setup (modes 3 and 4: name and password, then the authenticator and the recovery codes), and the approval or the
/// refusal of a registration that waits (mode 3). The page of the stranger is public, so every step is limited per address with its own key (<c>register:</c>, AUTH-05), the number of begun tries is limited as a whole and a begun try that is not finished is removed after an
/// hour. The app's hook (<see cref="IRegistrationHook"/>) runs inside the transaction of the finish and of the approval, with the history line, so the app's rows and the person commit together or not at all. The history says <c>register.asked</c>, <c>register.done</c>,
/// <c>register.approved</c> and <c>register.refused</c>, never a secret (AUTH-10).
/// </summary>
public sealed class RegistrationService(RegistrationPolicy policy, UserStore users, SessionStore sessions, InviteStore invites, PeopleService people, AccountService accounts, PasswordHasher hasher, LoginLimiter limiter,
    AuditStore audit, AccountOptions options, NpgsqlDataSource db, TimeProvider clock, ILogger<RegistrationService> log, IRegistrationHook? hook = null)
{
    /// <summary>A begun registration that is not finished is removed after this long.</summary>
    public static readonly TimeSpan TryLifetime = TimeSpan.FromHours(1);

    /// <summary>So many begun and unfinished registrations at all: more and the page says to wait (a stranger cannot fill the table).</summary>
    public const int MaxBegun = 200;

    /// <summary>So many open invitations a member (not an administrator) may have at a time.</summary>
    public const int MemberInvites = 5;

    private static readonly Error Closed = Error.NotFound("register.closed", "Registration is not open.");
    private static readonly Error Order = Error.Invalid("setup.order", "Enter user name and password first.");
    private static readonly Error WrongCode = new(ErrorKind.Unauthorized, "totp.wrong", "The code is not right. Check the entry in the app and the clock of the phone; a code works once.");
    private static readonly Error NoPerson = Error.NotFound("people.unknown", "No such person.");
    private static readonly Error NotWaiting = Error.Conflict("people.not_pending", "This person is not waiting for approval.");

    private static Error Field(string field, string code, string message) => new(ErrorKind.Invalid, code, message, new Dictionary<string, string> { [field] = code });

    private static string Key(string ip) => "register:" + ip;

    /// <summary>The hint a registration page carried: a short word of letters, digits and <c>._:-</c>; anything else is none (the base gives it no meaning, the app's hook does).</summary>
    public static string? CleanHint(string? hint) => hint?.Trim() is { Length: > 0 and <= 64 } h && h.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-') ? h : null;

    /// <summary>Is a stranger's registration possible now: the mode says so, the app takes people in by itself, and the first setup is done (before it nobody can be approved, and the setup code is the only way in, AUTH-09).</summary>
    public async Task<RegistrationState> StateAsync(CancellationToken ct = default) =>
        new(policy.Enabled && policy.OpensRegistration && !await accounts.SetupNeededAsync(ct), policy.Mode, policy.Enabled && policy.MembersInvite);

    // ---- A member invites (mode 2) ----

    /// <summary>A person who is signed in makes an invitation with the role of the app; the same name rules as an administrator's. A member has a few open invitations at a time.</summary>
    public async Task<Result<PersonCreated>> InviteAsync(SessionIdentity actor, string? name, string ip, CancellationToken ct = default)
    {
        if (!policy.Enabled || !policy.MembersInvite) return Closed;
        if (!actor.Has(Roles.Admin) && await invites.CountOpenByAsync(actor.UserName, ct) >= MemberInvites) return Error.TooMany(600);
        return await people.CreateAsync(actor, name, policy.Options!.Role, ip, ct);
    }

    // ---- A stranger registers (modes 3 and 4) ----

    public async Task<Result<SetupStart>> BeginAsync(string? user, string? password, string? hint, string ip, CancellationToken ct = default)
    {
        if (!(await StateAsync(ct)).Open) return Closed;
        var key = Key(ip);
        if (limiter.WaitSeconds(key) is > 0 and var wait) return Error.TooMany(wait);
        hint = CleanHint(hint);
        if (hook is not null && await hook.CanRegisterAsync(hint, ct) is { } no) return no;

        await users.PurgeRegisteringAsync(clock.GetUtcNow() - TryLifetime, ct);
        if (await users.CountRegisteringAsync(ct) >= MaxBegun) return Error.TooMany(60);
        var name = PasswordPolicy.NormalizeUserName(user);
        if (name is null) return Field("user", "account.name", "User name: 1 to 32 characters of a-z, 0-9, dot, dash and underscore.");
        if (PasswordPolicy.Problem(password, name) is { } problem) return Field("password", problem, "The password is not strong enough.");

        var secret = Totp.NewSecret();
        var (plain, hashes) = RecoveryCodes.Generate();
        var made = await users.FindByNameAsync(name, ct) is null ? await users.CreateRegisteringAsync(name, await hasher.HashAsync(password!), secret, hashes, policy.Options!.Role, ct) : null;
        limiter.Fail(key);                                 // a begin counts, taken or not: five an hour from one address, then the wait doubles (AUTH-05)
        if (made is null) return Field("user", "people.name_taken", "This name is taken.");
        await AuditAsync(name, "register.asked", ip, "mode " + RegistrationWords.Of(policy.Mode));
        return new SetupStart(secret, Totp.Uri(options.Issuer, name, secret), plain);
    }

    private sealed class HookRefused(Error error) : Exception { public Error Error { get; } = error; }

    public async Task<Result<Registered>> FinishAsync(string? user, string? totp, string? hint, string ip, string? userAgent, CancellationToken ct = default)
    {
        if (!(await StateAsync(ct)).Open) return Closed;
        var key = Key(ip);
        if (limiter.WaitSeconds(key) is > 0 and var wait) return Error.TooMany(wait);

        var name = PasswordPolicy.NormalizeUserName(user);
        var begun = name is null ? null : await users.FindByNameAsync(name, ct);
        if (begun is not { State: PersonState.Registering })
        {
            limiter.Fail(key);                               // a second step for a name nobody began is somebody guessing at another's try
            return Order;
        }
        var step = Totp.Check(begun.TotpSecret, (totp ?? "").Replace(" ", ""), begun.TotpLastStep, clock.GetUtcNow());
        if (step is null) { limiter.Fail(key); return WrongCode; }

        var pending = policy.Mode == RegistrationMode.Approval;
        var joined = new PersonJoined(begun.Id, begun.Name, begun.Role ?? "", JoinKind.Registered, null, CleanHint(hint), pending);
        try
        {
            var done = await db.InTransactionAsync(async (conn, tx) =>
            {
                if (await conn.ExecAsync(tx, "update users set totp_confirmed = true, totp_last_step = $2, state = $3 where id = $1 and state = 'registering' and totp_last_step < $2", ct,
                        begun.Id, step.Value, pending ? PersonState.Pending : PersonState.Active) != 1) return false;
                if (hook is not null && await hook.JoinedAsync(SqlTx.Over(conn, tx), joined, ct) is { } refused) throw new HookRefused(refused);
                await TryAuditAsync(conn, tx, begun.Name, "register.done", ip, pending ? "waits for approval" : null, ct);
                return true;
            }, ct);
            if (!done) { limiter.Fail(key); return Order; }
        }
        catch (HookRefused e) { return e.Error; }

        log.LogInformation("Registration finished: {User} from {Ip}, {How}", begun.Name, ip, pending ? "waits for approval" : "signed in");
        if (pending) return new Registered(begun.Name, null, true);
        return new Registered(begun.Name, await sessions.CreateAsync(begun.Id, ip, userAgent, ct, confirmedAt: clock.GetUtcNow()), false);
    }

    // ---- An administrator approves or refuses (mode 3) ----

    private async Task<Result<UserRow>> WaitingAsync(Guid id, CancellationToken ct)
    {
        if (!policy.Enabled) return Closed;
        if (await users.FindByIdAsync(id, ct) is not { } person) return NoPerson;
        return person.State == PersonState.Pending ? person : NotWaiting;
    }

    public async Task<Result> ApproveAsync(SessionIdentity actor, Guid id, string ip, CancellationToken ct = default)
    {
        var waiting = await WaitingAsync(id, ct);
        if (!waiting.Ok) return waiting.Error!;
        var person = waiting.Value;
        var joined = new PersonJoined(person.Id, person.Name, person.Role ?? "", JoinKind.Approved, null, null, false);
        try
        {
            var done = await db.InTransactionAsync(async (conn, tx) =>
            {
                if (await conn.ExecAsync(tx, "update users set state = 'active' where id = $1 and state = 'pending'", ct, person.Id) != 1) return false;
                if (hook is not null && await hook.JoinedAsync(SqlTx.Over(conn, tx), joined, ct) is { } refused) throw new HookRefused(refused);
                await TryAuditAsync(conn, tx, person.Name, "register.approved", ip, $"by {actor.UserName}", ct);
                return true;
            }, ct);
            if (!done) return NotWaiting;
        }
        catch (HookRefused e) { return e.Error; }
        log.LogWarning("People: {Admin} approved {User}", actor.UserName, person.Name);
        return Result.Success;
    }

    public async Task<Result> RefuseAsync(SessionIdentity actor, Guid id, string ip, CancellationToken ct = default)
    {
        var waiting = await WaitingAsync(id, ct);
        if (!waiting.Ok) return waiting.Error!;
        var person = waiting.Value;
        var deleted = await db.InTransactionAsync(async (conn, tx) =>
        {
            if (await conn.ExecAsync(tx, "delete from users where id = $1 and state = 'pending'", ct, person.Id) != 1) return false;
            await TryAuditAsync(conn, tx, person.Name, "register.refused", ip, $"by {actor.UserName}", ct);
            return true;
        }, ct);
        if (!deleted) return NotWaiting;
        log.LogWarning("People: {Admin} refused {User}", actor.UserName, person.Name);
        return Result.Success;
    }

    /// <summary>The history line inside the transaction of the change: it commits with it. A line that cannot be written is logged and the change goes on (AUTH-10: the history must not be the reason an account step fails).</summary>
    private async Task TryAuditAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string user, string evt, string? ip, string? detail, CancellationToken ct)
    {
        try { await audit.AddAsync(conn, tx, user, evt, ip, detail, ct); }
        catch (PostgresException e) { log.LogError(e, "The security history could not be written"); throw; }       // inside a transaction a failed statement poisons it, so it cannot go on
    }

    private async Task AuditAsync(string user, string evt, string? ip, string? detail)
    {
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }
}
