using Base.Core;
using Base.Service;

namespace Base.Accounts;

// The granting half of connect (CONTRACT-03): the services behind the consent page (read the connected app of an origin, grant, deny) and behind the two doors that answer without a session (redeem a code, unlink by the app's key).
// The checks are in ConnectRules, the rows in ConnectStore; nothing here fetches anything from the asking app, and no key or code is ever written to the history.

/// <summary>The connected app of an origin, if there is one (for "already connected" and the changed return address on the consent page). One statement. The permission of the settings: only the one who may connect sees it.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadConnectedApp : Service<string, ConnectedApp?>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings);

    protected override async ValueTask<Result<ConnectedApp?>> Run(Call<string> c) =>
        (await c.Sql.QueryAsync(ConnectStore.ByOriginSql, ConnectStore.Read, c.Ct, c.In)).FirstOrDefault();
}

/// <summary>
/// What the person allowed (Allow on the consent page): issues the one-time code. A critical step (AUTH-15): it runs only when the person pressed the button of the "Really?" that names it, and that press serves this one call, so every grant asks again. The input is checked first, so a wrong request never asks "Really?". The key is not
/// made here but when the code is redeemed; the history names the person and the app, never a code. Write: the code row and the history entry go in one transaction.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class GrantConnect(ConnectStore store, ConnectOptions options, AuditStore audit) : Service<ConnectGrantInput, ConnectGranted>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.Settings) { StepUp = "connect.grant" };

    protected override Error? Validate(ConnectGrantInput input) =>
        DenyConnect.Check(options, input.Request) is { } bad ? bad
        : input.Scopes.Length == 0 || !input.Scopes.All(s => input.Request.Want.Contains(s, StringComparer.Ordinal)) ? Error.Invalid("connect.no_scope", "Tick at least one right the app asked for.")
        : ConnectRules.IssProblem(input.Iss) is not null ? Error.Invalid("connect.insecure", "Connect needs this app to be reached over https.") : null;

    protected override async ValueTask<Result<ConnectGranted>> Run(Call<ConnectGrantInput> c)
    {
        var req = c.In.Request;
        var existing = (await c.Tx.QueryAsync(ConnectStore.ByOriginSql, ConnectStore.Read, c.Ct, req.Origin)).FirstOrDefault();
        // an origin known with ANOTHER return address needs the person's tick (else a page of the same origin could send the keys to another path). The one exception is the family's own fixed path (decision 1055)
        if (existing is not null && ConnectRules.ReturnNeedsTick(existing.ReturnUri, req.Return) && !c.In.ReplaceReturn)
            return Error.Conflict("return_changed", "This app was connected with another return address.");
        // what cannot be given now is never granted, whatever the post claims (decision 1057); it is kept with the code, so the exchange names it
        var off = await options.UnavailableAsync(req.Want, req.Origin, c.Ct);
        var given = c.In.Scopes.Where(s => !off.ContainsKey(s)).ToArray();
        if (given.Length == 0) return Error.Invalid("connect.nothing", "None of the ticked rights can be given now.");
        var missing = req.Want.Where(off.ContainsKey).Select(s => new ConnectMissing(s, off[s].Code)).ToList();
        var code = ConnectRules.NewCode();
        await store.IssueCodeAsync(c.Tx, c.In with { Scopes = given }, c.UserId, ConnectRules.Hash(code), c.Ct, missing);
        var moved = existing is { ReturnUri.Length: > 0 } && existing.ReturnUri != req.Return ? $" return {Short(req.Return)} was {Short(existing.ReturnUri)}" : "";
        await audit.AddAsync(c.Tx, c.Caller.Name, "connect.grant", c.Client.Address, $"{req.Name} ({req.Origin}){moved} scopes={string.Join(",", given)}{(existing is null ? "" : " again")}{(req.NewKey ? " newKey" : "")}{(missing.Count == 0 ? "" : " missing=" + string.Join(",", missing.Select(m => m.Scope + ":" + m.Code)))}", c.Ct);
        return new ConnectGranted(code, existing is not null);
    }

    /// <summary>A path in the history line, cut in the middle so that two long ones never push the rights off the line.</summary>
    private static string Short(string uri)
    {
        var path = ConnectRules.ReturnPath(uri);
        return path.Length <= 80 ? path : path[..50] + "…" + path[^29..];
    }
}

/// <summary>Deny on the consent page: nothing is created, the history says the person refused. Write (one entry in a transaction of its own).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class DenyConnect(ConnectOptions options, AuditStore audit) : Service<ConnectRequest, None>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.Settings);

    /// <summary>The request as the service must see it: it passes the same checks as at the page (a wrong request is not trusted because it came through a form).</summary>
    internal static Error? Check(ConnectOptions options, ConnectRequest r) =>
        ConnectRules.IsConsistent(r, options) ? null : Error.Invalid("invalid", "The request is not valid.");

    protected override Error? Validate(ConnectRequest input) => Check(options, input);

    protected override async ValueTask<Result<None>> Run(Call<ConnectRequest> c)
    {
        await audit.AddAsync(c.Tx, c.Caller.Name, "connect.deny", c.Client.Address, $"{c.In.Name} ({c.In.Origin})", c.Ct);
        return new None();
    }
}

/// <summary>
/// The exchange (<c>POST /api/connect/token</c>): the server of the asking app gives the code, the verifier and the return address, and gets the key once; when the asking app proves it holds the live key of this very origin (the marker <c>keyKeep=1</c> and that key as Bearer) the key is kept and rights are added, unless the code
/// was granted for <c>newKey=1</c>; every other exchange makes a fresh key (decision 369). No session: the code, its verifier and the return address are the proof. A wrong verifier or return
/// address uses the code up; a second presentation of a redeemed code fails and, with the right verifier and return address, takes back what the code made (RFC 6749 4.1.2). The history gets an entry for every exchange, replay and failed try of a real
/// code (never the code, the verifier or a key; a code nobody issued leaves none). Execute: the logic owns its transaction, and the doors count wrong tries per address before anything is compared.
/// </summary>
public sealed class RedeemConnect(ConnectStore store, ConnectOptions options) : Service<ConnectRedeemInput, ConnectRedeemed>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(ConnectRedeemInput input)
    {
        var v = new Validator();
        if (string.IsNullOrEmpty(input.Code) || input.Code.Length > 200) v.Fail("code", Validator.NotValid);
        if (string.IsNullOrEmpty(input.Verifier) || input.Verifier.Length > 200) v.Fail("code_verifier", Validator.NotValid);
        if (input.Return is not { Length: > 0 and <= 300 } || ConnectRules.UriProblem(input.Return) is not null) v.Fail("return", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ConnectRedeemed>> Run(Call<ConnectRedeemInput> c)
    {
        var result = await store.RedeemAsync(ConnectRules.Hash(c.In.Code), c.In.Verifier, ConnectRules.Canonical(c.In.Return)!, c.Client.Address, c.In.HeldKey, [.. options.Scopes.Select(s => s.Key)], c.Ct);
        return result.Outcome switch
        {
            ConnectRedeem.Ok => result.Redeemed!,
            ConnectRedeem.Unavailable => Error.Invalid("unavailable", "None of the rights can be given now."),
            _ => Error.Invalid("invalid_grant", "The code is not valid (anymore)."),
        };
    }
}

/// <summary>
/// The install exchange (<c>POST /api/connect/token</c> with <c>grant: "install"</c>, decision 405): the app the Docker app installs gives the install code and its origin and gets its key once, with no browser and no person. The granter's hook
/// (<see cref="ConnectOptions.Install"/>) decides what the code stands for; without a hook there is no such grant. No session: the code is the proof, and the door counts wrong tries per address before anything is compared. Execute: the logic owns its
/// transaction, as for <see cref="RedeemConnect"/>. The history gets <c>connect.installed</c> (the app and its rights, never the code or a key) or, for a code the granter made, <c>connect.failed</c>.
/// </summary>
public sealed class InstallConnect(ConnectStore store, ConnectOptions options) : Service<ConnectInstallInput, ConnectRedeemed>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(ConnectInstallInput input)
    {
        var v = new Validator();
        if (string.IsNullOrEmpty(input.Code) || input.Code.Length > 200) v.Fail("code", Validator.NotValid);
        // a lower case origin and nothing else: the spelling a browser sends in Origin, so what the hook binds the code to is one thing
        if (input.Origin is not { Length: > 0 and <= 200 } || ConnectRules.UriProblem(input.Origin) is not null || ConnectRules.OriginOf(input.Origin) != input.Origin) v.Fail("origin", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ConnectRedeemed>> Run(Call<ConnectInstallInput> c)
    {
        if (options.Install is null) return Error.Invalid("unsupported_grant_type", "This app takes no install grant.");
        var result = await store.InstallAsync(c.In, c.Client.Address, [.. options.Scopes.Select(s => s.Key)], c.Ct);
        return result.Outcome switch
        {
            ConnectRedeem.Ok => result.Redeemed!,
            ConnectRedeem.Unavailable => Error.Invalid("unavailable", "None of the rights can be given now."),
            _ => Error.Invalid("invalid_grant", "The code is not valid (anymore)."),
        };
    }
}

/// <summary>The key of an app that unlinks itself (<c>DELETE /api/connect/me</c>): the key is revoked. No session: the key is the proof. A key that is not a live key of this app is <c>invalid_key</c>.</summary>
public sealed class UnlinkConnect(ConnectStore store) : Service<string, ConnectedApp>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(string input) => string.IsNullOrEmpty(input) || input.Length > 200 ? Error.Unauthorized("invalid_key", "The key is not valid.") : null;

    protected override async ValueTask<Result<ConnectedApp>> Run(Call<string> c) =>
        await store.RevokeByKeyAsync(c.In, c.Client.Address, c.Ct) is { } app ? app : Error.Unauthorized("invalid_key", "The key is not valid.");
}

/// <summary>The connected apps for the administrator's list: origin, name, scopes, when connected, and whether the key was taken back. Never a key, not even its hash. One statement; the permission of the settings.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ListConnectedApps : Service<None, IReadOnlyList<ConnectedApp>>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings);

    protected override async ValueTask<Result<IReadOnlyList<ConnectedApp>>> Run(Call<None> c) =>
        await c.Sql.QueryAsync(ConnectStore.ListSql, ConnectStore.Read, c.Ct);
}

/// <summary>
/// The administrator takes back the key of a connected app (a key that leaked, an app that is retired): it stops at once, and the entry stays in the list as taken back (connecting again revives it). A critical step (AUTH-15): the press of the "Really?" serves
/// this one call. The history gets <c>connect.revoke</c> with the person and the app, in the same transaction. An app that is not there, or whose key is already gone, is not found.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RevokeConnectedApp(ConnectStore store, AuditStore audit) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.Settings) { StepUp = "connect.revoke" };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var app = await store.RevokeByIdAsync(c.Tx, c.In, c.Ct);
        if (app is null) return Error.NotFound("connect.app_unknown", "This app is not connected (anymore).");
        await audit.AddAsync(c.Tx, c.Caller.Name, "connect.revoke", c.Client.Address, $"{app.Name} ({app.Origin})", c.Ct);
        await store.NotifyChangedAsync(c.Tx, app, app.Scopes, [], c.Ct);       // the granter's hook (ConnectOptions.OnChanged) runs in this transaction; if it throws, the revoke is undone
        return new None();
    }
}

/// <summary>
/// The rights a connected app declares for itself, as the hub knows them (JulOS: from its catalog), by the app's origin. The hub app registers one; the base registers none, so without it <see cref="WidenConnect"/> refuses every request (decision 776).
/// An origin that is not known, or an app that declares nothing, answers an empty list.
/// </summary>
public interface IDeclaredScopes
{
    ValueTask<IReadOnlyCollection<string>> ForAsync(string origin, CancellationToken ct);
}

/// <summary>
/// The granter adds rights the app itself declares to a live link (a tap on a tile of the store): no reconnect, no new key, no write to the tables by the app (decision 776). It is a critical step by its danger (it hands out rights, so it is never a tool,
/// TOOL-04) but asks no "Really?": the owner of the family chose one tap on 15 December 2026 for a right the app declared, and it is the one exception of AUTH-15. Only rights in both lists are added: the ones the hub's <see cref="IDeclaredScopes"/> says the app
/// declares AND the ones this app offers (<see cref="ConnectOptions.Scopes"/>, checked again in <see cref="ConnectStore.WidenAsync"/>), and only to a live link, never a removal. Without a registered <see cref="IDeclaredScopes"/> every request is refused. A refusal, an unknown or
/// taken-back origin, or nothing new that is allowed is not found (<c>connect.widen_none</c>) and changes nothing. The history gets <c>connect.widen</c> with the rights before and after, in the same transaction as the change and the granter's hook.
/// </summary>
[NoTool("it hands out rights, so it is never a tool (TOOL-04)")]
public sealed class WidenConnect(ConnectStore store, IEnumerable<IDeclaredScopes> declared) : Service<ConnectWidenInput, ConnectedApp>
{
    private const string None = "There is no live link of this app, or it holds no new right it declares.";

    public override ServiceInfo Info => new(Op.Write, BasePermissions.Settings) { Danger = Danger.Critical };

    protected override Error? Validate(ConnectWidenInput input)
    {
        var v = new Validator();
        if (input.Origin is not { Length: > 0 and <= 200 } || ConnectRules.UriProblem(input.Origin) is not null || ConnectRules.OriginOf(input.Origin) != input.Origin) v.Fail("origin", Validator.NotValid);
        if (input.Scopes is not { Length: > 0 and <= 32 } || input.Scopes.Any(s => string.IsNullOrEmpty(s) || s.Length > 100)) v.Fail("scopes", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ConnectedApp>> Run(Call<ConnectWidenInput> c)
    {
        var provider = declared.FirstOrDefault();
        if (provider is null) return Error.NotFound("connect.widen_none", None);
        var theirs = (await provider.ForAsync(c.In.Origin, c.Ct)).ToHashSet(StringComparer.Ordinal);
        var allowed = c.In.Scopes.Where(theirs.Contains).Distinct(StringComparer.Ordinal).ToArray();
        if (allowed.Length == 0) return Error.NotFound("connect.widen_none", None);
        return await store.WidenAsync(c.Tx, c.In.Origin, allowed, c.Ct, c.Caller.Name, c.Client.Address) is { } app ? app : Error.NotFound("connect.widen_none", None);
    }
}
