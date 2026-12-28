using Base.Core;
using Base.Service;

namespace Base.Accounts;

// The keys a person gives themself for a door of the app (decision 1088), for the app's own settings page. Each reaches the caller's OWN keys only, whatever the role; an administrator takes back another person's with RevokeAccessToken. A key is never written anywhere (not the history, not a log):
// only the answer of CreateOwnKey holds it, once.

/// <summary>
/// A new key of the caller for a scope of the app that a person may give themself. A step with a step-up (AUTH-15), never a tool. At most <see cref="AccessTokenStore.OwnLimit"/> live keys of a scope; it lives 1 to 365 days and reads and writes.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class CreateOwnKey(AccessTokenStore tokens, TokenScopes scopes, Permissions permissions, AuditStore audit, TimeProvider clock) : Service<NewOwnKey, AccessTokenCreated>
{
    public const string Purpose = "key.create";

    public override ServiceInfo Info => new(Op.Write, Permissions.Session) { StepUp = Purpose };

    protected override Error? Validate(NewOwnKey input)
    {
        var v = new Validator();
        v.Text("name", input.Name, 60);
        v.Int("days", input.Days, 1, AccessTokenStore.MaxDays);
        return v.Error;
    }

    protected override async ValueTask<Result<AccessTokenCreated>> Run(Call<NewOwnKey> c)
    {
        if (scopes.Find(c.In.Scope) is not { } scope) return Error.NotFound("key.scope_unknown", "There is no such kind of key.");
        if (!scope.SelfService) return Error.Forbidden("key.not_self", "A person cannot give themself this kind of key.");
        if (!permissions.Has(c.Caller.Role, scope.Permission)) return Error.Forbidden();
        if (await tokens.LockOwnAsync(c.Tx, c.UserId, scope.Name, c.Ct) >= AccessTokenStore.OwnLimit) return Error.Conflict("key.too_many", "There are too many keys of this kind. Take one back first.");
        var name = c.In.Name.Trim();
        var made = await tokens.CreateAsync(c.Tx, c.UserId, c.UserId, name, c.In.Days, readOnly: false, clock.GetUtcNow(), c.Ct, scope.Name);
        if (made is null) return Error.NotFound("people.unknown", "No such person.");
        await audit.AddAsync(c.Tx, c.Caller.Name, "token.create", c.Client.Address, $"{name} ({scope.Name}, {c.In.Days} days)", c.Ct);
        return made;
    }
}

/// <summary>The caller's own live keys of one scope: name, when it was made, when it ends and was last used.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ListOwnKeys(TokenScopes scopes) : Service<string, OwnKeyList>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<OwnKeyList>> Run(Call<string> c)
    {
        if (scopes.Find(c.In) is null) return Error.NotFound("key.scope_unknown", "There is no such kind of key.");
        var rows = await c.Sql.QueryAsync(AccessTokenStore.OwnListSql, AccessTokenStore.ReadOwn, c.Ct, c.UserId, c.In);
        return new OwnKeyList(rows);
    }
}

/// <summary>Ends one of the caller's own keys at once. Another person's id is "not found", for an administrator too. A step with a step-up, like making one.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RevokeOwnKey(AccessTokenStore tokens, AuditStore audit, TimeProvider clock) : Service<Guid, None>
{
    public const string Purpose = "key.revoke";

    public override ServiceInfo Info => new(Op.Write, Permissions.Session) { StepUp = Purpose };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (await tokens.RevokeOwnAsync(c.Tx, c.In, c.UserId, clock.GetUtcNow(), c.Ct) is not { } name) return Error.NotFound("token.unknown", "This token is not there (anymore).");
        await audit.AddAsync(c.Tx, c.Caller.Name, "token.revoke", c.Client.Address, name, c.Ct);
        return new None();
    }
}
