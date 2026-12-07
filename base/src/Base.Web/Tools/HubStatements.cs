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
internal sealed class HubStatementReader(ConnectedApps connected, HubSettingsStore settings, HubDirectory directory, HubTokens tokens, AppId thisApp)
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

    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
