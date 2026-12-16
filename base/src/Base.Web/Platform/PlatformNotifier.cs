using System.Net.Http.Headers;
using System.Text.Json;
using Base.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Web;

/// <summary>
/// Tells the hosting platform what the app tells people through the hub (decision 782, CONTRACT-05): while <c>MATOS_NOTIFY_URL</c> and <c>MATOS_NOTIFY_TOKEN</c> are set, every message of the outbox of <see cref="HubMessages"/> (<c>hub_messages</c>) is ALSO posted there, in the background,
/// with <c>Authorization: Bearer &lt;token&gt;</c> and <c>{title, text, severity, link, key, audience, to}</c>. The messages exist exactly when the write that queued them committed, so this follows the table: it remembers the newest id it has seen (in memory; at start it begins after the newest one that is there, so a restart never repeats
/// old news) and posts the new ones, oldest first, a few seconds after they were written, so a message whose transaction was still open is not skipped.
/// It is a copy and never a promise: a failure, a 429 or no answer in time drops that message, never breaks the app, never touches the outbox, and is told ONCE in the log (a code, never a text, a title, a key or an address); a success after it is told once too. It never follows a redirect and never reaches a link-local address.
/// </summary>
public sealed class PlatformNotifier : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(5), Settle = TimeSpan.FromSeconds(3), Timeout = TimeSpan.FromSeconds(10);
    public const int BatchSize = 20, MaxTitle = 200, MaxText = 2000;

    private readonly NpgsqlDataSource _db;
    private readonly PlatformEnv _env;
    private readonly TimeProvider _clock;
    private readonly ILogger<PlatformNotifier> _log;
    private readonly ErrorBuffer? _errors;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _one = new(1, 1);
    private long _seen = -1;
    private bool _told;

    public PlatformNotifier(NpgsqlDataSource db, PlatformEnv env, TimeProvider clock, ILogger<PlatformNotifier> log, HttpMessageHandler? handler = null, ErrorBuffer? errors = null)
    {
        (_db, _env, _clock, _log, _errors) = (db, env, clock, log, errors);
        if (handler is null)
        {
            var own = HubDirectory.CreateHandler();         // no redirect, no proxy, never a link-local address
            own.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
            handler = own;
        }
        _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    /// <summary>For tests only: the loop does nothing while this is set, and a test posts by hand with <see cref="PostNewAsync"/>.</summary>
    internal bool Paused { get; set; }

    /// <summary>For tests only: how long a message waits before it is posted (zero posts at once).</summary>
    internal TimeSpan SettleTime { get; set; } = Settle;

    public override void Dispose()
    {
        _http.Dispose();
        base.Dispose();
    }

    /// <summary>The severity the platform shows for a kind of message: by the words of the kind (<c>crash</c>, <c>error</c>, <c>fail</c>, <c>down</c> are errors; <c>warn</c> a warning; <c>done</c>, <c>ok</c>, <c>success</c> a success), else info.</summary>
    internal static string SeverityOf(string kind)
    {
        var k = kind.ToLowerInvariant();
        if (new[] { "crash", "error", "fail", "down", "denied" }.Any(k.Contains)) return "error";
        if (new[] { "warn", "limit", "quota", "expire" }.Any(k.Contains)) return "warning";
        if (new[] { "done", "success", "finished", "ok", "ready", "up" }.Any(w => k.Split('.', '_', '-').Contains(w))) return "success";
        return "info";
    }

    /// <summary>The body for the platform. An audience of a person goes as <c>person</c> with the hub's id of them in <c>to</c>; the role <c>admin</c> as <c>admins</c>; any other role as <c>everyone</c> (the platform knows no roles of the app).</summary>
    internal static byte[] BodyOf(HubMessage m)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("title", Cut(m.Title.Trim(), MaxTitle));
            w.WriteString("text", Cut(m.Body.Trim(), MaxText));
            w.WriteString("severity", SeverityOf(m.Kind));
            if (m.Href is not null) w.WriteString("link", m.Href);
            if (m.Dedupe is not null) w.WriteString("key", m.Dedupe);
            if (m.Audience.Person is { } person) { w.WriteString("audience", "person"); w.WriteString("to", person); }
            else w.WriteString("audience", m.Audience.Role == Base.Service.Permissions.AdminRole ? "admins" : "everyone");
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>Posts the messages that are new since the last look (a failure drops that message and is told once). Returns how many were accepted. One run at a time.</summary>
    public async Task<int> PostNewAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            if (_seen < 0) { _seen = await _db.ScalarAsync<long>("select coalesce(max(id), 0) from hub_messages", ct); return 0; }
            var rows = await _db.QueryAsync(NewSql, HubMessageStore.ReadRow, ct, _seen, _clock.GetUtcNow() - SettleTime, BatchSize);
            var accepted = 0;
            foreach (var row in rows)
            {
                _seen = row.Id;
                if (await PostAsync(row.Message, ct)) accepted++;
            }
            return accepted;
        }
        finally { _one.Release(); }
    }

    private const string NewSql = """
        select id, kind, title, body, href, audience_person, audience_role, dedupe, attempts from hub_messages
        where id > $1 and created_at <= $2 order by id limit $3
        """;

    private async Task<bool> PostAsync(HubMessage message, CancellationToken ct)
    {
        string code;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, _env.NotifyUrl) { Content = new ByteArrayContent(BodyOf(message)) };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _env.NotifyToken);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Timeout);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)res.StatusCode;
            if (status is >= 200 and < 300) { Told(null); return true; }
            code = status == 429 ? "rate_limited" : status >= 500 ? "platform_error" : status is >= 300 and < 400 ? "redirect" : "refused";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }                       // the server stops
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException) { code = "unreachable"; }
        Told(code);
        return false;
    }

    /// <summary>Says a failure ONCE until the platform answers again, and the recovery once.</summary>
    private void Told(string? code)
    {
        if (code is not null && !_told) { _told = true; _log.LogWarning("The platform did not take a message ({Code}); a message it does not take is dropped, and this is said once until it does.", code); }
        else if (code is null && _told) { _told = false; _log.LogInformation("The platform takes messages again."); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (Paused) continue;
                try { await PostNewAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { _log.LogWarning("The platform's messages could not be worked ({Type}); they are tried again.", e.GetType().Name); _errors?.Worker(nameof(PlatformNotifier), e); }
            }
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
