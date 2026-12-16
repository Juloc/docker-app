using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>What using a statement's <c>jti</c> came to (<see cref="StatementReplays.TryUse"/>).</summary>
internal enum ReplayOutcome { Fresh, Replayed, Full }

/// <summary>
/// The <c>jti</c> of every statement this app accepted, kept in memory until the statement can no longer pass (its <c>exp</c> plus the skew), then dropped: a statement is used once (SEC-07, TOOL-03). Bounded (<see cref="MaxEntries"/>): when the bound is reached even after
/// the ones past their end are dropped, a new statement is refused (<see cref="ReplayOutcome.Full"/>) rather than any being forgotten, so a flood can only make the door say "busy", never let a statement run twice. Only statements the hub signed and a connected app's key brought get this
/// far, so the bound is a guard against a mistake, not an attacker's lever. The memory is the process's: after a restart a statement that is still within its life could be shown again, but only by whoever also holds the connected app's key (and has seen the statement),
/// and for one minute (for a write the database also keeps the use, inside the write's transaction: <see cref="UsedStatementStore"/>, decision 352, so only a read can be shown again); a second instance of an app would need the same list, and an app runs once (OPS-02).
/// </summary>
internal sealed class StatementReplays(TimeProvider clock)
{
    public const int MaxEntries = 20_000;

    private readonly Dictionary<string, DateTimeOffset> _seen = new(StringComparer.Ordinal);
    private readonly object _lock = new();
    private DateTimeOffset _pruned;

    /// <summary>Forgets every statement, as a restart does (for the tests of what a restart must not allow: a write keeps its own record in the database).</summary>
    public void Forget() { lock (_lock) _seen.Clear(); }

    /// <summary>How many statements are remembered (for the tests).</summary>
    public int Count { get { lock (_lock) return _seen.Count; } }

    /// <summary>Marks the statement of this caller (<paramref name="azp"/>) and <paramref name="jti"/> as used until it has run out. <see cref="ReplayOutcome.Fresh"/> the first time only.</summary>
    public ReplayOutcome TryUse(string azp, string jti, DateTimeOffset expires)
    {
        var now = clock.GetUtcNow();
        var key = azp + "\n" + jti;
        lock (_lock)
        {
            if (_seen.TryGetValue(key, out var until) && until >= now) return ReplayOutcome.Replayed;
            // the ones past their end are dropped when half the room is used, or every half minute, and never more than once a second (a full list must not make every refused statement scan it)
            if ((_seen.Count >= MaxEntries / 2 && now - _pruned > TimeSpan.FromSeconds(1)) || now - _pruned > TimeSpan.FromSeconds(30)) Prune(now);
            if (_seen.Count >= MaxEntries) return ReplayOutcome.Full;
            _seen[key] = expires + HubTokens.StatementSkew;
            return ReplayOutcome.Fresh;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        _pruned = now;
        foreach (var key in _seen.Where(p => p.Value < now).Select(p => p.Key).ToList()) _seen.Remove(key);
    }
}

/// <summary>What the first four checks of a statement came to: the statement and the connected app whose key brought it, or the word for what was wrong. <see cref="HubStatementReader.KeyWord"/> says the key itself was not valid.</summary>
internal readonly record struct StatementEntry(HubStatement? Statement, ConnectedApp? App, string? Failure);

/// <summary>
/// The first four checks of the hub's statement for a tool call (SEC-07, TOOL-02, TOOL-03), in this order. 1: the key of a connected app that holds the scope <c>tools</c> (<see cref="ConnectedApps.CheckAsync"/>, wrong keys counted per address, a right key never locked out).
/// 2 and 3: <see cref="HubTokens.ValidateStatementAsync"/> against the hub this app is connected to (it must be connected and switched on: no hub, no statement) and the audience, which is the address of THIS app the grant named when the key's app connected (<see cref="ConnectedApp.BaseUrl"/>, the <c>iss</c> of connect), never what the request says it was sent to (a Host header is written by whoever reaches the app, decision 352; a connected app without one cannot use a statement: <c>audience</c>). 4: the hub's <c>azp</c> is the id the connected app gave when it connected
/// (<see cref="ConnectedApp.ClientId"/>, the <c>client_id</c> of the connect request; a connected app that gave none can never use a statement), compared in constant time. The checks that need the request (the tool, the arguments, the single use, the person) come after the body is read, in the door.
/// </summary>
internal sealed class HubStatementReader(ConnectedApps connected, HubSettingsStore settings, HubDirectory directory, HubTokens tokens, AppId thisApp, PasskeySite site, LoginLimiter limiter, TimeProvider clock)
{
    /// <summary>The <see cref="StatementEntry.Failure"/> that says the key was wrong, not the statement.</summary>
    public const string KeyWord = "key";

    public async Task<StatementEntry> ReadAsync(string? bearer, string statement, string client, CancellationToken ct)
    {
        var app = await connected.CheckAsync(bearer, ConnectScope.ToolsKey, ct, client);
        if (app is null) return new(null, null, KeyWord);
        if (app.BaseUrl is not { Length: > 0 } audience) return new(null, app, "audience");           // connected before the address was kept: it connects again (fail closed)
        if (settings.ActiveOrigin is not { } hub) return new(null, app, "no_hub");
        var meta = await directory.DiscoverAsync(hub, ct);
        if (!meta.Ok) return new(null, app, "hub_unreachable");
        var read = await tokens.ValidateStatementAsync(statement, meta.Value, audience, thisApp.Value, ct);
        if (read.Statement is not { } st) return new(null, app, read.Reason ?? "signature");
        if (app.ClientId is null || !Same(app.ClientId, st.Azp)) return new(null, app, "azp");
        return new(st, app, null);
    }

    /// <summary>
    /// The statement alone, no connect key (decision of 14 Dec, the owner's one-click order): the hub signs only for the key of its own AI app and this app already trusts the hub for sign-in, so the same checks as above pass without a key's app to compare with:
    /// the hub this app is linked to and switched on (<c>no_hub</c>), its keys (<see cref="HubTokens.ValidateStatementAsync"/>: type, signature, <c>iss</c>, <c>aud</c>, <c>exp</c>, <c>iat</c>, the claims, the chat), and the audience is the address of THIS app that the
    /// installation holds (<see cref="PasskeySite"/>, <c>site.address</c>, which the install link sets to the origin the hub signs for), never the request's Host; an app with no such address cannot use a statement alone (<c>audience</c>). The <c>azp</c> must be the id the hub publishes for its AI app (<c>julos_ai_azp</c> of its description); without one there is no statement alone. The tool, the arguments and the single use are the door's, as always. <see cref="StatementEntry.App"/> stays null: <see cref="HubCallerReader.HubAiApp"/> stands in for it.
    /// </summary>
    public async Task<StatementEntry> ReadAloneAsync(string statement, string client, CancellationToken ct)
    {
        // what anybody can send costs next to nothing first: the failures of an address are counted and a locked address is told to wait, BEFORE the hub is asked for anything or a signature is checked
        var key = LimitKey(client);
        if (limiter.Wait(key) > TimeSpan.Zero) return new(null, null, LockedWord);
        if (!HubTokens.CheapShapeOk(statement)) return Fail(key, "malformed");
        if (settings.ActiveOrigin is not { } hub) return Fail(key, "no_hub");
        if (site.Where?.Origin is not { Length: > 0 } audience) return Fail(key, "audience");
        var meta = await directory.DiscoverAsync(hub, ct, rememberFailure: true);
        if (!meta.Ok) return Fail(key, "hub_unreachable");
        // the statement must be for the hub's AI app: the hub publishes its id (julos_ai_azp); a hub that does not, or another id, is no statement for this door
        if (meta.Value.AiAzp is not { } wantAzp) return Fail(key, "azp_unknown");
        var read = await tokens.ValidateStatementAsync(statement, meta.Value, audience, thisApp.Value, ct);
        if (read.Statement is not { } st) return Fail(key, read.Reason ?? "signature");
        if (!Same(wantAzp, st.Azp)) return Fail(key, "azp");
        return new(st, null, null);
    }

    /// <summary>The <see cref="StatementEntry.Failure"/> of an address that failed too often: the door answers 429 (<see cref="WaitSeconds"/>).</summary>
    public const string LockedWord = "locked";

    private static string LimitKey(string client) => "ip:statement:" + client;

    private StatementEntry Fail(string key, string word) { limiter.Fail(key); return new(null, null, word); }

    public int WaitSeconds(string client) => Math.Max(1, (int)Math.Ceiling(limiter.Wait(LimitKey(client)).TotalSeconds));

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _logged = new();

    /// <summary>True at most once a minute per address: a refused statement without a key is logged then, so a flood cannot fill the log.</summary>
    public bool LogDue(string client)
    {
        var now = clock.GetUtcNow();
        if (_logged.Count > 5000) foreach (var (k, v) in _logged) if (now - v > TimeSpan.FromMinutes(1)) _logged.TryRemove(k, out _);
        if (_logged.TryGetValue(client, out var last) && now - last < TimeSpan.FromMinutes(1)) return false;
        _logged[client] = now;
        return true;
    }

    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
