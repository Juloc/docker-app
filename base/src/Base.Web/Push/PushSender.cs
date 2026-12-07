using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Base.Accounts;
using Microsoft.Extensions.Logging;

namespace Base.Web.Push;

/// <summary>The one HTTP client the push is sent with. A wrapper so a test can put in a client with a fake push service (a message handler) and never touch the network; the real one is <see cref="Create"/>.</summary>
public sealed class PushHttp(HttpClient client)
{
    public HttpClient Client { get; } = client;

    /// <summary>
    /// The client of the real push: no redirect, no proxy, a short time to connect, and the address of the endpoint is looked up and checked HERE, in the connect, not before: so a name cannot point at a private address between the check and the
    /// connection (SEC-01). Only public addresses are connected to (<see cref="PushEndpoint.IsPublic"/>).
    /// </summary>
    public static PushHttp Create() => new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = async (ctx, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct).ConfigureAwait(false);
            var ok = addresses.Where(PushEndpoint.IsPublic).ToArray();
            if (ok.Length == 0) throw new HttpRequestException("The push endpoint does not lead to the internet.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(ok, ctx.DnsEndPoint.Port, ct).ConfigureAwait(false); return new NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        },
    }, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("BaseApp", null) } } });
}

/// <summary>What was done with one message: how many devices took it, how many failed, how many were dead (and removed), and how many the person has.</summary>
public sealed record PushOutcome(int Sent, int Failed, int Removed, int Devices);

/// <summary>
/// Delivers one encrypted message to every device of one person (decision 403): encrypts for the device (RFC 8291), signs with the VAPID key of the app and posts to the endpoint of the subscription. An attempt has a time limit of
/// <see cref="Timeout"/>; a fault of the push service (5xx, 429, no answer) is tried again at most twice, a fault of the request itself (400, 401, 403, 413) not at all; <b>404 and 410 mean the subscription is dead, and it is removed</b>.
/// Only endpoints that <see cref="PushEndpoint.Parse"/> accepts are called (the check also runs here, not only when the device was stored). Nothing here throws for a failing device: the outcome tells.
/// </summary>
public sealed class PushSender(PushStore store, PushHttp http, PasskeySite site, TimeProvider time, ILogger<PushSender> log)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    public const int Attempts = 3;                           // the first and at most two more
    public const int TtlSeconds = 43200;                     // the push service keeps a message for a phone that is off for 12 hours, then drops it

    /// <summary>Only for tests: the time to wait before another attempt (otherwise 1 and then 3 seconds).</summary>
    internal Func<int, CancellationToken, Task> Wait { get; init; } = (attempt, ct) => Task.Delay(TimeSpan.FromSeconds(attempt == 1 ? 1 : 3), ct);

    /// <summary>The sender of the VAPID identity: the address of the app (https) from the setting <c>site.address</c>, else a neutral value. The push service may use it to get in touch (RFC 8292).</summary>
    public string Subject => site.Where is { } w && w.Origin.StartsWith("https://", StringComparison.Ordinal) ? w.Origin : "mailto:push@localhost.example";

    public async Task<PushOutcome> SendAsync(Guid person, byte[] payload, string urgency, CancellationToken ct)
    {
        var subs = await store.SubscriptionsAsync(person, ct);
        if (subs.Count == 0) return new(0, 0, 0, 0);
        var vapid = await store.VapidAsync(ct);
        int sent = 0, failed = 0, removed = 0;
        foreach (var sub in subs)
        {
            switch (await SendOneAsync(sub, payload, urgency, vapid, ct))
            {
                case Result.Ok: sent++; await store.MarkOkAsync(person, sub.Id, time.GetUtcNow(), ct); break;
                case Result.Gone: removed++; await store.RemoveDeadAsync(person, sub.Id, ct); break;
                default: failed++; break;
            }
        }
        return new(sent, failed, removed, subs.Count);
    }

    private enum Result { Ok, Gone, Failed }

    private async Task<Result> SendOneAsync(PushSubscription sub, byte[] payload, string urgency, (byte[] Private, byte[] Public) vapid, CancellationToken ct)
    {
        var endpoint = PushEndpoint.Parse(sub.Endpoint);
        if (endpoint is null) { log.LogWarning("Push: the endpoint of a subscription is not allowed, it is removed"); return Result.Gone; }
        byte[] body;
        try { body = WebPush.Encrypt(payload, sub.P256dh, sub.Auth); }
        catch (ArgumentException) { log.LogWarning("Push: the keys of a subscription are not valid, it is removed"); return Result.Gone; }

        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new ByteArrayContent(body) };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            req.Content.Headers.ContentEncoding.Add("aes128gcm");
            req.Headers.TryAddWithoutValidation("Authorization", WebPush.VapidHeader(vapid.Private, vapid.Public, endpoint, Subject, time.GetUtcNow()));
            req.Headers.TryAddWithoutValidation("TTL", TtlSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            req.Headers.TryAddWithoutValidation("Urgency", urgency);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(Timeout);
                using var res = await http.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                var code = (int)res.StatusCode;
                if (code is >= 200 and < 300) return Result.Ok;
                if (code is 404 or 410) return Result.Gone;
                log.LogInformation("Push: the service answers {Status} (attempt {Attempt})", code, attempt);
                if (code != 429 && code < 500) return Result.Failed;              // a fault of the request itself (400, 401, 403, 413): once more does not help
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                log.LogInformation("Push: no answer of the service (attempt {Attempt}, {Type})", attempt, e.GetType().Name);
            }
            if (attempt < Attempts) await Wait(attempt, ct).ConfigureAwait(false);
        }
        return Result.Failed;
    }
}
