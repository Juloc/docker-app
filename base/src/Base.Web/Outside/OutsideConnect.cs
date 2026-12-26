using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Npgsql;

namespace Base.Web;

/// <summary>Where the connect door sends the person: the provider's authorization address, and the state the flow cookie carries (the same value, which only the browser that began it holds).</summary>
public sealed record OutsideBegun(string AuthorizeUrl, string State);

/// <summary>What a finished connect made: the label of the account (the person's own), and whether it replaced ANOTHER account of the same person at this provider (the old grant is queued to be revoked; the app drops what it kept for the old account).</summary>
public sealed record OutsideConnected(string Label, bool Switched)
{
    /// <summary>The number of the connection that was made or renewed (decision 912).</summary>
    public Guid Account { get; init; }
}

/// <summary>
/// What a start asks for (decision 912); nothing set is the plain start: in an app with one account the way it always was (another account replaces it), in an app that opted in one more account.
/// </summary>
/// <param name="Add">One more account (form field <c>add</c>, value <c>1</c>).</param>
/// <param name="Account">Connect exactly this account of the person again (form field <c>account</c>, <see cref="OutsideAccountView.Id"/>).</param>
/// <param name="ScopeSet">With <paramref name="Account"/>: also ask the larger set of this name (form field <c>more</c>, <see cref="OutsideProvider.ScopeSets"/>).</param>
public sealed record OutsideAsk(bool Add = false, Guid? Account = null, string? ScopeSet = null);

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
    public Task<Result<OutsideBegun>> BeginAsync(Caller caller, OutsideProvider provider, string origin, CancellationToken ct) => BeginAsync(caller, provider, origin, new OutsideAsk(), ct);

    /// <summary>
    /// The same, saying what the start is for (decision 912). Fails with <c>outside.account_gone</c> when the account to connect again is not the person's, with <c>outside.too_many</c> when one more account would pass <see cref="OutsideProvider.MaxAccounts"/>,
    /// and with <c>outside.ask</c> for a start that asks two things or a set the provider does not declare.
    /// </summary>
    public async Task<Result<OutsideBegun>> BeginAsync(Caller caller, OutsideProvider provider, string origin, OutsideAsk ask, CancellationToken ct)
    {
        var notThat = Error.Invalid("outside.ask", "This connect cannot be started.");
        if (ask.Add && ask.Account is not null || ask.ScopeSet is not null && ask.Account is null) return notThat;
        var kind = ask.Account is not null ? OutsideFlowKind.Reconnect : ask.Add || provider.MaxAccounts > 1 ? OutsideFlowKind.Add : null;
        string[] held = [];
        if (ask.Account is { } account)
        {
            var there = await store.ViewAsync(caller.UserId, provider.Name, account, ct);
            if (!there.Connected) return AccountGone;
            held = there.Scopes;
        }
        else if (kind == OutsideFlowKind.Add && (await store.ListAsync(caller.UserId, provider.Name, ct)).Count >= provider.MaxAccounts) return TooMany;          // the save counts again, under a lock
        if (provider.AskedScopes(held, ask.ScopeSet) is not { } scopes) return notThat;
        if (ConnectRules.OriginOf(origin) is not { } own || ConnectRules.IssProblem(own) is not null) return Error.Invalid("outside.insecure", "Connecting an outside account needs this app to be reached over https.");
        var used = await clients.ResolveAsync(provider.Name, ct) ?? await clients.ResolveForPressAsync(provider.Name, ct);          // the own client first, else the one of the linked hub (decision 857)
        if (used is not { Client: var cl } || standIn.Refuses(cl.ClientId)) return Error.Invalid("outside.no_client", "This provider is not set up for this installation.");
        var state = ConnectRules.NewState();
        var verifier = ConnectRules.NewVerifier();
        var redirect = own + provider.CallbackPath;
        var asking = provider with { Scopes = scopes };
        // with the hub's client Google knows one address only, the hub's: the start is registered there, and the exchange later sends the same address (decision 892)
        if (used.Source == OutsideClientSource.Hub)
        {
            if (await clients.RegisterReturnAsync(own, OutsideRules.StateHash(state), ct) is not { } hubs) return Error.Conflict("outside.hub_unreachable", "JulOS cannot be reached, so Google was not opened.");
            redirect = hubs;
        }
        // the flow remembers the client it began with, what it is for and what it asks
        if (!await store.SaveFlowAsync(provider.Name, OutsideRules.StateHash(state), caller.UserId, OutsideRules.SessionHash(caller.SessionId), verifier, redirect, cl.ClientId, kind, ask.Account, asking.ScopeText, ct)) return AccountGone;
        return new OutsideBegun(client.AuthorizeUrl(asking, cl.ClientId, redirect, state, verifier), state);
    }

    private static Error AccountGone => Error.NotFound("outside.account_gone", "This account is not connected any more.");

    private static Error TooMany => Error.Conflict("outside.too_many", "No more accounts of this service can be connected. Disconnect one first.");

    private static Error OtherAccount => Error.Conflict("outside.other_account", "The provider came back with another account than the one to connect again. Nothing was changed.");

    private static Error AlreadyConnected => Error.Conflict("outside.already_connected", "This account is connected already.");

    private static bool SameLabel(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Finishes a connect under the person's own session: takes THEIR flow for THIS session that already holds a code (once), exchanges it (the PKCE verifier and the client secret), asks the app's hook which account it is, checks that the granted scopes are exactly the
    /// ones asked for, and keeps the tokens sealed. A grant that is refused (wrong scope, unknown account) is queued to be revoked and revoked at once, but only when nothing depends on it (and never on the hub's client, which other apps share, decision 892): not the same account that is connected already, not an account another person
    /// holds (a provider revokes by grant, so that would end the other grant too). Another account for the same person queues the old grant.
    /// What the flow was started for decides (decision 912): one more account (<c>outside.already_connected</c> when it is there; one that is <c>needs_reconnect</c> is connected again, or <c>outside.reconnect_needed</c> when the flow asked less than it holds; <c>outside.too_many</c> past the limit), exactly one account again (<c>outside.other_account</c> when another comes back,
    /// <c>outside.account_gone</c> when it went meanwhile), or, in an app with one account, the way of before. The scopes must be the ones this flow asked.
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

        var mine = await store.ListAsync(user, provider.Name, ct);
        var (label, apiOff) = await LabelAsync(provider, t.AccessToken, ct);
        var match = mine.FirstOrDefault(a => SameLabel(a.Label, label));          // an account the person has connected already
        var holder = label is null ? null : await store.HolderOfAsync(provider.Name, label, ct);
        var otherHolds = holder is { } h && h != user;

        async Task EndGrantAsync()
        {
            await store.QueueRevokeAsync(user, provider.Name, t.RefreshToken ?? t.AccessToken, label, cl.ClientId, ct);
            await revoker.TryRunDueAsync(user, ct);
        }

        // revoked at once only when nothing depends on the grant; with an unknown account and an existing connection nothing is revoked (it may be the same account)
        async Task RefuseAsync()
        {
            if (!shared && match is null && !otherHolds && (mine.Count == 0 || label is not null)) await EndGrantAsync();
        }

        // what THIS flow asked for, not what the provider's configuration says (a larger set of one account, decision 912)
        var asked = flow.Scopes?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [.. provider.Scopes];
        if (!OutsideRules.ScopesMatch(t.Scope, asked)) { await RefuseAsync(); return Error.Invalid("outside.scope", "The provider granted other permissions than the ones asked for."); }
        // the account must be known: without it "one account, one person" cannot be checked, so nothing is kept
        // the account could not be told because Google refused an API that is off: said as that (decision 1058), and nothing is kept, exactly as below
        if (label is null) { await RefuseAsync(); return apiOff ? Error.Invalid("outside.api_off", "A Google API is not turned on in the Google project.") : Error.Invalid("outside.account_unknown", "The provider did not say which account this is."); }
        if (otherHolds) return Error.Conflict("outside.account_in_use", "This account is connected by another person.");

        var kind = flow.Kind;
        var target = flow.AccountId;          // the account that is connected again
        if (kind == OutsideFlowKind.Reconnect)
        {
            var wanted = mine.FirstOrDefault(a => a.Id == target);
            if (wanted is null) { await RefuseAsync(); return AccountGone; }
            if (!SameLabel(wanted.Label, label)) { await RefuseAsync(); return OtherAccount; }
        }
        else if (kind == OutsideFlowKind.Add)
        {
            if (match is { State: OutsideState.NeedsReconnect })
            {
                // the person adds the broken one: this is its new connect, when the flow asked all it holds; else nothing changes (it would lose permissions)
                if (match.Scopes.Except(asked, StringComparer.Ordinal).Any()) return Error.Conflict("outside.reconnect_needed", "This account has to be connected again.");
                (kind, target) = (OutsideFlowKind.Reconnect, match.Id);
            }
            else if (match is not null) return AlreadyConnected;          // no second row, and nothing of the one that is there changes
            else if (mine.Count >= provider.MaxAccounts) { await RefuseAsync(); return TooMany; }
        }
        else if (match is { IsDefault: false }) (kind, target) = (OutsideFlowKind.Reconnect, match.Id);          // an app that had opted in and does not any more
        var standard = mine.FirstOrDefault(a => a.IsDefault);
        var switching = kind is null && standard is not null && !SameLabel(standard.Label, label);
        if (t.RefreshToken is null)
        {
            var kept = switching || kind == OutsideFlowKind.Add ? null
                : target is { } again ? await store.GetAsync(user, provider.Name, again, ct) : await store.GetAsync(user, provider.Name, ct);
            if (kept?.RefreshToken is not { Length: > 0 }) return Error.Invalid("outside.no_refresh", "The provider gave no long-lived access; connect again.");
        }

        // the save is a write like any other (AUTH-12): the session and the person are checked AGAIN inside its transaction, because the exchange took a while and the person may have been blocked, deleted or signed out meanwhile
        Result<Guid> saved;
        try { saved = await SaveFramedAsync(caller, provider, from, new Grant(label, t, asked, cl.ClientId, shared, kind, target), ct); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await RefuseAsync();          // nothing was stored (an app's hook threw): the new grant must not stay alive
            throw;
        }
        if (!saved.Ok)
        {
            var failed = saved.Error!;
            if (failed.Code == "outside.no_client") await revoker.TryRunDueAsync(user, ct);          // the save queued the new grant itself
            // the account was disconnected while this finish ran: nothing keeps the grant, though the list read before still names the account
            else if (failed.Code == "outside.account_gone") { if (!shared) await EndGrantAsync(); }
            else if (failed.Code is not ("outside.account_in_use" or "outside.already_connected")) await RefuseAsync();          // a connect that won at the same moment keeps its grant; any other refusal revokes this one
            return failed;
        }
        if (switching) await revoker.TryRunDueAsync(user, ct);
        return new OutsideConnected(label, switching) { Account = saved.Value };
    }

    /// <summary>A grant that passed every check and is to be saved: <paramref name="Kind"/> and <paramref name="Target"/> as of the flow.</summary>
    private sealed record Grant(string Label, OutsideTokenResponse Tokens, IReadOnlyList<string> Scopes, string ClientId, bool Shared, string? Kind, Guid? Target);

    /// <summary>The save of a finished connect in its own write frame: the session still holds (and the person is active), the connection, the revoke queue's cleanup and the history line commit together. The id of the account that was saved, else the fixed error (also when the provider's client was removed meanwhile: nothing is saved and the grant is queued for revoking).</summary>
    private async Task<Result<Guid>> SaveFramedAsync(Caller caller, OutsideProvider provider, ClientInfo from, Grant g, CancellationToken ct)
    {
        var (user, name, t) = (caller.UserId, provider.Name, g.Tokens);
        var until = clock.GetUtcNow().AddSeconds(t.ExpiresIn);
        var scopes = string.Join(' ', g.Scopes);
        await using var tx = await SqlTx.BeginAsync(data.Write, ct);
        try
        {
            if (!await gate.HoldsAsync(tx, caller, ct)) { await tx.RollbackAsync(); return Error.Unauthorized(); }
            await store.LockAsync(tx, user, name, ct);
            var mine = await store.ListAsync(tx, user, name, ct);          // under the lock: what another connect or a disconnect did meanwhile is seen
            Guid id = default;
            bool kept;
            if (g.Kind == OutsideFlowKind.Add)
            {
                var added = await store.AddAsync(tx, user, name, g.Label, t.RefreshToken, t.AccessToken, until, scopes, g.ClientId, g.Shared, provider.MaxAccounts, ct);
                if (added.Result is OutsideAddResult.Already or OutsideAddResult.Full) { await tx.RollbackAsync(); return added.Result == OutsideAddResult.Already ? AlreadyConnected : TooMany; }
                kept = added.Result == OutsideAddResult.Added;
                if (kept) id = added.Id!.Value;
            }
            else if (g.Target is { } again)
            {
                var wanted = mine.FirstOrDefault(a => a.Id == again);
                if (wanted is null || !SameLabel(wanted.Label, g.Label)) { await tx.RollbackAsync(); return wanted is null ? AccountGone : OtherAccount; }
                kept = await store.SaveAsync(tx, user, name, again, g.Label, t.RefreshToken, t.AccessToken, until, scopes, g.ClientId, g.Shared, ct);
                id = again;
            }
            else
            {
                kept = await store.SaveAsync(tx, user, name, g.Label, t.RefreshToken, t.AccessToken, until, scopes, g.ClientId, g.Shared, ct);
                if (kept) id = (await store.ListAsync(tx, user, name, ct)).Single(a => a.IsDefault).Id!.Value;
                // another account took the place of the one that was there: that one ended with this statement
                if (kept && mine.FirstOrDefault(a => a.IsDefault) is { Id: { } ended } && ended != id) await provider.ForgottenAsync(tx, user, ended, ct);
            }
            if (!kept)
            {
                // an administrator removed the client while the exchange ran (decision 581): nothing was saved, and the new grant was queued for revoking by the statement itself, so the queue row is committed
                await tx.CommitAsync(ct);
                return Error.Invalid("outside.no_client", "This provider is not set up for this installation.");
            }
            await audit.AddAsync(tx, caller.Name, "outside.connect", from.Address, $"provider={name}", ct);        // the history names the provider only, never the label or a token
            await tx.CommitAsync(ct);
            return id;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { await tx.RollbackAsync(); return Error.Conflict("outside.account_in_use", "This account is connected by another person."); }       // two connects at the same moment
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { await tx.RollbackAsync(); return Error.Conflict("outside.person_gone", "The person is not there any more."); }              // deleted during the exchange
        catch { await tx.RollbackAsync(); throw; }
    }

    /// <summary>
    /// The account label from the app's hook; null when the hook says nothing, throws, or answers a label that is empty, long or has a control character. <c>ApiOff</c>: a call of the hook was refused for a Google API that is off.
    /// </summary>
    private async Task<(string? Label, bool ApiOff)> LabelAsync(OutsideProvider provider, string accessToken, CancellationToken ct)
    {
        using var watch = GoogleApiWatch.Start();
        string? label = null;
        try
        {
            var who = await provider.ReadAccount!(new OutsideAccountRequest(provider.Name, accessToken, http.Client), ct);
            if (who?.Label is { } l && l.Trim() is { Length: > 0 and <= 300 } t && !t.Any(char.IsControl)) label = t;
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return (label, watch.Refused);
    }

    /// <summary>
    /// Disconnects the person's default account: the token is queued for revoking (never one on the hub's client, decision 892: then only this app forgets) and its rows go, in ONE statement; the queue is worked at once and again by the worker until the provider answers. What an app kept for the account is the app's to remove
    /// for one account is told in the same transaction (<see cref="OutsideProvider.OnDisconnect"/>); an app may also do it itself (<see cref="OutsideStore.ForgetAsync(SqlTx, Guid, string, CancellationToken)"/> inside its own transaction, the hook not called). True when there was a connection.
    /// </summary>
    public Task<bool> DisconnectAsync(Caller caller, OutsideProvider provider, ClientInfo from, CancellationToken ct) => DisconnectOneAsync(caller, provider, null, from, ct);

    /// <summary>The same for the account with this id (decision 912); false, and nothing changed, when the person has no such account.</summary>
    public Task<bool> DisconnectAsync(Caller caller, OutsideProvider provider, Guid accountId, ClientInfo from, CancellationToken ct) => DisconnectOneAsync(caller, provider, accountId, from, ct);

    private async Task<bool> DisconnectOneAsync(Caller caller, OutsideProvider provider, Guid? accountId, ClientInfo from, CancellationToken ct)
    {
        await clients.LearnHubClientAsync(provider.Name, ct);
        bool had;
        await using (var tx = await SqlTx.BeginAsync(data.Write, ct))
        {
            var ended = await store.ForgetAccountAsync(tx, caller.UserId, provider.Name, accountId, ct);
            if (ended is { } id) await provider.ForgottenAsync(tx, caller.UserId, id, ct);
            await tx.CommitAsync(ct);
            had = ended is not null;
        }
        if (had) await audit.AddAsync(caller.Name, "outside.disconnect", from.Address, $"provider={provider.Name}", ct);
        await revoker.TryRunDueAsync(caller.UserId, ct);
        return had;
    }
}
