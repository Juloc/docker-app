using System.Net.Http.Headers;
using System.Text.Json;
using Base.Accounts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>
/// Sends the buffer of <see cref="ErrorBuffer"/> to the hub (decision 784): <c>POST {hub}/api/apps/errors</c> with the app key as Bearer and the body <c>{"reports":[...]}</c> (<see cref="BodyOf"/>), every <see cref="Period"/> and at most
/// <see cref="PerSend"/> groups at a time, the oldest first. It does so only while the app holds the right <c>report</c>: a connection to the hub that carries the scope and the very key the connect stored (<see cref="AskRules.HoldsHubScope"/>; a key
/// pasted by hand since is not used). Without that the buffer is kept empty and nothing leaves the app. The answers: any 2xx takes the groups; 429, a fault of the hub (5xx), a redirect (never followed) and no answer in time count as a failed
/// try of every group sent, and a group that has failed <see cref="ErrorBuffer.MaxTries"/> times is dropped (it is never written to a disk); any other 4xx drops the groups at once. The client is the one of the other doors of the hub
/// (<see cref="HubDirectory.CreateHandler"/>: no redirect, no proxy, never a link-local address). A log line holds counts and a code, never a report.
/// </summary>
public sealed class ErrorSender : BackgroundService
{
    /// <summary>How often the loop sends the buffer.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(60);

    public const int PerSend = 50;

    private readonly AppConnectionStore _connections;
    private readonly HubKeyStore _keys;
    private readonly ErrorBuffer _buffer;
    private readonly AppInfo _info;
    private readonly BaseAppOptions _options;
    private readonly ILogger<ErrorSender> _log;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _one = new(1, 1);

    public ErrorSender(AppConnectionStore connections, HubKeyStore keys, ErrorBuffer buffer, AppInfo info, BaseAppOptions options, ILogger<ErrorSender> log)
    {
        (_connections, _keys, _buffer, _info, _options, _log) = (connections, keys, buffer, info, options, log);
        var handler = HubDirectory.CreateHandler();
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
        _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    /// <summary>How long one call may take. Settable for tests only.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The loop does nothing while this is set. For tests only, which flush by hand at the moment they choose.</summary>
    internal bool Paused { get; set; }

    private readonly TaskCompletionSource _firstLook = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done once the look at the link at the start of the loop has ended (also when it failed or the server stops). For tests only, which wait for it so that look cannot change the link under them.</summary>
    internal Task FirstLook => _firstLook.Task;

    public override void Dispose()
    {
        _http.Dispose();
        base.Dispose();
    }

    /// <summary>Looks whether a hub that holds the right <c>report</c> is linked and tells the buffer: from here on it takes reports (or, when the link is gone, drops what it holds). Returns the hub to send to, or null.</summary>
    public async Task<HubConnection?> RefreshAsync(CancellationToken ct)
    {
        HubConnection? hub = null;
        if (_options.ErrorReports)
        {
            var row = await _connections.FindHubAsync(ct);
            var key = await _keys.GetAsync(ct);
            hub = AskRules.HoldsHubScope(row, key, AskRules.ReportScope) ? key : null;
        }
        _buffer.Linked = hub is not null;
        return hub;
    }

    /// <summary>Sends what waits (at most <see cref="PerSend"/> groups). Returns how many groups the hub took. One run at a time.</summary>
    public async Task<int> FlushAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            // a look at the link or a send that throws is a failed try for the groups that wait, so they never wait for ever (the third drops them); the loop logs the type
            HubConnection? hub;
            try { hub = await RefreshAsync(ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { _buffer.Failed(_buffer.Take(PerSend)); throw; }
            if (hub is null) return 0;       // off, not linked or the right was not given: nothing is sent and nothing is kept
            var groups = _buffer.Take(PerSend);
            if (groups.Count == 0) return 0;
            Outcome outcome;
            try { outcome = await SendAsync(hub, groups, ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { _buffer.Failed(groups); throw; }
            switch (outcome)
            {
                case Outcome.Taken:
                    _buffer.Sent(groups);
                    _log.LogInformation("Error reports: {Count} groups sent to the hub", groups.Count);
                    return groups.Count;
                case Outcome.Later:
                    _buffer.Failed(groups);
                    _log.LogInformation("Error reports: the hub did not take {Count} groups, tried again later", groups.Count);
                    return 0;
                default:
                    _buffer.Drop(groups);
                    _log.LogWarning("Error reports: the hub refused {Count} groups, dropped", groups.Count);
                    return 0;
            }
        }
        finally { _one.Release(); }
    }

    private enum Outcome { Taken, Later, Refused }

    private async Task<Outcome> SendAsync(HubConnection hub, IReadOnlyList<ErrorGroup> groups, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, hub.CallUrl + "/api/apps/errors") { Content = new ByteArrayContent(BodyOf(groups, _info.Version, _info.BaseVersion)) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);      // the answer is not read: a 2xx is enough
            var status = (int)res.StatusCode;
            if (status is >= 200 and < 300) return Outcome.Taken;
            if (status is >= 300 and < 400 or 429 or >= 500) return Outcome.Later;      // a redirect is never followed: the key must not travel on
            return Outcome.Refused;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }                  // the server stops: nothing is marked
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException) { return Outcome.Later; }       // away, or our own time limit
    }

    /// <summary>
    /// The body of one send: <c>{"reports":[{"kind","type","fingerprint","frames":["Ns.Type.Method:12"],"path","status","source","appVersion","baseVersion","firstTime","time","count"}]}</c>. <c>time</c> is the last time the error happened,
    /// <c>firstTime</c> the first one since the last send (UTC, to the second); <c>path</c>, <c>status</c> and <c>source</c> are null where they do not apply (a worker has no path and no status, a request no source).
    /// </summary>
    internal static byte[] BodyOf(IReadOnlyList<ErrorGroup> groups, string appVersion, string baseVersion)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartArray("reports");
            foreach (var g in groups)
            {
                var r = g.Report;
                w.WriteStartObject();
                w.WriteString("kind", r.Kind);
                w.WriteString("type", r.Type);
                w.WriteString("fingerprint", r.Fingerprint);
                w.WriteStartArray("frames");
                foreach (var f in r.Frames) w.WriteStringValue(f);
                w.WriteEndArray();
                if (r.Path is null) w.WriteNull("path"); else w.WriteString("path", r.Path);
                if (r.Status is { } s) w.WriteNumber("status", s); else w.WriteNull("status");
                if (r.Source is null) w.WriteNull("source"); else w.WriteString("source", r.Source);
                w.WriteString("appVersion", appVersion);
                w.WriteString("baseVersion", baseVersion);
                w.WriteString("firstTime", Moment(g.First));
                w.WriteString("time", Moment(g.Last));
                w.WriteNumber("count", g.Count);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private static string Moment(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The loop of a host: look at the link at the start (so an error right after the start is kept), then send the buffer every <see cref="Period"/>. A failing run is logged by its type only.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            try { await RefreshAsync(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { _log.LogWarning("The link for the error reports could not be read ({Type}).", e.GetType().Name); }
            finally { _firstLook.TrySetResult(); }
            using var timer = new PeriodicTimer(Period);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (Paused) continue;
                try { await FlushAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { _log.LogWarning("The error reports could not be sent ({Type}); they are tried again.", e.GetType().Name); }
            }
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
