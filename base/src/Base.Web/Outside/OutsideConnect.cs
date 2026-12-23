using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Npgsql;

namespace Base.Web;

/// <summary>Where the connect door sends the person: the provider's authorization address, and the state the flow cookie carries (the same value, which only the browser that began it holds).</summary>
public sealed record OutsideBegun(string AuthorizeUrl, string State);

/// <summary>What a finished connect made: the label of the account (the person's own), and whether it replaced ANOTHER account of the same person at this provider (the old grant is queued to be revoked; the app drops what it kept for the old account).</summary>
public sealed record OutsideConnected(string Label, bool Switched);

/// <summary>
/// The logic of connecting an outside account (decision 367), the one place the doors and the services share: the start of a flow, the finish under the person's own session and the disconnect. An app whose own service must do more at the same moment (keep
/// its own rows, read the lists of the account) calls these and wraps them in its own service; the services of the base are thin wrappers over the same methods.
/// </summary>
public sealed class OutsideConnect(OutsideStore store, OutsideClientResolver clients, OutsideClient client, OutsideHttp http, OutsideRevoker revoker, OutsideStandInGuard standIn, Permissions permissions, AuditStore audit, ISessionGate gate, DataSources data, TimeProvider clock)
{
    /// <summary>
    /// Starts a flow for the signed-in person: a random state (only its hash is stored), a PKCE verifier (S256; sealed), the hash of the person's session (only that session may finish it) and the address the person goes to. The redirect address is this app's own
    /// callback at <paramref name="origin"/>, which must be https or this machine (the provider sends a code there); with the hub's client it is the hub's one return address, registered at the hub first (decision 892). Fails with <c>outside.no_client</c> while no client is stored
    /// and with <c>outside.hub_unreachable</c> when the hub does not register the start.
    /// </summary>
    public async Task<Result<OutsideBegun>> BeginAsync(Caller caller, OutsideProvider provider, string origin, CancellationToken ct)
    {
        if (ConnectRules.OriginOf(origin) is not { } own || ConnectRules.IssProblem(own) is not null) return Error.Invalid("outside.insecure", "Connecting an outside account needs this app to be reached over https.");
        var used = await clients.ResolveAsync(provider.Name, ct);          // the own client first, else the one of the linked hub (decision 857)
        if (used is not { Client: var cl } || standIn.Refuses(cl.ClientId)) return Error.Invalid("outside.no_client", "This provider is not set up for this installation.");
        var state = ConnectRules.NewState();
        var verifier = ConnectRules.NewVerifier();
        var redirect = own + provider.CallbackPath;
        // with the hub's client Google knows one address only, the hub's: the start is registered there, and the exchange later sends the same address (decision 892)
        if (used.Source == OutsideClientSource.Hub)
        {
            if (await clients.RegisterReturnAsync(own, OutsideRules.StateHash(state), ct) is not { } hubs) return Error.Conflict("outside.hub_unreachable", "JulOS cannot be reached, so Google was not opened.");
            redirect = hubs;
        }
        await store.SaveFlowAsync(provider.Name, OutsideRules.StateHash(state), caller.UserId, OutsideRules.SessionHash(caller.SessionId), verifier, redirect, cl.ClientId, ct);       // the flow remembers the client it began with
        return new OutsideBegun(client.AuthorizeUrl(provider, cl.ClientId, redirect, state, verifier), state);
    }

    /// <summary>
    /// Finishes a connect under the person's own session: takes THEIR flow for THIS session that already holds a code (once), exchanges it (the PKCE verifier and the client secret), asks the app's hook which account it is, checks that the granted scopes are exactly the
    /// ones asked for, and keeps the tokens sealed. A grant that is refused (wrong scope, unknown account) is queued to be revoked and revoked at once, but only when nothing depends on it (and never on the hub's client, which other apps share, decision 892): not the same account that is connected already, not an account another person
    /// holds (a provider revokes by grant, so that would end the other grant too). Another account for the same person queues the old grant.
    /// </summary>
    public async Task<Result<OutsideConnected>> FinishAsync(Caller caller, OutsideProvider provider, ClientInfo from, CancellationToken ct)
    {
        if (caller.Via != Via.Browser) return Error.Forbidden("outside.browser_only", "Only the person's own session connects an account.");
        if (!permissions.Has(caller.Role, provider.Permission)) return Error.Forbidden();
        var user = caller.UserId;
        var flow = await store.TakeFinishableFlowAsync(user, provider.Name, OutsideRules.SessionHash(caller.SessionId), ct);
        if (flow is null) return Error.NotFound("outside.flow", "There is no connect to finish (it ran out, or it was started in another session).");
        var used = await clients.ResolveAsync(provider.Name, ct);
        if (used is not { Client: var cl } || standIn.Refuses(cl.ClientId)) return Error.Invalid("outside.no_client", "This provider is not set up for this installation.");

        // the client may have changed since the authorize step (an own one saved over the hub's, the hub's changed): the code belongs to the old client and is not exchanged with this one's secret
        if (flow.ClientId is not null && flow.ClientId != cl.ClientId) return Error.Invalid("outside.client_changed", "The client of this provider changed while you were connecting. Please connect again.");

        OutsideTokenResponse t;
        try { t = await client.ExchangeAsync(provider, cl.ClientId, cl.ClientSecret, flow.Code, flow.RedirectUri, flow.Verifier, ct); }
        catch (OutsideException e) { clients.NoteFailure(used, e.Failure); return Error.Invalid("outside.exchange_failed", "The provider did not accept the sign-in."); }

        // a client from the hub (or the own one that is the hub's) is shared with other apps: nothing here revokes such a grant (decision 892)
        if (used.Source == OutsideClientSource.Own) await clients.LearnHubClientAsync(provider.Name, ct);
        var shared = used.Source == OutsideClientSource.Hub || await store.IsHubClientAsync(provider.Name, cl.ClientId, ct);

        var existing = await store.GetAsync(user, provider.Name, ct);
        var label = await LabelAsync(provider, t.AccessToken, ct);
        var sameAccount = existing is not null && label is not null && string.Equals(existing.Label, label, StringComparison.OrdinalIgnoreCase);
        var holder = label is null ? null : await store.HolderOfAsync(provider.Name, label, ct);
        var otherHolds = holder is { } h && h != user;

        // revoked at once only when nothing depends on the grant; with an unknown account and an existing connection nothing is revoked (it may be the same account)
        async Task RefuseAsync()
        {
            if (!shared && !sameAccount && !otherHolds && (existing is null || label is not null))
            {
                await store.QueueRevokeAsync(user, provider.Name, t.RefreshToken ?? t.AccessToken, label, cl.ClientId, ct);
                await revoker.TryRunDueAsync(user, ct);
            }
        }

        if (!OutsideRules.ScopesMatch(t.Scope, provider.Scopes)) { await RefuseAsync(); return Error.Invalid("outside.scope", "The provider granted other permissions than the ones asked for."); }
        // the account must be known: without it "one account, one person" cannot be checked, so nothing is kept
        if (label is null) { await RefuseAsync(); return Error.Invalid("outside.account_unknown", "The provider did not say which account this is."); }
        if (otherHolds) return Error.Conflict("outside.account_in_use", "This account is connected by another person.");
        var switching = existing is { Label: not null } && !sameAccount;
        if (t.RefreshToken is null && (switching || existing?.RefreshToken is not { Length: > 0 })) return Error.Invalid("outside.no_refresh", "The provider gave no long-lived access; connect again.");

        // the save is a write like any other (AUTH-12): the session and the person are checked AGAIN inside its transaction, because the exchange took a while and the person may have been blocked, deleted or signed out meanwhile
        var failed = await SaveFramedAsync(caller, provider, from, label, t, cl.ClientId, shared, ct);
        if (failed is not null)
        {
            if (failed.Code == "outside.no_client") await revoker.TryRunDueAsync(user, ct);          // the save queued the new grant itself
            else if (failed.Code != "outside.account_in_use") await RefuseAsync();          // a connect that another person won at the same moment leaves that person's grant alone; any other refusal revokes this one
            return failed;
        }
        if (switching) await revoker.TryRunDueAsync(user, ct);
        return new OutsideConnected(label, switching);
    }

    /// <summary>The save of a finished connect in its own write frame: the session still holds (and the person is active), the connection, the revoke queue's cleanup and the history line commit together. Null when it was saved, else the fixed error (also when the provider's client was removed meanwhile: nothing is saved and the grant is queued for revoking).</summary>
    private async Task<Error?> SaveFramedAsync(Caller caller, OutsideProvider provider, ClientInfo from, string label, OutsideTokenResponse t, string clientId, bool shared, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(data.Write, ct);
        try
        {
            if (!await gate.HoldsAsync(tx, caller, ct)) { await tx.RollbackAsync(); return Error.Unauthorized(); }
            if (!await store.SaveAsync(tx, caller.UserId, provider.Name, label, t.RefreshToken, t.AccessToken, clock.GetUtcNow().AddSeconds(t.ExpiresIn), provider.ScopeText, clientId, shared, ct))
            {
                // an administrator removed the client while the exchange ran (decision 581): nothing was saved, and the new grant was queued for revoking by the statement itself, so the queue row is committed
                await tx.CommitAsync(ct);
                return Error.Invalid("outside.no_client", "This provider is not set up for this installation.");
            }
            await audit.AddAsync(tx, caller.Name, "outside.connect", from.Address, $"provider={provider.Name}", ct);        // the history names the provider only, never the label or a token
            await tx.CommitAsync(ct);
            return null;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { await tx.RollbackAsync(); return Error.Conflict("outside.account_in_use", "This account is connected by another person."); }       // two connects at the same moment
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { await tx.RollbackAsync(); return Error.Conflict("outside.person_gone", "The person is not there any more."); }              // deleted during the exchange
        catch { await tx.RollbackAsync(); throw; }
    }

    /// <summary>The account label from the app's hook; null when the hook says nothing, throws, or answers a label that is empty, long or has a control character.</summary>
    private async Task<string?> LabelAsync(OutsideProvider provider, string accessToken, CancellationToken ct)
    {
        try
        {
            var who = await provider.ReadAccount!(new OutsideAccountRequest(provider.Name, accessToken, http.Client), ct);
            return who?.Label is { } l && l.Trim() is { Length: > 0 and <= 300 } t && !t.Any(char.IsControl) ? t : null;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    /// <summary>
    /// Disconnects: the token is queued for revoking (never one on the hub's client, decision 892: then only this app forgets) and every row of the person for this provider goes, in ONE statement; the queue is worked at once and again by the worker until the provider answers. What an app kept for the account is the app's to remove
    /// (its own tables reference <c>users</c>; <see cref="OutsideStore.ForgetAsync(SqlTx, Guid, string, CancellationToken)"/> does the same inside the app's own transaction). True when there was a connection.
    /// </summary>
    public async Task<bool> DisconnectAsync(Caller caller, OutsideProvider provider, ClientInfo from, CancellationToken ct)
    {
        await clients.LearnHubClientAsync(provider.Name, ct);
        var had = await store.ForgetAsync(caller.UserId, provider.Name, ct);
        if (had) await audit.AddAsync(caller.Name, "outside.disconnect", from.Address, $"provider={provider.Name}", ct);
        await revoker.TryRunDueAsync(caller.UserId, ct);
        return had;
    }
}
