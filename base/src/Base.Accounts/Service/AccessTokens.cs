using Base.Core;
using Base.Service;

namespace Base.Accounts;

// The services behind the page of the access tokens (1.3, TOOL-02, SEC-07). They carry the permission of the settings (decision 348): the same who may connect other apps may hand out a key to the tool door. A token is made by its own person alone,
// so nobody, the administrator included, ever holds a key that acts as somebody else; the administrator sees and takes back everybody's. A token itself is never written anywhere (not the history, not a log): only the answer of
// CreateAccessToken holds it, once.

/// <summary>
/// The tokens for the page: an administrator sees everybody's, anyone else only their own, and any signed-in person may ask (a token acts as the person, so the person can always see it). Never a token, not even its hash. One statement; at most <see cref="AccessTokenStore.ListLimit"/> rows,
/// live ones first. A read, so it is no tool and shows nothing secret.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ListAccessTokens : Service<None, AccessTokenList>
{
    // any signed-in person may see their OWN tokens (decision 352): a token acts as the person, so the person must always be able to find it, also after the role lost the permission of the settings; only the administrator sees others'
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<AccessTokenList>> Run(Call<None> c)
    {
        var everybody = c.Caller.Role == Permissions.AdminRole;
        return new AccessTokenList(await c.Sql.QueryAsync(AccessTokenStore.ListSql, AccessTokenStore.ReadRow, c.Ct, everybody, c.UserId));
    }
}

/// <summary>
/// Makes an access token (TOOL-02) for the caller, never for another person. A step with a step-up (AUTH-15): the press of the "Really?" serves this one call, so every token asks again; critical (SVC-02), so never a tool
/// (TOOL-04). The input is checked first (a name of 1 to 60 characters, 1 to 365 days), so a wrong request never asks "Really?". The answer holds the token ONCE; the history gets <c>token.create</c> with the name, the rights and the days, never the token
/// or its hash. The token and the entry go in one transaction.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class CreateAccessToken(AccessTokenStore tokens, AuditStore audit, TimeProvider clock) : Service<NewAccessToken, AccessTokenCreated>
{
    public const string Purpose = "token.create";

    public override ServiceInfo Info => new(Op.Write, BasePermissions.Settings, Area.Admin) { StepUp = Purpose };

    protected override Error? Validate(NewAccessToken input)
    {
        var v = new Validator();
        v.Text("name", input.Name, 60);
        v.Int("days", input.Days, 1, AccessTokenStore.MaxDays);
        return v.Error;
    }

    protected override async ValueTask<Result<AccessTokenCreated>> Run(Call<NewAccessToken> c)
    {
        var name = c.In.Name.Trim();
        var made = await tokens.CreateAsync(c.Tx, c.UserId, c.UserId, name, c.In.Days, c.In.ReadOnly, clock.GetUtcNow(), c.Ct);
        if (made is null) return Error.NotFound("people.unknown", "No such person.");
        var rights = c.In.ReadOnly ? "read only" : "read and write";
        await audit.AddAsync(c.Tx, c.Caller.Name, "token.create", c.Client.Address, $"{name} ({rights}, {c.In.Days} days)", c.Ct);
        return made;
    }
}

/// <summary>
/// Takes an access token back: it stops at once and stays in the list as revoked. The administrator reaches any token, anyone else only their own (another person's id is "not found" for them). A step with a step-up, like making one. The
/// history gets <c>token.revoke</c> with the name, and, for another person's token, an entry in that person's history too.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RevokeAccessToken(AccessTokenStore tokens, AuditStore audit, TimeProvider clock) : Service<Guid, None>
{
    public const string Purpose = "token.revoke";

    // any signed-in person may take back their OWN tokens (decision 352); the administrator any. Still a step with a step-up
    public override ServiceInfo Info => new(Op.Write, Permissions.Session) { StepUp = Purpose };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var done = await tokens.RevokeAsync(c.Tx, c.In, c.Caller.Role == Permissions.AdminRole, c.UserId, clock.GetUtcNow(), c.Ct);
        if (done is not { } token) return Error.NotFound("token.unknown", "This token is not there (anymore).");
        var other = token.PersonId != c.UserId;
        await audit.AddAsync(c.Tx, c.Caller.Name, "token.revoke", c.Client.Address, $"{token.Name}{(other ? " of " + token.PersonName : "")}", c.Ct);
        if (other) await audit.AddAsync(c.Tx, token.PersonName, "token.revoke.by", c.Client.Address, $"{token.Name} by {c.Caller.Name}", c.Ct);
        return new None();
    }
}
