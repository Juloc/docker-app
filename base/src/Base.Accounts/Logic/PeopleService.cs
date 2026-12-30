using Base.Core;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>
/// Managing people (admin only, checked at the endpoint with <c>RequireRole</c>): create by invitation link, change the role, block, delete.
/// One role per person, from the list of the app. Somebody must always be able to administer the app, so the last active admin can neither lose the
/// role nor be blocked or deleted (AUTH-12). Every change is written to the history of that person, with the name of the admin (AUTH-10).
/// </summary>
public sealed class PeopleService(UserStore users, SessionStore sessions, AccessEnding ending, InviteStore invites, PasswordHasher hasher, LoginLimiter limiter, AuditStore audit,
    AppRoles roles, AccountOptions options, TimeProvider clock, IEnumerable<IPersonDeleting> deleting, ILogger<PeopleService> log, IRegistrationHook? hook = null, IEnumerable<IPersonChanged>? changed = null)
{
    // Changes that could leave the app without an admin run one at a time. An app is one container (OPS-01), so a lock in the process is enough.
    private static readonly SemaphoreSlim OneChangeAtATime = new(1, 1);

    private static readonly Error LastAdmin = Error.Conflict("people.last_admin", "The last administrator cannot lose the role, be blocked or be deleted.");
    private static readonly Error OutsideDelete = Error.Conflict("people.outside_delete", "A person of the outside sign-in cannot be deleted here, the provider owns them: block them instead.");
    private static readonly Error Self = Error.Conflict("people.self", "You cannot do this to yourself.");
    private static readonly Error NoPerson = Error.NotFound("people.unknown", "No such person.");
    private static readonly Error ByHub = Error.Conflict("people.managed_by_hub", "The role of this person comes from the central sign-in.");
    private static readonly Error BadLink = new(ErrorKind.Forbidden, "invite.invalid", "This invitation link is not valid (anymore).");
    private static readonly Error WrongCode = new(ErrorKind.Unauthorized, "totp.wrong", "The code is not right. Check the entry in the app and the clock of the phone; a code works once.");

    private static Error Field(string field, string code, string message) => new(ErrorKind.Invalid, code, message, new Dictionary<string, string> { [field] = code });

    public Task<IReadOnlyList<PersonRow>> ListAsync(CancellationToken ct = default) => users.ListAsync(ct);

    public async Task<IReadOnlyList<AuditEntry>?> HistoryAsync(Guid id, CancellationToken ct = default) =>
        await users.FindByIdAsync(id, ct) is { } u ? await audit.ListForUserAsync(u.Id, 50, ct) : null;

    // ---- Create and invite ----

    public async Task<Result<PersonCreated>> CreateAsync(SessionIdentity actor, string? name, string? role, string ip, CancellationToken ct = default)
    {
        var clean = PasswordPolicy.NormalizeUserName(name);
        if (clean is null) return Field("name", "account.name", "User name: 1 to 32 characters of a-z, 0-9, dot, dash and underscore.");
        if (!roles.Knows(role)) return Field("role", "people.role", "This role does not exist.");
        if (await users.FindByNameAsync(clean, ct) is not null) return Field("name", "people.name_taken", "This name is taken.");
        UserRow person;
        try { person = await users.CreateInvitedAsync(clean, role!, ct); }
        catch (Npgsql.PostgresException e) when (e.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation) { return Field("name", "people.name_taken", "This name is taken."); }
        var (token, until) = await invites.CreateAsync(person.Id, actor.UserName, ct);
        await AuditAsync(person.Name, "person.created", ip, $"by {actor.UserName}, role {role}");
        log.LogWarning("People: {Admin} created {User} with the role {Role}", actor.UserName, person.Name, role);
        return new PersonCreated(new PersonRow(person.Id, person.Name, role, PersonState.Invited, false, clock.GetUtcNow(), null), new Invitation(token, until));
    }

    /// <summary>A new link for a person who has not finished the setup (the old link stops working).</summary>
    public async Task<Result<Invitation>> ReinviteAsync(SessionIdentity actor, Guid id, string ip, CancellationToken ct = default)
    {
        await users.ExpireImportsAsync(clock.GetUtcNow() - options.ImportWindow, ct);          // an import that ran out is an invited person now (decision 757)
        if (await users.FindByIdAsync(id, ct) is not { State: PersonState.Invited } person) return NoPerson;
        var (token, until) = await invites.CreateAsync(person.Id, actor.UserName, ct);
        await AuditAsync(person.Name, "invite.created", ip, $"by {actor.UserName}");
        return new Invitation(token, until);
    }

    // ---- Role, block, delete ----

    public async Task<Result> SetRoleAsync(SessionIdentity actor, Guid id, string? role, string ip, CancellationToken ct = default)
    {
        string? before = null;
        var result = await ChangeAsync(id, async person =>
        {
            if (!roles.Knows(role)) return Field("role", "people.role", "This role does not exist.");
            if (person.Outside) return ByHub;
            if (!await users.TrySetRoleAsync(person.Id, role!, ct)) return LastAdmin;
            // what the role allows changes now: the person signs in again with the new role (the guard reads it from the database, so also open sessions see it at once)
            await AuditAsync(person.Name, "person.role", ip, $"by {actor.UserName}, {person.Role} to {role}");
            before = person.Role ?? "";
            return Result.Success;
        }, ct);
        // after the commit and outside the lock (IPersonChanged); a role the person already had is no change
        if (result.Ok && !string.Equals(before, role, StringComparison.Ordinal)) await PersonChangedHooks.NotifyAsync(changed, new PersonChange(id, PersonChangeKind.RoleChanged, before, role), log, ct);
        return result;
    }

    public async Task<Result> SetBlockedAsync(SessionIdentity actor, Guid id, bool blocked, string ip, CancellationToken ct = default)
    {
        var did = false;
        var result = await ChangeAsync(id, async person =>
        {
            if (person.Id == actor.UserId) return Self;
            if (person.State == PersonState.Invited) return Error.Conflict("people.invited", "This person has not finished the setup yet.");
            if (person.State == PersonState.Pending) return Error.Conflict("people.pending", "This person waits for approval: approve or refuse first.");
            if (blocked && person.State == PersonState.Active && person.Role == Base.Accounts.Roles.Admin && await users.CountOtherActiveAdminsAsync(person.Id, ct) == 0) return LastAdmin;
            var already = blocked ? person.State == PersonState.Blocked : person.State == PersonState.Active;       // nothing to change: no hook
            did = !already;
            // a blocked person is out now, with every key and link, and unblocking brings none of them back (AccessEnding, one transaction with the block)
            AccessEnded? ended = null;
            if (blocked) ended = await ending.RunAsync(person.Id, tx => users.SetStateAsync(tx, person.Id, PersonState.Blocked, ct), ct);
            else await users.SetStateAsync(person.Id, PersonState.Active, ct);
            if (blocked) await AuditAsync(person.Name, "person.blocked", ip, $"by {actor.UserName}{Ended(ended!)}");
            else await AuditAsync(person.Name, "person.unblocked", ip, $"by {actor.UserName}");
            log.LogWarning("People: {Admin} changed the block of {User}, blocked now: {Blocked}", actor.UserName, person.Name, blocked);
            return Result.Success;
        }, ct);
        if (result.Ok && did) await PersonChangedHooks.NotifyAsync(changed, new PersonChange(id, blocked ? PersonChangeKind.Blocked : PersonChangeKind.Unblocked), log, ct);       // after the commit and outside the lock (IPersonChanged)
        return result;
    }

    /// <summary>
    /// Deletes a person, the ONE place that does (decision 588): the app's hooks (<see cref="IPersonDeleting.VetoAsync"/>) are asked here, so no caller can forget them. The cheap refusals come first (yourself, nobody), then the hooks, OUTSIDE the lock that serialises
    /// changes of people (a hook that calls a change of a person itself must not wait for a lock this call holds), and only then, under the lock, what the lock protects is checked again (the person is still there, the last active administrator stays) and the row goes.
    /// A veto is the app's answer at that moment, not a lock on its data: it may change before the row goes (the hooks cannot hold the rows of the app's own tables), so an app whose rule must hold for ever also protects it where it keeps the data.
    /// </summary>
    public async Task<Result> DeleteAsync(Caller admin, Guid id, string ip, CancellationToken ct = default)
    {
        if (id == admin.UserId) return Self;
        if (await users.FindByIdAsync(id, ct) is not { } target) return NoPerson;
        if (target.OidcSub is not null) return OutsideDelete;          // the provider owns this person: a deleted one would come back at the next sign-in, so only Block (which can be undone) is offered (AUTH-19)
        var vetoed = await PersonDeleteHooks.VetoAsync(deleting, id, admin, log, ct);
        if (!vetoed.Ok) return vetoed;
        return await ChangeAsync(id, async person =>
        {
            if (person.State == PersonState.Active && person.Role == Base.Accounts.Roles.Admin && await users.CountOtherActiveAdminsAsync(person.Id, ct) == 0) return LastAdmin;
            // what outlives the row (the keys of apps they allowed, invitations they made, the app's own rows) ends with it, in one transaction; sessions, settings and recovery codes go with the row
            var ended = await ending.RunAsync(person.Id, tx => users.DeleteAsync(tx, person.Id, ct), ct);
            await AuditAsync(person.Name, "person.deleted", ip, $"by {admin.Name}{Ended(ended)}");
            log.LogWarning("People: {Admin} deleted {User}", admin.Name, person.Name);
            return Result.Success;
        }, ct);
    }

    // the connected apps whose key the person had allowed stop working with them: the history names them, so another administrator connects them again
    private static string Ended(AccessEnded ended) => ended.Apps.Count == 0 ? "" : ", connections ended: " + string.Join(", ", ended.Apps);

    private async Task<Result> ChangeAsync(Guid id, Func<UserRow, Task<Result>> change, CancellationToken ct)
    {
        await OneChangeAtATime.WaitAsync(ct);
        try
        {
            // an import that ran out is nobody who can sign in: it must not count as the other administrator
            await users.ExpireImportsAsync(clock.GetUtcNow() - options.ImportWindow, ct);
            if (await users.FindByIdAsync(id, ct) is not { } person) return NoPerson;
            return await change(person);
        }
        finally { OneChangeAtATime.Release(); }
    }

    // ---- The invited person: three steps behind the link (the link is the only proof, so every step is limited) ----

    /// <summary>The open invitation of a link and its person, or the one answer of a dead link; every try counts per address (AUTH-11). The passkey ceremony of an invitation opens its link the same way.</summary>
    internal async Task<Result<(InviteRow Invite, UserRow Person)>> OpenAsync(string? token, string ip, CancellationToken ct)
    {
        var key = "invite:" + ip;
        if (limiter.WaitSeconds(key) is > 0 and var wait) return Error.TooMany(wait);
        if (string.IsNullOrEmpty(token) || await invites.FindOpenAsync(token, ct) is not { } invite
            || await users.FindByIdAsync(invite.UserId, ct) is not { State: PersonState.Invited } person)
        {
            limiter.Fail(key);
            return BadLink;
        }
        return (invite, person);
    }

    public async Task<Result<InviteInfo>> CheckInviteAsync(string? token, string ip, CancellationToken ct = default)
    {
        var open = await OpenAsync(token, ip, ct);
        return open.Ok ? new InviteInfo(open.Value.Person.Name, open.Value.Person.Role) : open.Error!;
    }

    /// <summary>Step 1: the invited person chooses a password; the answer is the authenticator key and the recovery codes. Nothing counts before step 2.</summary>
    public async Task<Result<SetupStart>> BeginInviteAsync(string? token, string? password, string ip, CancellationToken ct = default)
    {
        var open = await OpenAsync(token, ip, ct);
        if (!open.Ok) return open.Error!;
        var person = open.Value.Person;
        if (PasswordPolicy.Problem(password, person.Name) is { } problem) return Field("password", problem, "The password is not strong enough.");
        var secret = Totp.NewSecret();
        var (plain, hashes) = RecoveryCodes.Generate();
        await users.SetUpInvitedAsync(person.Id, await hasher.HashAsync(password!), secret, hashes, ct);
        return new SetupStart(secret, Totp.Uri(options.Issuer, person.Name, secret), plain);
    }

    /// <summary>
    /// Step 2: the first code of the authenticator, or (<paramref name="later"/>, only while the second factor is optional, decision 789) the person leaves the authenticator for later: no code is asked and the person is active without one. The link is used up and the person is signed in.
    /// With <c>Required</c> the step cannot be left out ("invite.order").
    /// </summary>
    public async Task<Result<SignedIn>> FinishInviteAsync(string? token, string? totp, string ip, string? userAgent, CancellationToken ct = default, bool later = false)
    {
        if (later && !options.SecondFactorOptional) return Error.Conflict("invite.order", "This app asks for an authenticator with the invitation.");
        var open = await OpenAsync(token, ip, ct);
        if (!open.Ok) return open.Error!;
        var (invite, person) = open.Value;
        if (person.PasswordHash.Length == 0) return Error.Invalid("setup.order", "Choose a password first.");
        // the app's hook (decision 401) runs inside the transaction that makes the person active: its rows and the person commit together, or neither does
        var joined = new PersonJoined(person.Id, person.Name, person.Role ?? "", JoinKind.InviteFinished, invite.CreatedBy, null, false);
        Func<SqlTx, ValueTask<Error?>>? inside = hook is null ? null : tx => hook.JoinedAsync(tx, joined, ct);
        Result<bool> redeemed;
        if (later) redeemed = await invites.RedeemWithoutAuthenticatorAsync(invite, inside, ct);
        else
        {
            var step = Totp.Check(person.TotpSecret, (totp ?? "").Replace(" ", ""), 0, clock.GetUtcNow());
            if (step is null)
            {
                limiter.Fail("invite:" + ip);
                return WrongCode;
            }
            redeemed = await invites.RedeemAsync(invite, step.Value, inside, ct);
        }
        if (!redeemed.Ok) return redeemed.Error!;
        if (!redeemed.Value) return BadLink;
        var session = await sessions.CreateAsync(person.Id, ip, userAgent, ct);
        await AuditAsync(person.Name, "invite.used", ip, later ? "authenticator later" : null);
        log.LogInformation("People: {User} finished the setup from an invitation{Later}", person.Name, later ? " without an authenticator" : "");
        return new SignedIn(person.Name, person.Roles, session, later ? 0 : RecoveryCodes.Count);
    }

    /// <summary>
    /// The invitation finished with a passkey (decision 788): the link is used up, the person is active (without a password unless step 1 set one, without an authenticator), the passkey is stored and the recovery codes are made, in one transaction and with the same hook as the other ways.
    /// The session is a passkey session (the proof of the person is fresh, so a password can be added at once, AUTH-17). The plain codes go back to be shown once (AUTH-07); only their hashes are stored. The ceremony itself is <see cref="PasskeyService"/>'s.
    /// </summary>
    internal async Task<Result<(SignedIn Done, string[] Recovery)>> FinishInviteWithPasskeyAsync(InviteRow invite, UserRow person, PasskeyNew key, string name, string ip, string? userAgent, CancellationToken ct)
    {
        var (plain, hashes) = RecoveryCodes.Generate();
        var joined = new PersonJoined(person.Id, person.Name, person.Role ?? "", JoinKind.InviteFinished, invite.CreatedBy, null, false);
        var now = clock.GetUtcNow();
        var redeemed = await invites.RedeemWithPasskeyAsync(invite, key, name, hashes, now, hook is null ? null : tx => hook.JoinedAsync(tx, joined, ct), ct);
        if (!redeemed.Ok) return redeemed.Error!;
        if (!redeemed.Value) return BadLink;
        var session = await sessions.CreateAsync(person.Id, ip, userAgent, ct, confirmedAt: now, strength: PasskeyRules.Passkey);
        await AuditAsync(person.Name, "invite.used", ip, "passkey");
        await AuditAsync(person.Name, "passkey.added", ip, name);
        log.LogInformation("People: {User} finished an invitation with a passkey", person.Name);
        return (new SignedIn(person.Name, person.Roles, session, plain.Length), plain);
    }

    private async Task AuditAsync(string user, string evt, string? ip, string? detail = null)
    {
        try { await audit.AddAsync(user, evt, ip, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }
}
