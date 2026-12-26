using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>Where the client of an outside provider comes from: the installation's <see cref="Own"/> (stored here, always first) or the <see cref="Hub"/> the app is linked to (decision 857).</summary>
public enum OutsideClientSource { Own, Hub }

/// <summary>What the worker does with a queued token (decision 892): send it, drop it unsent (it is on the hub's client), or leave it and look again later (the hub's client is not known now).</summary>
internal enum OutsideRevokeVerdict { Send, Drop, Wait }

/// <summary>A client of a provider and where it came from. The secret is in <see cref="Client"/>: it goes to the provider's token door and nowhere else.</summary>
public sealed record ResolvedOutsideClient(OutsideClientRow Client, OutsideClientSource Source)
{
    /// <summary>Never the secret (a record prints every field).</summary>
    public override string ToString() => $"ResolvedOutsideClient {{ ClientId = {Client.ClientId}, Source = {Source} }}";
}

/// <summary>
/// The ONE place the base reads the client of an outside provider (decision 857): the installation's own client first (<see cref="OutsideStore.GetClientAsync"/>: it always wins, and then the hub is never asked), else the client of the linked hub
/// (<see cref="OutsideHubClient"/>), else none. The shape for callers is the old one: an <see cref="OutsideClientRow"/> or null.
/// </summary>
public sealed class OutsideClientResolver(OutsideStore store, OutsideHubClient hub)
{
    /// <summary>
    /// The client to use, or null. An own row that exists but cannot be opened (sealed under another key, damaged) is still the own client: then there is NO client, and the hub's never stands in for it (the administrator is told on the page).
    /// </summary>
    public async Task<ResolvedOutsideClient?> ResolveAsync(string provider, CancellationToken ct)
    {
        if (await store.GetClientAsync(provider, ct) is { } own) return new(own, OutsideClientSource.Own);
        if (await store.HasClientAsync(provider, ct)) return null;
        return await hub.GetAsync(provider, ct) is { } fromHub ? new(fromHub, OutsideClientSource.Hub) : null;
    }

    /// <summary>The client as <see cref="OutsideStore.GetClientAsync"/> gave it, from whichever source.</summary>
    public async Task<OutsideClientRow?> GetClientAsync(string provider, CancellationToken ct) => (await ResolveAsync(provider, ct))?.Client;

    /// <summary>For a person's press of "connect" that found no client (decision 1054): the hub's client, asked at once within its cap. Null when an own client is stored (it cannot be opened then, and the hub's never stands in).</summary>
    public async Task<ResolvedOutsideClient?> ResolveForPressAsync(string provider, CancellationToken ct)
    {
        if (await store.HasClientAsync(provider, ct)) return null;
        return await hub.GetForPressAsync(provider, ct) is { } fromHub ? new(fromHub, OutsideClientSource.Hub) : null;
    }

    /// <summary>
    /// <see cref="ResolveAsync"/> for a page that asks for the way (decisions 1060 and 1064): the hub is asked again when its last answer is older than a minute, and also about a right the connection does not name yet, both within limits of their own.
    /// </summary>
    public async Task<ResolvedOutsideClient?> ResolveForWayAsync(string provider, CancellationToken ct)
    {
        if (await store.GetClientAsync(provider, ct) is { } own) return new(own, OutsideClientSource.Own);
        if (await store.HasClientAsync(provider, ct)) return null;
        return await hub.GetForWayAsync(provider, ct) is { } fromHub ? new(fromHub, OutsideClientSource.Hub) : null;
    }

    /// <summary>The client of the linked hub, also when the app has its own (the copy is kept, the own one still wins): null when the hub gives none.</summary>
    public Task<OutsideClientRow?> HubClientAsync(string provider, CancellationToken ct) => hub.GetAsync(provider, ct);

    /// <summary>Registers the start of a connect with the hub's client (decision 892): the address Google must send the browser to (the hub's one), or null when the hub cannot be used now. See <see cref="OutsideHubClient.RegisterReturnAsync"/>.</summary>
    public Task<string?> RegisterReturnAsync(string origin, string stateHash, CancellationToken ct) => hub.RegisterReturnAsync(origin, stateHash, ct);

    /// <summary>
    /// Called before a moment that would revoke (decision 892): an app with its OWN client learns the id of the hub's, so that a client that is the same one is not revoked at Google. Does nothing without an own client (what came from the hub is marked on the connection already).
    /// </summary>
    public async Task LearnHubClientAsync(string provider, CancellationToken ct)
    {
        if (await store.HasClientAsync(provider, ct)) await hub.GetAsync(provider, ct);
    }

    /// <summary>
    /// The one question before a queued token goes to the provider (decision 892): is the client it was made with (<paramref name="clientId"/>, null: the own one) the hub's? The hub's client is learned here (when a call is due). A row without a client where
    /// no own client is stored can only have been made with the hub's. An app without the right <c>google</c> at a hub shares no client and sends as ever, and so does one whose hub answered that it has no Google client; one that holds the right but does not know
    /// the hub's client now (no copy, a refusal, a fault, no answer) does not send.
    /// </summary>
    internal async Task<OutsideRevokeVerdict> RevokeVerdictAsync(string provider, string? clientId, CancellationToken ct)
    {
        if (await hub.GetAsync(provider, ct) is { } theirs)
        {
            // compared with the copy that was just given, never read a second time: it may be gone in between
            var made = clientId ?? await store.OwnClientIdAsync(provider, ct);
            return made is null || made == theirs.ClientId ? OutsideRevokeVerdict.Drop : OutsideRevokeVerdict.Send;
        }
        if (hub.HasNone) return OutsideRevokeVerdict.Send;
        return await hub.MustWaitAsync(provider, ct) ? OutsideRevokeVerdict.Wait : OutsideRevokeVerdict.Send;
    }

    /// <summary>Tells the hub's copy that the provider does not know its client (<see cref="OutsideFailure.Rejected"/>: invalid_client or a 401 of the token door): it is fetched again as soon as the floor between two calls allows. Anything else (a grant that is refused, a fault) says nothing about the client. Does nothing for an own client.</summary>
    public void NoteFailure(ResolvedOutsideClient? used, OutsideFailure failure)
    {
        if (used is { Source: OutsideClientSource.Hub } && failure == OutsideFailure.Rejected) hub.Suspect();
    }
}

/// <summary>
/// The Google client of the linked hub (decision 857, JulOS decision 144): an app that names the google provider and has NO own client stored fetches the ONE client of its hub with <c>GET {hub}/api/apps/v1/google-client</c>, the app's key as Bearer, exactly as
/// <see cref="HubMessageFlusher"/> calls the hub: never a redirect, no proxy, never a link-local address, its own time limit, and only while the stored connection to the hub carries the right <c>google</c> and the very key that connect stored
/// (<see cref="AskRules.HoldsHubScope"/>; no link, no right or a key pasted by hand since: no call and no copy). The right is a strong one: the owner grants it at the hub, an install code never carries it.
/// <para>
/// The copy is kept sealed in the row <see cref="OutsideStore.HubRow"/> of <c>outside_clients</c> (the base's own sealing, bound to that row), never in a log, never in a page, and read again from there at every use: nothing but the version number and the times
/// of the calls is kept in memory. A call is made when one is needed (a connect, a refresh of a token, the setup step, the page of the clients) and at most once every <see cref="RefreshEvery"/> after a good answer; <c>401</c>, <c>403</c> and <c>404</c>
/// drop the copy and wait <see cref="AfterRefusal"/>; <c>429</c>, a fault of the hub, an answer that does not fit and no answer keep the last good copy and wait a back-off that grows from <see cref="BackoffStart"/> to an hour (or the <c>Retry-After</c> of a 429).
/// A failed exchange with the provider (<see cref="Suspect"/>) allows the next call after <see cref="Floor"/>; a changed link (another key or other rights) allows one at once. Never more than twelve calls an hour by itself; a page that asks for the way asks again after <see cref="LookFloor"/>, at most <see cref="LooksPerHour"/> extra times an hour (decision 1064); a right that was taken and given again, a finished connect with the hub and a person's press of "connect" ask at once, the press at most
/// every <see cref="PressFloor"/> and <see cref="PressCallsPerHour"/> extra times an hour (decision 1054). The hub itself answers 30.
/// </para>
/// <para>
/// <b>The hub decides, not the note</b> (decision 1060): the right may be given or taken at the hub long after the connect, with the same key. While the app holds the key its connect stored but its connection does not name <c>google</c>, the door is asked
/// all the same, only for a page that asks for the way and for a press of "connect", at most every <see cref="ProbeFloor"/> and <see cref="ProbesPerHour"/> times an hour; an answer with a client is kept and the connection gets the right in the same
/// transaction. The hub's "no right" (<c>403</c> with the code <c>forbidden</c>) takes the right from the connection again. Both write one history line.
/// </para>
/// </summary>
public sealed class OutsideHubClient : IDisposable
{
    /// <summary>The right the app asks the hub for.</summary>
    public const string Scope = "google";

    public const string Path = "/api/apps/v1/google-client";

    /// <summary>Where the start of a connect is registered, so that the hub passes Google's answer on to this app (decision 892).</summary>
    public const string ReturnPath = "/api/apps/v1/google-return";

    public const int MaxAnswerBytes = 8192;

    /// <summary>How long a good copy is used before the hub is asked again.</summary>
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(10);

    /// <summary>How long to wait after the hub refused (401, 403, 404) before asking again.</summary>
    public static readonly TimeSpan AfterRefusal = TimeSpan.FromMinutes(15);

    /// <summary>The least time between two calls, whatever asks (a failed exchange, a changed link is the one exception).</summary>
    public static readonly TimeSpan Floor = TimeSpan.FromMinutes(5);

    /// <summary>The first wait after a failure that is not a refusal; it doubles to <see cref="LongestWait"/>.</summary>
    public static readonly TimeSpan BackoffStart = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    /// <summary>The least time between two calls that a press of "connect" may force (<see cref="GetForPressAsync"/>).</summary>
    public static readonly TimeSpan PressFloor = TimeSpan.FromSeconds(10);

    /// <summary>How many calls a press may force in one hour, on top of the ones that are due anyway.</summary>
    public const int PressCallsPerHour = 6;

    /// <summary>The least time between two questions about a right the connection does not name (decision 1060).</summary>
    public static readonly TimeSpan ProbeFloor = TimeSpan.FromSeconds(20);

    /// <summary>How many of those questions one hour takes, while the answer is not a client.</summary>
    public const int ProbesPerHour = 12;

    /// <summary>How old the hub's last answer must be for a page that asks for the way to ask again (decision 1064).</summary>
    public static readonly TimeSpan LookFloor = TimeSpan.FromSeconds(60);

    /// <summary>How many calls such looks may force in one hour, on top of the ones that are due anyway.</summary>
    public const int LooksPerHour = 12;

    /// <summary>Who asks: what is due anyway (also the background), a page that asks for the way, a person's press of "connect".</summary>
    private enum Ask { Due, Page, Press }

    private readonly OutsideStore _store;
    private readonly AppConnectionStore _connections;
    private readonly HubKeyStore _keys;
    private readonly OutsideRegistry _registry;
    private readonly OutsideStandInGuard _standIn;
    private readonly TimeProvider _clock;
    private readonly DataSources _data;
    private readonly AuditStore _audit;
    private readonly ILogger<OutsideHubClient> _log;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _one = new(1, 1);

    // what is kept in memory: no secret, only when the hub may be asked again, what the link looked like at the last call, the version of the copy and how often a call failed in a row
    private DateTimeOffset _nextCall = DateTimeOffset.MinValue, _lastCall = DateTimeOffset.MinValue;
    private string? _link;
    private long? _version;
    private int _failures;
    private int _suspected;                 // set by Suspect from any thread, applied under the lock
    private int _again;                     // set from any thread, applied under the lock: ask at once, as for a new link
    private readonly Queue<DateTimeOffset> _pressed = new();       // under the lock: the calls a press forced, of the last hour
    private readonly Queue<DateTimeOffset> _probed = new();        // under the lock: the questions about a right the note lacks, of the last hour
    private readonly Queue<DateTimeOffset> _looked = new();       // under the lock: the calls a look of a page forced, of the last hour
    private DateTimeOffset _lastProbe = DateTimeOffset.MinValue;
    private volatile string? _takenLink;    // the link whose hub said "no right" about a right the note had: its queued tokens go on waiting
    private bool _noCopy;                   // the copy is known to be absent: no delete per use
    private volatile bool _none;            // the hub's last answer on this link was 404: it has no Google client

    /// <summary>Whether the hub's last answer was that it has no Google client (404): a known answer, unlike a refusal, a fault or silence.</summary>
    internal bool HasNone => _none;

    public OutsideHubClient(OutsideStore store, AppConnectionStore connections, HubKeyStore keys, OutsideRegistry registry, OutsideStandInGuard standIn, TimeProvider clock, DataSources data, AuditStore audit, ILogger<OutsideHubClient> log)
    {
        (_store, _connections, _keys, _registry, _standIn, _clock, _log) = (store, connections, keys, registry, standIn, clock, log);
        (_data, _audit) = (data, audit);
        // no redirect (the key must not travel on), no proxy, never to a link-local address; the time limit is ours, per call
        var handler = HubDirectory.CreateHandler();
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
        _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    /// <summary>How long one call may take. Settable for tests only.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(8);

    public void Dispose()
    {
        _http.Dispose();
        _one.Dispose();
    }

    /// <summary>Whether the hub's client may be used for this provider at all: it is the google provider, the app names it, and the stand-in is not on (a real secret never goes next to a made-up server).</summary>
    private bool Applies(string provider) => provider == OutsideProviders.GoogleName && _registry.Find(provider) is not null && !_standIn.On;

    /// <summary>The next call is allowed after <see cref="Floor"/> from the last one: a token exchange with the provider failed, so the copy may be old.</summary>
    public void Suspect() => Interlocked.Exchange(ref _suspected, 1);

    /// <summary>The next call asks at once, whatever the last answer was: a connect with the hub has just been finished, so a refusal of before says nothing any more (decision 1054).</summary>
    public void AskAgain() => Interlocked.Exchange(ref _again, 1);

    /// <summary>
    /// The hub's client of this provider, or null: the app does not hold the right (the copy, if any, is dropped), or the hub has none or refused. Asks the hub first when a call is due (see the class text); a failure keeps the last good copy.
    /// A copy that was fetched through another link (another hub, another key: the link is stored with it) is dropped and never used. Nothing here throws except for the caller's own cancellation: any other fault is logged by its type and counts as no client.
    /// </summary>
    public Task<OutsideClientRow?> GetAsync(string provider, CancellationToken ct) => GetAsync(provider, Ask.Due, ct);

    /// <summary>The same for a page that asks for the way (<see cref="ReadOutsideWay"/>): the hub is also asked about a right the connection does not name yet (decision 1060).</summary>
    internal Task<OutsideClientRow?> GetForWayAsync(string provider, CancellationToken ct) => GetAsync(provider, Ask.Page, ct);

    /// <summary>
    /// The same for a person's press of "connect" while there is no client (decision 1054): a wait after a refusal or a fault does not hold the press back, at most once every <see cref="PressFloor"/> and <see cref="PressCallsPerHour"/> extra calls an hour.
    /// </summary>
    internal Task<OutsideClientRow?> GetForPressAsync(string provider, CancellationToken ct) => GetAsync(provider, Ask.Press, ct);

    private async Task<OutsideClientRow?> GetAsync(string provider, Ask ask, CancellationToken ct)
    {
        if (!Applies(provider)) return null;
        try
        {
            // the note is read under the lock: a right learned by one request is not undone by another that read the note before
            await _one.WaitAsync(ct);
            try
            {
                var (row, hub) = await LinkedAsync(ct);
                var now = _clock.GetUtcNow();
                if (!AskRules.HoldsHubScope(row, hub, Scope))
                {
                    if (!_noCopy) { await _store.RemoveHubClientAsync(provider, ct); _noCopy = true; }        // the right is gone (unlinked, taken back, another key): nothing of the hub's is kept or used
                    AskAgain();          // the right is gone: when it is granted again, also with the same key, the hub is asked at once
                    return ask != Ask.Due && hub.Complete && AskRules.HoldsHubKey(row, hub, row?.Origin ?? "") && MayProbe(now) ? await ProbeAsync(provider, row!, hub, now, ct) : null;
                }
                _takenLink = null;
                var link = LinkOf(hub);
                if (Interlocked.Exchange(ref _again, 0) == 1) _link = null;
                if (link != _link)
                {
                    _link = link; _nextCall = DateTimeOffset.MinValue; _failures = 0; _version = null; _none = false;       // another link (or the first look since the start): ask at once
                    if (await _store.RemoveHubClientOfOtherLinkAsync(provider, link, ct)) _log.LogInformation("OutsideHubClient: a copy of another link was dropped");
                }
                if (Interlocked.Exchange(ref _suspected, 0) == 1 && _nextCall > _lastCall + Floor) _nextCall = _lastCall + Floor;
                if (ask == Ask.Press && now < _nextCall && now - _lastCall >= PressFloor)
                {
                    while (_pressed.TryPeek(out var old) && now - old >= TimeSpan.FromHours(1)) _pressed.Dequeue();
                    if (_pressed.Count < PressCallsPerHour) { _pressed.Enqueue(now); _nextCall = now; }
                }
                // a page is looked at (decision 1064): a right taken away at the hub shows at once. Never over the wait after a fault or a 429
                if (ask == Ask.Page && _failures == 0 && now < _nextCall && now - _lastCall >= LookFloor)
                {
                    while (_looked.TryPeek(out var old) && now - old >= TimeSpan.FromHours(1)) _looked.Dequeue();
                    if (_looked.Count < LooksPerHour) { _looked.Enqueue(now); _nextCall = now; }
                }
                if (now >= _nextCall) await FetchAsync(provider, row!, hub, link, now, ct);
                var copy = await _store.GetHubClientAsync(provider, link, ct);
                if (copy is not null) _noCopy = false;
                return copy;
            }
            finally { _one.Release(); }
        }
        catch (Exception x) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning("OutsideHubClient: the hub's client could not be used ({Type})", x.GetType().Name);
            return null;
        }
    }

    private static string LinkOf(HubConnection hub) => ConnectRules.Hash(hub.Key!) + "|" + hub.CallUrl;

    /// <summary>Under the lock: whether a question about a right the note lacks is allowed now, and counts it.</summary>
    private bool MayProbe(DateTimeOffset now)
    {
        while (_probed.TryPeek(out var old) && now - old >= TimeSpan.FromHours(1)) _probed.Dequeue();
        if (now - _lastProbe < ProbeFloor || _probed.Count >= ProbesPerHour) return false;
        _probed.Enqueue(now);
        _lastProbe = now;
        return true;
    }

    /// <summary>
    /// Asks the door with the stored key although the connection does not name the right (decision 1060). Only an answer with a client teaches it, and only while the app still holds the same key of the same hub; every other answer changes nothing.
    /// </summary>
    private async Task<OutsideClientRow?> ProbeAsync(string provider, ConnectionRow row, HubConnection hub, DateTimeOffset now, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        Fresh? fresh;
        try
        {
            using var res = await _http.SendAsync(Question(hub), HttpCompletionOption.ResponseHeadersRead, limit.Token);
            fresh = (int)res.StatusCode == 200 ? Parse(await ReadCappedAsync(res, limit.Token)) : null;
        }
        catch (Exception x) when (!ct.IsCancellationRequested && x is HttpRequestException or OperationCanceledException or IOException) { return null; }
        if (fresh is null) return null;
        var link = LinkOf(hub);
        var (held, still) = await LinkedAsync(ct);
        if (held?.Id != row.Id || !AskRules.HoldsHubKey(held, still, held.Origin) || !still.Complete || LinkOf(still) != link) return null;
        await using (var tx = await SqlTx.BeginAsync(_data.Write, ct))
        {
            if (!await _connections.SetScopeAsync(tx, row.Id, row.KeyHash!, Scope, true, ct)) return null;
            await _store.SetHubClientAsync(tx, provider, fresh.ClientId, fresh.ClientSecret, link, ct);
            await _audit.AddAsync(tx, "(connect)", "connect.hub_right", null, $"{row.Name} ({row.Origin}) scope {Scope} added: the hub gave its client", ct);
            await tx.CommitAsync(ct);
        }
        _log.LogInformation("OutsideHubClient: the hub has given the right since the connect; its client was kept (version {Version})", fresh.Version);
        Interlocked.Exchange(ref _again, 0);
        (_link, _version, _nextCall, _lastCall, _failures, _noCopy, _none, _takenLink) = (link, fresh.Version, now + RefreshEvery, now, 0, false, false, null);
        await _store.MarkHubConnectionsAsync(provider, fresh.ClientId, ct);
        return new OutsideClientRow(fresh.ClientId, fresh.ClientSecret);
    }

    /// <summary>
    /// <c>POST {hub}/api/apps/v1/google-return</c> with this app's <paramref name="origin"/> and the SHA-256 (hex) of the state (CONTRACT.md, "One return address for the hub's Google client", point 1). Returns the address to send Google, but only when the hub answers
    /// 200 with exactly its own public address and <c>/outside/google/callback</c>: anything else (no right, an error, a redirect, no answer in time, another address) is null, and the person is not sent to Google (it would show an error page). Never the app's own
    /// address instead. A log line holds a fixed word only.
    /// </summary>
    public async Task<string?> RegisterReturnAsync(string origin, string stateHash, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            if (await HeldAsync(ct) is not { Url: { } address } hub) return null;
            using var req = new HttpRequestMessage(HttpMethod.Post, hub.CallUrl + ReturnPath);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
            req.Headers.Accept.ParseAdd("application/json");
            req.Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["origin"] = origin, ["state"] = stateHash }), Encoding.UTF8, "application/json");
            limit.CancelAfter(Timeout);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var expected = address.TrimEnd('/') + OutsidePaths.Callback(OutsideProviders.GoogleName);
            var given = (int)res.StatusCode == 200 ? RedirectOf(await ReadCappedAsync(res, limit.Token)) : null;
            if (given == expected) return expected;
            _log.LogWarning("OutsideHubClient: the hub did not register the start of a connect ({Status}{Why})", (int)res.StatusCode, given is null ? "" : ", another return address");
            return null;
        }
        catch (Exception x) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning("OutsideHubClient: the start of a connect could not be registered ({Type})", x.GetType().Name);
            return null;
        }
    }

    private static string? RedirectOf(string? body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("redirectUri", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Whether this app holds the right <c>google</c> at a hub for this provider, so that the hub may give it a client (whether or not it does now).</summary>
    public async Task<bool> HoldsRightAsync(string provider, CancellationToken ct) => Applies(provider) && await HeldAsync(ct) is not null;

    /// <summary>Whether a queued token has to wait for the hub's client (decision 892): the app holds the right, or the hub itself took it from the note of this very link (decision 1060: the note alone does not free a token that waited before).</summary>
    internal async Task<bool> MustWaitAsync(string provider, CancellationToken ct)
    {
        if (await HoldsRightAsync(provider, ct)) return true;
        if (!Applies(provider) || _takenLink is not { } taken) return false;
        var (row, hub) = await LinkedAsync(ct);
        return hub.Complete && AskRules.HoldsHubKey(row, hub, row?.Origin ?? "") && LinkOf(hub) == taken;
    }

    /// <summary>The connection to ask through: the hub with its key, or null while the app does not hold the right <c>google</c> (<see cref="AskRules.HoldsHubScope"/>).</summary>
    private async Task<HubConnection?> HeldAsync(CancellationToken ct)
    {
        var (row, hub) = await LinkedAsync(ct);
        return AskRules.HoldsHubScope(row, hub, Scope) && hub.CallUrl is not null ? hub : null;
    }

    private async Task<(ConnectionRow? Row, HubConnection Hub)> LinkedAsync(CancellationToken ct) => (await _connections.FindHubAsync(ct), await _keys.GetAsync(ct));

    private static HttpRequestMessage Question(HubConnection hub)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, hub.CallUrl + Path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
        req.Headers.Accept.ParseAdd("application/json");
        return req;
    }

    private async Task FetchAsync(string provider, ConnectionRow row, HubConnection hub, string link, DateTimeOffset now, CancellationToken ct)
    {
        _lastCall = now;
        using var req = Question(hub);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)res.StatusCode;
            if (status == 200)
            {
                var body = await ReadCappedAsync(res, limit.Token);
                if (Parse(body) is not { } fresh) { Failed(now, "shape"); return; }
                _failures = 0;
                _none = false;
                var held = await _store.GetHubClientAsync(provider, link, ct);
                // the version tells that nothing changed: the copy is then not touched; a new version (or no copy) replaces it, sealed
                if (held is null || _version != fresh.Version || held.ClientId != fresh.ClientId || held.ClientSecret != fresh.ClientSecret)
                {
                    await _store.SetHubClientAsync(provider, fresh.ClientId, fresh.ClientSecret, link, ct);
                    _noCopy = false;
                    _log.LogInformation("OutsideHubClient: the client of the hub was kept (version {Version})", fresh.Version);
                }
                _version = fresh.Version;
                _nextCall = now + RefreshEvery;          // only now, with the copy kept: a page that is left in between (its request ends here) must not leave "asked a moment ago" and no client
                await _store.MarkHubConnectionsAsync(provider, fresh.ClientId, ct);          // what was connected with this very client id stays protected also when the copy goes (decision 892)
                return;
            }
            if (status is 401 or 403 or 404)
            {
                _none = status == 404;
                _failures = 0;
                _nextCall = now + AfterRefusal;
                _version = null;
                _noCopy = true;
                if (status == 403 && NoRight(await ReadCappedAsync(res, limit.Token))) await TakeRightAsync(row, link, ct);
                if (await _store.RemoveHubClientAsync(provider, ct)) _log.LogWarning("OutsideHubClient: the hub gave no client ({Status}); the copy was dropped", status);
                return;
            }
            if (status == 429) { Failed(now, "rate_limited", res.Headers.RetryAfter?.Delta); return; }
            Failed(now, status is >= 300 and < 400 ? "redirect" : status >= 500 ? "hub_error" : "other");           // a redirect is never followed
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException) { Failed(now, "unreachable"); }
        catch (Exception x) when (!ct.IsCancellationRequested) { Failed(now, "fault"); _log.LogWarning("OutsideHubClient: the call failed inside the base ({Type})", x.GetType().Name); }
    }

    /// <summary>The hub's own word that this key does not hold the right: the connection's note loses it, with one history line.</summary>
    private async Task TakeRightAsync(ConnectionRow row, string link, CancellationToken ct)
    {
        _takenLink = link;
        await using var tx = await SqlTx.BeginAsync(_data.Write, ct);
        if (!await _connections.SetScopeAsync(tx, row.Id, row.KeyHash!, Scope, false, ct)) return;
        await _audit.AddAsync(tx, "(connect)", "connect.hub_right", null, $"{row.Name} ({row.Origin}) scope {Scope} removed: the hub says this key does not hold it", ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Whether the body is the door's <c>{"error":{"code":"forbidden"}}</c>; a bare 403 (of something in between) takes nothing from the note.</summary>
    private static bool NoRight(string? body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object
                && e.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String && code.GetString() == "forbidden";
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The call did not bring a client but nothing to drop either: the last good copy stays and the next call waits (a log line holds a fixed word only).</summary>
    private void Failed(DateTimeOffset now, string code, TimeSpan? retryAfter = null)
    {
        _none = false;
        _failures = Math.Min(_failures + 1, 6);
        var wait = TimeSpan.FromSeconds(Math.Min(LongestWait.TotalSeconds, BackoffStart.TotalSeconds * Math.Pow(2, _failures - 1)));
        if (retryAfter is { } r && r > wait) wait = r > LongestWait ? LongestWait : r;
        _nextCall = now + wait;
        _log.LogWarning("OutsideHubClient: the client of the hub could not be fetched ({Code}); the last one is kept and the next try is later", code);
    }

    private sealed record Fresh(string ClientId, string ClientSecret, long Version);

    /// <summary>The answer <c>{"clientId","clientSecret","version"}</c>, or null when it is not that (a text that is too long, one with a space or a control character, a version that is not a whole number).</summary>
    private static Fresh? Parse(string? body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            var o = doc.RootElement;
            if (o.ValueKind != JsonValueKind.Object) return null;
            if (Text(o, "clientId") is not { } id || Text(o, "clientSecret") is not { } secret) return null;
            return o.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var version) ? new Fresh(id, secret, version) : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 200 } s && !s.Any(char.IsWhiteSpace) && !s.Any(char.IsControl) ? s : null;

    /// <summary>The body as text, or null when it is longer than the cap (read with the limit, not after it).</summary>
    private static async Task<string?> ReadCappedAsync(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.Content.Headers.ContentLength > MaxAnswerBytes) return null;
        await using var s = await res.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[2048];
        int n;
        while ((n = await s.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > MaxAnswerBytes) return null;
            ms.Write(buffer, 0, n);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
