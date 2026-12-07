using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Web;

/// <summary>
/// Sends the outbox of <see cref="HubMessages"/> to the hub (CONTRACT-04, decision 404): <c>POST {hub}/api/apps/notify</c> with the app key as Bearer and the fields of the contract (kind, title, body, optional href and dedupe, the audience), one message
/// at a time, the oldest first, only while the app holds the right: a connection to the hub that carries the scope <c>notify</c> and the very key that connect stored (<see cref="HubMessages.Holds"/>; a key pasted by hand since is not used here).
/// The answers: 200 marks the message done with what the hub said per person (<c>hub</c>, <c>app</c>, <c>quiet</c>, <c>limit</c>, <c>none</c>, <c>failed</c>, or a <c>dropped</c> word); 429 (with its <c>Retry-After</c>), a fault of the hub
/// (5xx), a redirect (never followed) and no answer in time make EVERY waiting message wait, with a backoff that grows with the tries of that message (30 seconds, 2 minutes, 8, 32, then an hour); any other 4xx drops the message, keeping the
/// hub's error code as a fixed word. Nothing is retried after a day (<see cref="HubMessages.MaxAge"/>). The call never follows a redirect, uses no proxy, never reaches a link-local address and is bound by <see cref="Timeout"/>; the hub's
/// error text is never read and a log line holds the id, the kind and a code, never a title, a body, a link, a person, a key or a dedupe key. In a host it runs as a background service (only for an app that sends messages).
/// </summary>
public sealed class HubMessageFlusher : BackgroundService
{
    /// <summary>How often the loop looks at the outbox.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(10);

    public const int BatchSize = 20, MaxAnswerBytes = 32_768;

    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);
    private static readonly string[] Delivered = ["hub", "app", "quiet", "limit", "none", "failed"];

    private readonly NpgsqlDataSource _db;
    private readonly AppConnectionStore _connections;
    private readonly HubKeyStore _keys;
    private readonly TimeProvider _clock;
    private readonly ILogger<HubMessageFlusher> _log;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _one = new(1, 1);

    public HubMessageFlusher(NpgsqlDataSource db, AppConnectionStore connections, HubKeyStore keys, TimeProvider clock, ILogger<HubMessageFlusher> log)
    {
        (_db, _connections, _keys, _clock, _log) = (db, connections, keys, clock, log);
        // no redirect (the key must not travel on), no proxy, never to a link-local address; the time limit is ours, per call
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectCallback = HubDirectory.GuardedConnectAsync, ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    /// <summary>How long one call may take. Settable for tests only.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The loop does nothing while this is set. For tests only, which flush by hand at the moment they choose.</summary>
    internal bool Paused { get; set; }

    public override void Dispose()
    {
        _http.Dispose();
        base.Dispose();
    }

    /// <summary>How long a message waits after its <paramref name="attempts"/>-th failed try: 30 seconds, 2 minutes, 8, 32, then an hour at most.</summary>
    internal static TimeSpan Backoff(int attempts) => TimeSpan.FromSeconds(Math.Min(LongestWait.TotalSeconds, 30 * Math.Pow(4, Math.Clamp(attempts, 1, 6) - 1)));

    /// <summary>Drops what waited too long and sends what is due. Returns how many messages were sent. One run at a time.</summary>
    public async Task<int> FlushAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var now = _clock.GetUtcNow();
            var expired = await _db.ExecAsync(HubMessageStore.ExpireSql, ct, now, now - HubMessages.MaxAge);
            if (expired > 0) _log.LogWarning("HubMessages: {Count} messages waited longer than {Hours} hours and were dropped", expired, (int)HubMessages.MaxAge.TotalHours);
            var due = await _db.QueryAsync(HubMessageStore.DueSql, HubMessageStore.ReadRow, ct, now, BatchSize);
            if (due.Count == 0) return 0;
            var hub = await HeldAsync(ct);
            if (hub is null) return 0;                               // not connected, or the right was not given: the messages wait (a day at most)
            var sent = 0;
            foreach (var row in due)
            {
                var outcome = await SendAsync(hub, row.Message, ct);
                now = _clock.GetUtcNow();
                switch (outcome)
                {
                    case { Done: true }:
                        await _db.ExecAsync(HubMessageStore.DoneSql, ct, row.Id, outcome.Result, now);
                        _log.LogInformation("HubMessage {Id} ({Kind}): sent", row.Id, row.Message.Kind);
                        sent++;
                        break;
                    case { Wait: true }:
                        var until = now + Longer(Backoff(row.Attempts + 1), outcome.RetryAfter);
                        await _db.ExecAsync(HubMessageStore.RetrySql, ct, row.Id, outcome.Code, until, now);
                        await _db.ExecAsync(HubMessageStore.PauseSql, ct, until);
                        _log.LogInformation("HubMessage {Id} ({Kind}): not sent ({Code}), tried again later", row.Id, row.Message.Kind, outcome.Code);
                        return sent;
                    default:
                        await _db.ExecAsync(HubMessageStore.DropSql, ct, row.Id, outcome.Code, now);
                        _log.LogWarning("HubMessage {Id} ({Kind}): the hub refused it ({Code}), dropped", row.Id, row.Message.Kind, outcome.Code);
                        break;
                }
            }
            return sent;
        }
        finally { _one.Release(); }
    }

    private static TimeSpan Longer(TimeSpan backoff, TimeSpan? retryAfter) => retryAfter is { } r && r > backoff ? (r > LongestWait ? LongestWait : r) : backoff;

    /// <summary>Deletes what was sent or dropped a week ago.</summary>
    public Task PurgeAsync(CancellationToken ct) => _db.ExecAsync(HubMessageStore.PurgeSql, ct, _clock.GetUtcNow() - HubMessages.KeepSent);

    /// <summary>The connection to send through: the hub with its key, or null while the app does not hold the right (<see cref="HubMessages.Holds"/>).</summary>
    private async Task<HubConnection?> HeldAsync(CancellationToken ct)
    {
        var row = await _connections.FindHubAsync(ct);
        var hub = await _keys.GetAsync(ct);
        return HubMessages.Holds(row, hub) ? hub : null;
    }

    /// <summary>What one call came to: done (with the result to keep), wait (everything waits, <see cref="Code"/> says why), or a refusal (the message is dropped).</summary>
    private sealed record Outcome(bool Done, bool Wait, string Code, string? Result = null, TimeSpan? RetryAfter = null);

    private async Task<Outcome> SendAsync(HubConnection hub, HubMessage message, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, hub.CallUrl + "/api/apps/notify") { Content = new ByteArrayContent(BodyOf(message)) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)res.StatusCode;
            var body = await ReadCappedAsync(res, limit.Token);
            if (status is >= 200 and < 300) return new Outcome(true, false, "", ResultOf(body));
            var code = AiCodes.LogCode(ErrorCode(body));
            if (status is >= 300 and < 400) return new Outcome(false, true, "redirect");
            if (status == 429) return new Outcome(false, true, "rate_limited", RetryAfter: res.Headers.RetryAfter?.Delta);
            if (status >= 500) return new Outcome(false, true, code == "other" ? "hub_error" : code);
            return new Outcome(false, false, code == "other" ? "refused" : code);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }                  // the server stops: nothing is marked
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException) { return new Outcome(false, true, "unreachable"); }       // away, or our own time limit
    }

    private static byte[] BodyOf(HubMessage m)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("kind", m.Kind);
            w.WriteString("title", m.Title.Trim());
            w.WriteString("body", m.Body.Trim());
            if (m.Href is not null) w.WriteString("href", m.Href);
            w.WriteStartObject("audience");
            if (m.Audience.Person is { } person) w.WriteString("person", person); else w.WriteString("role", m.Audience.Role);
            w.WriteEndObject();
            if (m.Dedupe is not null) w.WriteString("dedupe", m.Dedupe);
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>The <c>error.code</c> of a refusal of the hub; its message is never read.</summary>
    private static string? ErrorCode(string? body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object
                && e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// What the hub said, reduced to <c>{"results":[{"person","delivered"}],"dropped"}</c>: a person's id as it came (short), <c>delivered</c> one of the six words or <c>other</c>, <c>dropped</c> a short word. Null when the answer is not
    /// that (the hub took the message all the same: it is done, and never sent twice).
    /// </summary>
    private static string? ResultOf(string? body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteStartArray("results");
                if (doc.RootElement.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                    foreach (var item in results.EnumerateArray().Take(HubAudience.MaxPerson))
                    {
                        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("person", out var p) || p.ValueKind != JsonValueKind.String || p.GetString() is not { Length: > 0 and <= HubAudience.MaxPerson } person) continue;
                        var delivered = item.TryGetProperty("delivered", out var d) && d.ValueKind == JsonValueKind.String && Delivered.Contains(d.GetString()) ? d.GetString()! : "other";
                        w.WriteStartObject(); w.WriteString("person", person); w.WriteString("delivered", delivered); w.WriteEndObject();
                    }
                w.WriteEndArray();
                if (doc.RootElement.TryGetProperty("dropped", out var dropped) && dropped.ValueKind == JsonValueKind.String) w.WriteString("dropped", AiCodes.LogCode(dropped.GetString()));
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The body as text, or null when it is longer than the cap (read with the limit, not after it).</summary>
    private static async Task<string?> ReadCappedAsync(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.Content.Headers.ContentLength > MaxAnswerBytes) return null;
        await using var s = await res.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        int n;
        while ((n = await s.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > MaxAnswerBytes) return null;
            ms.Write(buffer, 0, n);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>The loop of a host: look at the outbox every <see cref="Period"/>, and clear away what is a week old once an hour. A failing run is logged by its type only and tried again.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);
        var purged = DateTimeOffset.MinValue;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (Paused) continue;
                try
                {
                    await FlushAsync(stoppingToken);
                    if (_clock.GetUtcNow() - purged > TimeSpan.FromHours(1)) { await PurgeAsync(stoppingToken); purged = _clock.GetUtcNow(); }
                }
                catch (Exception e) when (e is not OperationCanceledException) { _log.LogWarning("The outbox of hub messages could not be worked ({Type}); it is tried again.", e.GetType().Name); }
            }
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
