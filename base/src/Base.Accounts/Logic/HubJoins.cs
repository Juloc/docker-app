using Base.Core;
using Base.Data;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Accounts;

/// <summary>What comes next for a pending sign-in through the hub (<see cref="HubJoins.LookAsync"/>).</summary>
public enum HubStep
{
    /// <summary>No row: never begun in this browser, used, or run out.</summary>
    Gone,
    /// <summary>It may not go on (<see cref="HubLook.Why"/>).</summary>
    Refused,
    /// <summary>Nothing to ask: sign in (and make the person when the hub's id is still unknown).</summary>
    Finish,
    /// <summary>A proof names an account that the row does not name yet: the row is bound to it, then the question is asked.</summary>
    Bind,
    /// <summary>"Connect your hub account with your account X?"</summary>
    Question,
    /// <summary>"Do you already have an account here?"</summary>
    Choice,
    /// <summary>The person has an account and no proof yet: the app's own sign-in first.</summary>
    SignInFirst,
}

public sealed record HubLook(HubStep Step, HubPending? Pending = null, Guid? AccountId = null, string? AccountName = null, Error? Why = null);

/// <summary>
/// Joining a person of the hub to an account the app already has. Never by name or mail: the account is the one a proof names (the session in this browser, or what the host has just checked itself), the hub's id is the one of a flow that was
/// finished in this browser (a pending row bound to its cookie), and one press joins them. Nothing here reads an address: no parameter names an account.
/// </summary>
public sealed class HubJoins(HubJoinStore store, UserStore users, HubAccounts accounts, AuditStore audit, AppRoles roles, NpgsqlDataSource db, SessionStore sessions, ILogger<HubJoins> log)
{
    public static readonly Error Gone = new(ErrorKind.Forbidden, "hub.state", "The sign-in had run out or was used. Please start again.");
    public static readonly Error Taken = Error.Conflict("hub.taken", "This account is already connected to another one.");
    private static readonly Error NoAccess = Error.Forbidden("hub.no_access", "The central sign-in gave no role this app knows, or the account is blocked here.");

    /// <param name="session">the person of the session in this browser, if there is one (it wins over <paramref name="host"/>)</param>
    /// <param name="host">the person the host named from a session it checked itself</param>
    /// <param name="asksFirst">the app asks an unknown person whether they have an account before it makes one</param>
    public async Task<HubLook> LookAsync(string? token, Guid? session, Guid? host, bool asksFirst, CancellationToken ct = default)
    {
        var row = await store.FindAsync(token, ct);
        if (row is null) return new HubLook(HubStep.Gone);
        if (await users.FindByHubSubAsync(row.Sub, ct) is { } owner)
            return row.Connect && owner.Id != row.UserId ? new HubLook(HubStep.Refused, row, Why: Taken) : new HubLook(HubStep.Finish, row);
        var proven = (session ?? host) is { } id ? await users.FindByIdAsync(id, ct) : null;
        if (proven is not null && proven.State != PersonState.Active) return new HubLook(HubStep.Refused, row, proven.Id, proven.Name, NoAccess);
        var candidate = proven is { HubSub: null, OidcSub: null } ? proven : null;
        if (row.Connect)
        {
            if (candidate is not null && candidate.Id == row.UserId) return new HubLook(HubStep.Question, row, candidate.Id, candidate.Name);
            if (session is null) return new HubLook(HubStep.SignInFirst, row);
            return new HubLook(HubStep.Refused, row, proven?.Id, proven?.Name, proven?.Id == row.UserId ? Taken : Gone);
        }
        if (candidate is not null) return new HubLook(candidate.Id == row.UserId ? HubStep.Question : HubStep.Bind, row, candidate.Id, candidate.Name);
        if (row.HaveAccount) return session is null ? new HubLook(HubStep.SignInFirst, row) : new HubLook(HubStep.Refused, row, proven?.Id, proven?.Name, Taken);
        return new HubLook(asksFirst ? HubStep.Choice : HubStep.Finish, row);
    }

    /// <summary>The account the question names from now on (<see cref="HubStep.Bind"/>).</summary>
    public Task NameAccountAsync(string token, Guid account, CancellationToken ct = default) => store.BindAsync(token, account, ct);

    /// <summary>"I have an account" or "another account": no account is bound any more, and nobody new is made for this row.</summary>
    public Task DeclareAccountAsync(string? token, CancellationToken ct = default) => store.DeclareAccountAsync(token, ct);

    /// <summary>The single-use code that hands the row from a frame to a window of its own.</summary>
    public Task<string?> IssueWindowAsync(string? token, CancellationToken ct = default) => store.IssueWindowAsync(token, ct);

    /// <summary>The window takes the hand-over (once, and only with the cookie of the same browser).</summary>
    public Task<bool> RedeemWindowAsync(string? token, string? code, string? back, CancellationToken ct = default) => store.RedeemWindowAsync(token, code, back, ct);

    /// <summary>Forgets the waiting sign-in of this browser (the person signed out of the app).</summary>
    public Task DropAsync(string? token, CancellationToken ct = default) => store.DropAsync(token, ct);

    /// <summary>Records a refusal that <see cref="LookAsync"/> answered and drops the row.</summary>
    public async Task RefuseAsync(string? token, HubLook look, string ip, CancellationToken ct = default)
    {
        await store.DropAsync(token, ct);
        await AuditRefusedAsync(look.AccountName, ip, look.Why?.Code ?? Gone.Code);
    }

    /// <summary>
    /// The one press: the account takes the hub's id and the person is signed in through the hub, all in ONE transaction. The pending row is taken whatever follows (one press, one try). The hub's id must be free (the unique index decides
    /// between two at once), the account active and not joined, and both the proof and what the page showed must be the account the row names.
    /// </summary>
    /// <param name="shown">the account the question showed; compared, never used to find one</param>
    /// <param name="replaced">the session of this browser that the new one replaces</param>
    public async Task<Result<SignedIn>> JoinAsync(string? token, Guid? proof, Guid shown, string ip, string? userAgent, Guid? replaced, CancellationToken ct = default)
    {
        Error? why = null;
        string? name = null;
        try
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            var row = await store.TakeAsync(conn, tx, token, ct);
            if (row is null) return Gone;
            var account = proof is { } id && row.UserId == id && shown == id ? await users.FindByIdAsync(id, ct) : null;
            name = account?.Name;
            if (account is null) why = Gone;
            else if (!roles.Knows(row.Role) || (row.Role != Base.Service.Permissions.AdminRole && await users.CountActiveAdminsAsync(ct) == 0)) why = NoAccess;
            else if (await conn.ExecAsync(tx, "update users set hub_sub = $2, hub_linked = true, hub_name = $3, hub_issuer = $4 where id = $1 and state = 'active' and hub_sub is null and oidc_sub is null", ct, account.Id, row.Sub, row.Name, row.Issuer) != 1)
                why = account.State != PersonState.Active ? NoAccess : Taken;
            else
            {
                var session = await sessions.CreateAsync(conn, tx, account.Id, ip, userAgent, row.Sid, row.Hint, row.AuthTime, ct);
                if (replaced is { } old) await conn.ExecAsync(tx, "delete from sessions where id = $1 and user_id = $2", ct, old, account.Id);
                await audit.AddAsync(conn, tx, account.Name, "hub.linked", ip, row.Name, ct);       // whose hub account: a name from outside, normalised and short (HubAccounts.WantedName)
                await tx.CommitAsync(ct);
                log.LogWarning("Central sign-in: the account of {User} is now joined to the hub, from {Ip}", account.Name, ip);
                return new SignedIn(account.Name, account.Roles, session, 0);
            }
            await tx.CommitAsync(ct);          // the row is used up
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            why = Taken;                       // somebody else took this hub id at the same moment
            await store.DropAsync(token, CancellationToken.None);
        }
        log.LogWarning("Central sign-in: joining refused ({Code}) from {Ip}", why!.Code, ip);
        await AuditRefusedAsync(name, ip, why.Code);
        return why;
    }

    /// <summary>Signs in without joining: the person of the hub's id, made now when it is unknown (with the app's rows, <see cref="IRegistrationHook"/>). The row is used up.</summary>
    /// <param name="proof">while a proof names an account that could be joined, nobody is made</param>
    public async Task<Result<SignedIn>> FinishAsync(string? token, Guid? proof, string ip, string? userAgent, CancellationToken ct = default)
    {
        var row = await store.TakeAsync(token, ct);
        if (row is null) return Gone;
        var owner = await users.FindByHubSubAsync(row.Sub, ct);
        if (row.Connect && owner?.Id != row.UserId) return Gone;
        if (owner is null && proof is { } id && await users.FindByIdAsync(id, ct) is { HubSub: null, OidcSub: null }) return Gone;
        return await accounts.SignInAsync(row.Identity, ip, userAgent, ct);
    }

    private async Task AuditRefusedAsync(string? name, string ip, string reason)
    {
        try { await audit.AddAsync(name ?? "hub", "hub.refused", ip, reason, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
    }
}
