using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;

namespace Base.Web;

/// <summary>What the person typed to start a connect: the granter's address, what kind of granter it is (<see cref="ConnectionKind"/>, the person's choice, never guessed from an answer), the rights asked and this app's own address as the browser reached it.</summary>
public sealed record ConnectStartInput(string Granter, string Kind, string[] Scopes, string Origin);

/// <summary>Where the person goes on to: the consent page of the granter, with everything the protocol needs in its address.</summary>
public sealed record ConnectStarted(string Url);

/// <summary>What came back to <c>/connect/back</c>: each field as the address carried it (null: not given or given twice), and this app's address as the browser reached it.</summary>
public sealed record ConnectBackInput(string? Code, string? State, string? Iss, string? Error, string Origin);

/// <summary>What a connect made, for the page that says so.</summary>
public sealed record ConnectDone(string Name, string Kind, string[] Scopes, bool SignIn, bool Ai, string? AiHost = null, IReadOnlyList<ConnectMissing>? Missing = null);

/// <summary>What the page of the asking half shows: the connections of this app.</summary>
public sealed record AskView(IReadOnlyList<ConnectionRow> Connections);

internal static class AskRules
{
    /// <summary>The rights the hub (JulOS) knows and a person may ask for from this app.</summary>
    public static readonly string[] HubScopes = ["ai", "signin", ConnectScope.NotifyKey, ReportScope];

    /// <summary>The right to send the app's error reports to the hub (decision 784): asked for with the connect of every app whose <see cref="BaseAppOptions.ErrorReports"/> is on, with no tick.</summary>
    public const string ReportScope = "report";

    public const int MaxScopes = 10;

    /// <summary>
    /// The rights a person may ask the hub for in this app (decision 416): the built-in ones and the app's declared <see cref="BaseAppOptions.HubScopes"/>. <c>notify</c> (the right to SEND messages) and <c>report</c> only for an app that sends them:
    /// a connection may still hold one of them from its install, but nothing in such an app uses it.
    /// </summary>
    public static IEnumerable<string> HubAllowed(BaseAppOptions options) =>
        HubScopes.Where(s => (s != ReportScope || options.ErrorReports) && (s != ConnectScope.NotifyKey || options.SendsHubMessages)).Concat(ExtraScopes(options));

    /// <summary>
    /// The rights to ask the hub for so that a connection that holds <paramref name="held"/> gets <paramref name="more"/> as well (decision 1054): what it holds and this app may still ask for, plus the new one. <c>notify</c> stays out without the
    /// sign-in (the hub writes only to people who sign in through it, so <see cref="BeginConnectAsk"/> takes the two only together); <c>report</c> is added by the start itself. A right that is left out here is not taken away (<see cref="Merge"/>).
    /// </summary>
    public static string[] AskMore(BaseAppOptions options, IEnumerable<string> held, string more)
    {
        var allowed = HubAllowed(options).Where(s => s != ReportScope).ToHashSet(StringComparer.Ordinal);
        string[] scopes = [.. held.Append(more).Where(allowed.Contains).Distinct(StringComparer.Ordinal)];
        return scopes.Contains("signin", StringComparer.Ordinal) ? scopes : [.. scopes.Where(s => s != ConnectScope.NotifyKey)];
    }

    /// <summary>
    /// The extra rights of the hub this app asks for: the declared <see cref="BaseAppOptions.HubScopes"/> and <c>google</c> (when not declared already) for an app that names the google outside provider (decision 857: the app then asks for the one Google client of its hub).
    /// A strong right: the hub's owner grants it at the hub; an app without that provider never asks for it.
    /// </summary>
    public static IEnumerable<string> ExtraScopes(BaseAppOptions options) =>
        options.Outside?.Providers.Any(p => p.Name == OutsideProviders.GoogleName) == true && !options.HubScopes.Contains(OutsideHubClient.Scope, StringComparer.Ordinal) ? [.. options.HubScopes, OutsideHubClient.Scope] : options.HubScopes;

    /// <summary>The declared extra rights of the hub: each a scope name, none of the built-in ones, no duplicate, all together at most <see cref="MaxScopes"/>. A wrong list stops the start.</summary>
    public static void CheckHubScopes(BaseAppOptions options)
    {
        var seen = new HashSet<string>(HubScopes, StringComparer.Ordinal);
        foreach (var scope in options.HubScopes)
        {
            if (!ConnectRules.ScopeNameOk(scope)) throw new InvalidOperationException($"BaseAppOptions.HubScopes: '{scope}' is not a scope name (letters, digits, dot, dash, underscore).");
            if (!seen.Add(scope)) throw new InvalidOperationException($"BaseAppOptions.HubScopes: '{scope}' is a built-in right of the hub or is listed twice.");
        }
        if (seen.Count + ExtraScopes(options).Count(s => !options.HubScopes.Contains(s)) > MaxScopes) throw new InvalidOperationException($"BaseAppOptions.HubScopes: the hub's rights together may be at most {MaxScopes}.");
    }

    /// <summary>The rights asked of another app: a plain list of names (comma, semicolon or space between), each a scope name (<see cref="ConnectRules.ScopeNameOk"/>), at most ten.</summary>
    public static string[] Split(string? text) =>
        [.. (text ?? "").Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Whether connecting to <paramref name="granter"/> (an origin) would replace ANOTHER hub: the stored hub connection is of another origin, or the hub's address in the settings (pasted by hand, or left by an older connect) is another one. One hub at a time:
    /// the person unlinks the old one first, so its key is taken back there and nothing of it (the sign-in client, the AI connection) is left pointing at it.
    /// </summary>
    public static bool OtherHub(ConnectionRow? previous, HubConnection current, string granter) =>
        (previous is not null && previous.Origin != granter) || (current.Url is not null && ConnectRules.OriginOf(current.Url) != granter);

    /// <summary>Whether this app holds the key of the hub that its connection <paramref name="row"/> stored: the row names the hub's origin and the SHA-256 of the key, and the hub settings still hold exactly that key for that address (not one typed by hand since).</summary>
    public static bool HoldsHubKey(ConnectionRow? row, HubConnection hub, string granter) =>
        row is { KeyHash: not null } && row.Origin == granter && hub.Url == row.BaseUrl && hub.Key is not null && ConnectRules.Hash(hub.Key) == row.KeyHash;

    /// <summary>Whether this app holds the right <paramref name="scope"/> at the hub: the connection <paramref name="row"/> carries it and the hub's key in the settings is the very one this connect stored (<see cref="HoldsHubKey"/>).</summary>
    public static bool HoldsHubScope(ConnectionRow? row, HubConnection hub, string scope) =>
        row is not null && hub.Complete && row.Scopes.Contains(scope, StringComparer.Ordinal) && HoldsHubKey(row, hub, row.Origin);

    /// <summary>Whether this app holds the AI's own key that its connection <paramref name="row"/> stored (address and SHA-256 of the key), still as the connect made it.</summary>
    public static bool HoldsAiKey(ConnectionRow? row, HubConnection own) =>
        row is { AiBase: not null, AiKeyHash: not null } && own.Url == row.AiBase && own.Key is not null && ConnectRules.Hash(own.Key) == row.AiKeyHash;

    /// <summary>
    /// The rights a connection holds after a connect (decision 369): what it held before and the answer's rights that were asked now. When the granter KEPT the key, nothing it held is removed (only unlinking removes a right). When a NEW key was made, a right that
    /// the granter no longer lists stays gone (a key that was taken back and renewed holds only what the new grant says). Order: what was held first, then what is new.
    /// </summary>
    public static string[] Merge(string[] held, string[] answered, string[] askedAndGranted, bool keyKept) =>
        [.. (keyKept ? held : held.Intersect(answered, StringComparer.Ordinal)).Concat(askedAndGranted).Distinct(StringComparer.Ordinal)];

    /// <summary>The host of an address, for a name to show (the granter gives none).</summary>
    public static string NameOf(string origin) => Uri.TryCreate(origin, UriKind.Absolute, out var u) ? u.Authority : origin;
}

/// <summary>The connections this app has made, never with a key. One read.</summary>
[NoTool("part of the connect flow of the settings page")]
public sealed class ReadConnectAsk : Service<None, AskView>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings, Area.Admin);

    protected override async ValueTask<Result<AskView>> Run(Call<None> c) =>
        new AskView(await c.Sql.QueryAsync(AppConnectionStore.ListSql, AppConnectionStore.Read, c.Ct));
}

/// <summary>
/// Starts a connect (CONTRACT-03, the asking half): makes the state and the code verifier (256 random bits each), keeps them on the server (the state as a hash, the verifier sealed) bound to this session and this person for ten minutes and
/// once, and answers the address of the granter's consent page to go on to. A critical step (AUTH-15): it points the app's key, and for the hub its sign-in, at another server, so it runs only after the press of a "Really?", which serves this one call (decision 762; whoever sits at an open device can start one). The granter's address is checked like the hub's (https, http only for this machine); this app's own address must be https or this machine as well, since the granter sends its code back there.
/// </summary>
[NoTool("part of the connect flow, guarded by a step-up")]
public sealed class BeginConnectAsk(AppConnectionStore store, AppInfo info, AppRoles roles, AuditStore audit, HubKeyStore hubKeys, BaseAppOptions options) : Service<ConnectStartInput, ConnectStarted>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.Settings, Area.Admin) { StepUp = "connect.ask" };

    private const string ReportScopeName = AskRules.ReportScope;

    /// <summary>The path the granter sends the person back to: fixed for the app, so a granter that remembers a return address (CONTRACT-03) never sees it change.</summary>
    public const string ReturnPath = ConnectRules.OwnReturnPath;

    protected override Error? Validate(ConnectStartInput input)
    {
        if (!ConnectionKind.Known(input.Kind)) return Error.Invalid("linkto.kind", "Choose the hub or another app.");
        // the address the person goes on to must be one the page that moves on takes (https, or http to this machine by its name or address): a name that only ends in .localhost is not
        if (HubUrl.Normalize(input.Granter) is not { } granter || ConnectRules.UriProblem(granter) is not null) return ConnectionRules.Wrong("granter", "linkto.url", "The address must be https (http only for this machine), without path.");
        if (input.Kind == ConnectionKind.Hub)
        {
            // only an app that sends messages (decision 404) asks for the right to send them
            if (!options.SendsHubMessages && input.Scopes.Contains(ConnectScope.NotifyKey, StringComparer.Ordinal)) return ConnectionRules.Wrong("want_notify", "linkto.want", "Ask for at least one right: AI or sign-in.");
            // the hub's rights are the built-in ones and the app's declared HubScopes (decision 416): ONE connection to the hub carries them all
            var allowed = AskRules.HubAllowed(options).ToArray();
            if (!input.Scopes.Any(s => s != ReportScopeName) || !input.Scopes.All(s => allowed.Contains(s, StringComparer.Ordinal))) return ConnectionRules.Wrong("want_signin", "linkto.want", "Ask for at least one right: AI or sign-in.");
            // the hub writes only to people who sign in through it, so the two are asked for together
            if (input.Scopes.Contains(ConnectScope.NotifyKey, StringComparer.Ordinal) && !input.Scopes.Contains("signin", StringComparer.Ordinal))
                return ConnectionRules.Wrong("want_notify", "linkto.notify_needs_signin", "Messages go to people who sign in through the centre: ask for the sign-in as well.");
        }
        else if (input.Scopes.Length is 0 or > AskRules.MaxScopes || !input.Scopes.All(ConnectRules.ScopeNameOk)) return ConnectionRules.Wrong("scopes", "linkto.scopes", "Name one to ten rights: letters, digits, dot, dash, underscore.");
        if (ConnectRules.IssProblem(ConnectRules.OriginOf(input.Origin)) is not null) return Error.Invalid("connect.insecure", "Connect needs this app to be reached over https.");
        return null;
    }

    protected override async ValueTask<Result<ConnectStarted>> Run(Call<ConnectStartInput> c)
    {
        var own = ConnectRules.OriginOf(c.In.Origin)!;
        var granter = ConnectRules.OriginOf(HubUrl.Normalize(c.In.Granter))!;
        if (granter == own) return ConnectionRules.Wrong("granter", "linkto.self", "That is this app itself.");
        // one row per origin, never of two kinds (decision 416): an address that is connected as the hub is asked there, one that is connected as another app is unlinked first
        if (await store.FindRowByOriginAsync(granter, c.Ct) is { } known && known.Kind != c.In.Kind)
            return known.Kind == ConnectionKind.Hub
                ? ConnectionRules.Wrong("granter", "linkto.is_hub", "This address is connected as the hub. Ask for the rights there.")
                : ConnectionRules.Wrong("granter", "linkto.is_app", "This address is connected as another app. Unlink it first, then connect as the hub.");
        if (c.In.Kind == ConnectionKind.Hub && AskRules.OtherHub(await store.FindHubAsync(c.Ct), await hubKeys.GetAsync(c.Ct), granter))
            return ConnectionRules.Wrong("granter", "linkto.other_hub", "This app is connected to another hub. Unlink it first.");
        var ret = ConnectRules.Canonical(own + ReturnPath);
        if (ret is null || ConnectRules.UriProblem(ret) is not null) return Error.Invalid("connect.insecure", "Connect needs this app to be reached over https.");

        var state = ConnectRules.NewState();
        var verifier = ConnectRules.NewVerifier();
        // the right to report errors (decision 784) goes with every connect to the hub of an app that reports: no tick, the app's own switch BaseAppOptions.ErrorReports decides
        string[] scopes = c.In.Kind == ConnectionKind.Hub && options.ErrorReports ? [.. c.In.Scopes.Append(ReportScopeName).Distinct(StringComparer.Ordinal)] : c.In.Scopes;
        await store.AddAskAsync(c.Tx, c.UserId, c.Caller.SessionId, ConnectRules.Hash(state), verifier, granter, c.In.Kind, scopes, ret, c.Ct);

        var fields = new List<(string, string?)>
        {
            ("app", ConnectRules.NameProblem(info.Name) is null ? info.Name.Trim() : null), ("return", ret), ("want", string.Join(",", scopes)), ("state", state),
            ("code_challenge", ConnectRules.S256(verifier)), ("code_challenge_method", "S256"),
            ("client_id", ConnectRules.ClientIdOk(info.Id) ? info.Id : null),          // the id this app has at the hub: the granter keeps it, and the hub's statements for tool calls name it (azp)
        };
        // the extras of the hub (JulOS): the addresses its sign-in needs, the same this app's sign-in through the hub uses, and the roles of this app; only when the sign-in is asked for
        if (c.In.Kind == ConnectionKind.Hub && c.In.Scopes.Contains("signin", StringComparer.Ordinal))
        {
            fields.Add(("signin_redirect", own + HubPaths.Callback));
            fields.Add(("signin_post_logout", own + HubPaths.SignedOut));
            fields.Add(("signin_backchannel_logout", own + HubPaths.BackChannelLogout));
            fields.Add(("signin_roles", string.Join(",", roles.All.Select(r => r.Key))));
        }
        await audit.AddAsync(c.Tx, c.Caller.Name, "connect.link.start", c.Client.Address, $"{c.In.Kind} {granter} want={string.Join(",", scopes)}", c.Ct);
        return new ConnectStarted(ConnectRules.WithQuery(granter + "/connect", [.. fields]));
    }
}

/// <summary>
/// The way back of a connect (<c>GET /connect/back</c>, CONTRACT-03): takes the ask of the state (this session, this person, ten minutes, once; the row is gone after it, whatever follows), compares <c>iss</c> with the exact origin the person was sent to
/// (RFC 9207: a code is never given to another granter), then exchanges the code server to server and stores what came back. The answer is bound to the granter the person typed: its <c>base</c> and the sign-in client's issuer must be exactly that origin, so
/// the key, the sign-in and every server call of the hub go where the person saw. Only what was ASKED and GRANTED (the answer's scopes cut to what was asked) is stored: for the hub the key and its address (<c>hub.api_url</c>, <c>hub.app_key</c>), the sign-in
/// client and the AI's own connection (<c>ai.*</c>; its address may be another origin, the system app <c>ai</c> has its own, so it passes the same address guard, is named in the history and shown to the person); for another app a connection with its key
/// sealed (<see cref="AppConnections"/>). One hub at a time: a connect to another hub than the stored one is refused. What is stored is written in ONE transaction (the row, the hub's key, the sign-in client, the AI's connection) and not under the request's cancellation, so a key that was made replaces every copy of the old one at once and a browser that goes
/// away leaves nothing half done. A granter that KEPT the key (<c>keyKept: true</c>, a reconnect that only added rights, decision 369) points at the key this app already holds: its rights are merged, nothing else changes; when this app holds no such key the
/// answer is the fixed code <c>key_missing</c> and nothing is stored (the next start then asks for a new key). Every step is a line in the history, never the state, a code, a verifier or a key. Execute: it calls another server and the stores own their statements (a comment for the budget, PERF-02).
/// </summary>
[NoTool("part of the connect flow: it stores a key it just received")]
public sealed class FinishConnectAsk(DataSources data, AppConnectionStore store, ConnectClient client, HubKeyStore hubKeys, HubSettingsStore hubSettings, HubDirectory directory, AuditStore audit, OutsideHubClient outsideHub) : Service<ConnectBackInput, ConnectDone>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    private static Error Fail(string outcome, string message) => new(ErrorKind.Conflict, ConnectOutcome.Prefix + outcome, message);

    private async Task<string?> HeldKeyAsync(PendingAsk ask, CancellationToken ct)
    {
        if (ask.Kind == ConnectionKind.App) return await store.HeldAppKeyAsync(ask.Granter, ct);
        var row = await store.FindHubAsync(ct);
        var current = await hubKeys.GetAsync(ct);
        if (!AskRules.HoldsHubKey(row, current, ask.Granter)) return null;
        return ask.Want.Contains("ai", StringComparer.Ordinal) && !AskRules.HoldsAiKey(row, hubKeys.OwnFrom(await hubKeys.GetInstanceRowsAsync(ct))) ? null : current.Key;
    }

    protected override async ValueTask<Result<ConnectDone>> Run(Call<ConnectBackInput> c)
    {
        var who = c.Caller.Name;
        var ip = c.Client.Address;
        var @in = c.In;
        var ask = ConnectRules.StateShape(@in.State) ? await store.TakeAskAsync(ConnectRules.Hash(@in.State!), c.Caller.SessionId, c.UserId, c.Ct) : null;
        if (ask is null)
        {
            await audit.AddAsync(who, "connect.link.failed", ip, "no open ask (ran out, used or not yours)", c.Ct);
            return Fail(ConnectOutcome.Expired, "This link has expired. Please connect again.");
        }
        async ValueTask<Result<ConnectDone>> Failed(string outcome, string message, string why)
        {
            await audit.AddAsync(who, "connect.link.failed", ip, $"{ask.Granter} {why}", CancellationToken.None);
            return Fail(outcome, message);
        }
        // RFC 9207: the issuer must be the exact origin this person was sent to, so a code is never sent to the wrong granter
        if (!string.Equals(@in.Iss, ask.Granter, StringComparison.Ordinal)) return await Failed(ConnectOutcome.Mixup, "The answer did not come from the app you asked.", "issuer differs");
        // the answer must arrive where the ask began (the origin of the return address): another address of this app has not got the session of the start
        if (ConnectRules.OriginOf(@in.Origin) != ConnectRules.OriginOf(ask.ReturnUri)) return await Failed(ConnectOutcome.Origin, "The answer came to another address of this app.", "back at another address");
        if (@in.Error is not null)
        {
            await audit.AddAsync(who, "connect.link.back", ip, $"{ask.Granter} {(@in.Error == "access_denied" ? "denied" : "error")}", c.Ct);
            return Fail(@in.Error == "access_denied" ? ConnectOutcome.Denied : ConnectOutcome.GranterError, "The other app did not connect.");
        }
        if (!ConnectRules.TokenShape(@in.Code)) return await Failed(ConnectOutcome.Invalid, "The answer has no code.", "no code");
        await audit.AddAsync(who, "connect.link.back", ip, $"{ask.Granter} code", c.Ct);

        // the key this app holds for this granter, if it holds one it could use, goes with the marker keyKeep=1 as Bearer so the granter may KEEP it (decision 369); with none, the granter makes a fresh key. The hub's AI key counts too: when the
        // AI is asked for and the AI's own key is not held, a kept key could not be completed here, so none is offered
        var held = await HeldKeyAsync(ask, c.Ct);
        var exchanged = await client.ExchangeAsync(ask.Granter, @in.Code!, ask.Verifier, ask.ReturnUri, c.Ct, held);
        if (!exchanged.Ok) return await Failed(ConnectOutcome.Of(exchanged.Error!), exchanged.Error!.Message, $"exchange {ConnectOutcome.Of(exchanged.Error)}");
        var answer = exchanged.Value;
        // the answer is bound to the granter the person typed: where the key and the sign-in go is where the person saw, not where the granter says
        if (ConnectRules.OriginOf(answer.Base) != ask.Granter) return await Failed(ConnectOutcome.BadAnswer, "The answer of the other app is not valid.", "base is not the granter");
        // what is kept is what was asked AND granted: the granter may list more or less, and neither widens what this app uses
        var granted = answer.Scopes.Intersect(ask.Want, StringComparer.Ordinal).ToArray();
        if (granted.Length == 0) return await Failed(ConnectOutcome.BadAnswer, "The answer of the other app is not valid.", "none of the asked rights granted");
        // what was asked for and the granter could not give now (decision 1057): told to the person, never more than what was asked and is not granted
        var missing = answer.Missing?.Where(m => ask.Want.Contains(m.Scope, StringComparer.Ordinal) && !granted.Contains(m.Scope, StringComparer.Ordinal)).ToList();
        var hub = ask.Kind == ConnectionKind.Hub;
        var signin = hub && granted.Contains("signin", StringComparer.Ordinal) ? answer.SignIn : null;
        var askedAi = hub && granted.Contains("ai", StringComparer.Ordinal);
        var ai = askedAi ? answer.Ai : null;
        if (signin is not null && ConnectRules.OriginOf(signin.Issuer) != ask.Granter) return await Failed(ConnectOutcome.BadAnswer, "The answer of the other app is not valid.", "sign-in issuer is not the granter");
        if (ai is not null && ConnectRules.UriProblem(ai.Base) is not null) return await Failed(ConnectOutcome.BadAnswer, "The answer of the other app is not valid.", "AI address not allowed");

        // from here the key exists at the granter (or was kept there) and was shown to nobody else: what is stored is not cut short by a browser that goes away. Everything this answer changes (the row of the connection, the hub's key, the sign-in client
        // and the AI's connection) is written in ONE transaction, so a key that was made replaces every copy of the old one at once and nothing stale is left (decision 369); a failure leaves what was there before.
        var done = CancellationToken.None;
        var name = AskRules.NameOf(answer.Base);
        await using var tx = await SqlTx.BeginAsync(data.Write, done);
        ConnectDone result;
        try
        {
            var hubRow = (await tx.QueryAsync(AppConnectionStore.HubSql, AppConnectionStore.Read, done)).FirstOrDefault();
            var sameRow = (await tx.QueryAsync(AppConnectionStore.ByOriginSql, AppConnectionStore.Read, done, ask.Granter)).FirstOrDefault();
            var rows = (await tx.QueryAsync(Base.Web.Settings.SettingsStore.InstanceSql, r => (Key: r.GetString(0), Json: r.GetString(1)), done)).ToDictionary(r => r.Key, r => r.Json);
            var current = hubKeys.From(rows);
            var own = hubKeys.OwnFrom(rows);
            var cfg = hubSettings.From(rows);
            if (sameRow is not null && sameRow.Kind != ask.Kind) { await tx.RollbackAsync(); return await Failed(ConnectOutcome.OtherKind, "This address is connected in another way. Unlink it first.", "another kind of connection is stored"); }
            if (hub && AskRules.OtherHub(hubRow, current, ask.Granter)) { await tx.RollbackAsync(); return await Failed(ConnectOutcome.OtherHub, "This app is connected to another hub. Unlink it first.", "another hub is connected"); }

            // a granter that KEPT its key (keyKept) points at the key this app already holds: if there is none (or not the one a connect made), nothing is changed and the person is told to connect again, which then asks for a new key
            var previous = sameRow is not null && sameRow.Kind == ask.Kind ? sameRow : null;
            var holds = !answer.KeyKept || (hub ? AskRules.HoldsHubKey(previous, current, ask.Granter) : await store.HoldsAppKeyAsync(tx, ask.Granter, done));
            if (holds && ai is { KeyKept: true } && !AskRules.HoldsAiKey(previous, own)) holds = false;
            if (!holds)
            {
                await tx.RollbackAsync();
                return await Failed(ConnectOutcome.KeyMissing, "This app holds no key for the other app any more. Connect again: a new key is made.", "key kept by the granter but not held here");
            }

            var scopes = AskRules.Merge(previous?.Scopes ?? [], answer.Scopes, granted, answer.KeyKept);
            string? issuer = null, clientId = null, aiBase = null, aiKeyHash = null, keyHash = null;
            if (hub)
            {
                keyHash = answer.KeyKept ? previous!.KeyHash : ConnectRules.Hash(answer.Key!);
                if (signin is not null) { issuer = signin.Issuer; clientId = signin.ClientId; }
                else if (previous?.SigninIssuer is not null && cfg.Url == previous.SigninIssuer && cfg.ClientId == previous.SigninClientId)
                { issuer = previous.SigninIssuer; clientId = previous.SigninClientId; }          // connecting the same hub again keeps what an earlier connect made and is still there
                if (ai is not null) { aiBase = ai.KeyKept ? previous!.AiBase : ai.Base; aiKeyHash = ai.KeyKept ? previous!.AiKeyHash : ConnectRules.Hash(ai.Key!); }
                else if ((!askedAi || answer.KeyKept) && previous?.AiBase is not null) { aiBase = previous.AiBase; aiKeyHash = previous.AiKeyHash; }      // a connect for other rights, or a kept key without an AI object, leaves the AI connection an earlier one made as it is
            }
            // a row of the other kind that appeared since (a race) is never overwritten: nothing is written, nothing is stored
            if (!await ConnectWriter.WriteAsync(store, hubKeys, hubSettings, tx, new ConnectWrite(ask.Granter, ask.Kind, name, answer, scopes, issuer, clientId, aiBase, keyHash, aiKeyHash, signin, ai, askedAi, previous, current, own, cfg, c.UserId), done))
            { await tx.RollbackAsync(); return await Failed(ConnectOutcome.OtherKind, "This address is connected in another way. Unlink it first.", "another kind of connection is stored"); }
            var aiHost = ai is null ? null : AskRules.NameOf(ai.Base);
            await audit.AddAsync(tx, who, "connect.link.done", ip, $"{ask.Kind} {ask.Granter} scopes={string.Join(",", scopes)}{(signin is null ? "" : " signin")}{(aiHost is null ? "" : " ai=" + aiHost)}{(answer.KeyKept ? " key kept" : " new key")}{(missing is { Count: > 0 } ? " missing=" + string.Join(",", missing.Select(m => m.Scope + ":" + m.Code)) : "")}", done);
            await tx.CommitAsync(done);
            result = new ConnectDone(name, ask.Kind, scopes, signin is not null, ai is not null, aiHost, missing is { Count: > 0 } ? missing : null);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await tx.RollbackAsync();
            await audit.AddAsync(who, "connect.link.failed", ip, $"{ask.Granter} storing failed; nothing was stored", done);
            throw;
        }
        outsideHub.AskAgain();          // a new right or a new key: the Google client of the hub is asked for at once (decision 1054)
        // the sign-in button reads the hub's settings from memory: tell it, after the commit
        if (signin is not null) { await hubSettings.RefreshAsync(done); directory.Forget(); }
        return result;
    }
}

/// <summary>
/// Forgets a connection here in ONE transaction (AUTH-15): the check that the session still holds, the settings it made, the row and the history entry commit together or not at all. The hub's key and address, the sign-in
/// client and the AI connection are removed only while each is still what this connect stored (the key by its SHA-256, the sign-in client by its issuer and id, the AI connection by its address and the SHA-256 of its key), so something the administrator set by
/// hand since is never taken for it. The settings are read and deleted through the same transaction.
/// </summary>
public sealed class ConnectionForgetter(DataSources data, ISessionGate gate, HubKeyStore hubKeys, HubSettingsStore hubSettings, HubDirectory directory, AuditStore audit, TimeProvider clock)
{
    public const string Purpose = "connect.unlink";

    public async Task<Result<string>> CompleteAsync(Caller caller, string address, Guid id, string remote, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(data.Write, ct);
        try
        {
            if (!await gate.HoldsAsync(tx, caller, ct)) { await tx.RollbackAsync(); return Error.Unauthorized(); }
            if ((await tx.QueryAsync(AppConnectionStore.ByIdSql, AppConnectionStore.Read, ct, id)).FirstOrDefault() is not { } row) { await tx.RollbackAsync(); return Error.NotFound("connect.unknown", "This connection is not there (anymore)."); }
            var removed = new List<string>();
            if (row.Kind == ConnectionKind.Hub)
            {
                var rows = (await tx.QueryAsync(Base.Web.Settings.SettingsStore.InstanceSql, r => (Key: r.GetString(0), Json: r.GetString(1)), ct)).ToDictionary(r => r.Key, r => r.Json);
                var hub = hubKeys.From(rows);
                if (row.KeyHash is not null && hub.Url == row.BaseUrl && hub.Key is not null && ConnectRules.Hash(hub.Key) == row.KeyHash)
                { await DeleteAsync(tx, ct, HubKeyStore.UrlKey, HubKeyStore.InnerUrlKey, HubKeyStore.KeyKey, HubKeyStore.HubAiKey); removed.Add("key"); }
                var cfg = hubSettings.From(rows);
                if (row.SigninIssuer is not null && cfg.Url == row.SigninIssuer && cfg.ClientId is not null && cfg.ClientId == row.SigninClientId)
                { await DeleteAsync(tx, ct, HubSettingsStore.UrlKey, HubSettingsStore.ClientKey, HubSettingsStore.SecretKey, HubSettingsStore.EnabledKey, HubSettingsStore.NameKey); removed.Add("signin"); }
                var own = hubKeys.OwnFrom(rows);
                if (row.AiBase is not null && own.Url == row.AiBase && own.Key is not null && ConnectRules.Hash(own.Key) == row.AiKeyHash)
                { await DeleteAsync(tx, ct, HubKeyStore.AiUrlKey, HubKeyStore.AiInnerUrlKey, HubKeyStore.AiKeyKey); removed.Add("ai"); }
            }
            // what still waits to be sent to this hub would go to the next one (another hub knows other people): it is dropped with the connection (decision 404)
            if (row.Kind == ConnectionKind.Hub) await tx.ExecAsync(HubMessageStore.UnlinkSql, ct, clock.GetUtcNow());
            await tx.ExecAsync("delete from app_connections where id = $1", ct, row.Id);
            await audit.AddAsync(tx, caller.Name, "connect.link.unlink", address, $"{row.Kind} {row.Origin} remote={remote}{(removed.Count == 0 ? "" : " forgot=" + string.Join(",", removed))}", ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
        // the sign-in button reads the hub's settings from memory: tell it, after the commit
        await hubSettings.RefreshAsync(CancellationToken.None);
        directory.Forget();
        return remote;
    }

    private static async Task DeleteAsync(SqlTx tx, CancellationToken ct, params string[] keys)
    {
        foreach (var key in keys) await tx.ExecAsync("delete from instance_settings where key = $1", ct, key);
    }
}

/// <summary>
/// Unlinks from the granter: <c>DELETE {base}/api/connect/me</c> with the key as Bearer, so the granter takes the key back (and, at the hub, the sign-in client); only when that worked (or the granter no longer knows the key) is the connection forgotten here,
/// by <see cref="ConnectionForgetter"/>, in one transaction. A granter that cannot be told leaves everything as it was, the press included, so the person can try again or forget on purpose (<see cref="ForgetConnection"/>). The hub's
/// key is sent only while it is still the one this connect stored (an address or a key set by hand since is not this connect's to revoke). A critical step (AUTH-15): the press of its question serves this one call. Execute: it calls another server.
/// </summary>
[NoTool("part of the connect flow, guarded by a step-up")]
public sealed class UnlinkConnection(AppConnectionStore store, ConnectClient client, HubKeyStore hubKeys, ConnectionForgetter forgetter, AuditStore audit) : Service<Guid, string>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = ConnectionForgetter.Purpose };

    protected override async ValueTask<Result<string>> Run(Call<Guid> c)
    {
        if (await store.FindAsync(c.In, c.Ct) is not { } row) return Error.NotFound("connect.unknown", "This connection is not there (anymore).");
        string? key = row.Kind == ConnectionKind.App ? await store.KeyOfAsync(row.Id, c.Ct) : await HubKeyOf(row, c.Ct);
        var remote = "none";
        if (key is not null)
        {
            var told = await client.UnlinkAsync(row.BaseUrl, key, c.Ct);
            if (!told.Ok)
            {
                await audit.AddAsync(c.Caller.Name, "connect.link.failed", c.Client.Address, $"{row.Origin} unlink {ConnectOutcome.Of(told.Error!)}", c.Ct);
                return told.Error!;
            }
            remote = told.Value ? "revoked" : "gone";
        }
        return await forgetter.CompleteAsync(c.Caller, c.Client.Address, row.Id, remote, CancellationToken.None);
    }

    private async Task<string?> HubKeyOf(ConnectionRow row, CancellationToken ct)
    {
        var hub = await hubKeys.GetAsync(ct);
        return hub.Url == row.BaseUrl && hub.Key is not null && row.KeyHash is not null && ConnectRules.Hash(hub.Key) == row.KeyHash ? hub.Key : null;
    }
}

/// <summary>
/// Forgets the connection here WITHOUT telling the granter (it could not be reached, or the person wants it so): the same one transaction as <see cref="UnlinkConnection"/> ends with. The history says <c>remote=skipped</c>.
/// A dangerous step (AUTH-15). Execute: the transaction is the forgetter's own.
/// </summary>
[NoTool("part of the connect flow, guarded by a step-up")]
public sealed class ForgetConnection(ConnectionForgetter forgetter) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = ConnectionForgetter.Purpose };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var done = await forgetter.CompleteAsync(c.Caller, c.Client.Address, c.In, "skipped", CancellationToken.None);
        return done.Ok ? new None() : done.Error!;
    }
}
