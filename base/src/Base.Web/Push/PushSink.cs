using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using Base.Accounts;
using Base.Service;
using Base.Web.Desk;
using Base.Web.Notifications;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Web.Push;

/// <summary>What is sent to the phones of a person: the encrypted-to-be payload and the urgency the level of the notification stands for.</summary>
public sealed record PushJob(Guid Person, byte[] Payload, string Urgency);

/// <summary>
/// The payload of a push (decision 403): a small JSON the service worker turns into a notification: <c>{"v":1,"t":title,"b":body,"u":path,"g":tag}</c>, and <c>"a":id</c> when the message is about another app (decision 1089: an id the worker makes the icon address from, never an address). The title and the body are what the notification holds, cut short (the phone shows a
/// line or two; the whole is in the bell); <c>u</c> is only a path of THIS server (a link to another origin is left out, the worker would not open it); <c>g</c> is the tag that makes a newer message of the same notification replace the older. The whole
/// stays below <see cref="WebPush.MaxPayload"/> bytes: the text is cut until it fits.
/// </summary>
public static class PushPayload
{
    public const int TitleMax = 100, BodyMax = 300;
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };      // UTF-8 as it is: \u escapes would make three bytes six

    public static byte[] Build(string title, string body, string? link, string tag, string? iconApp = null)
    {
        var a = iconApp is not null && DeskPaths.IsIconId(iconApp) ? iconApp : null;
        var path = RequestChecks.LocalOrNull(link);
        var t = Cut(title, TitleMax);
        var b = Cut(body, BodyMax);
        while (true)
        {
            object message = a is null ? new { v = 1, t, b, u = path, g = tag } : new { v = 1, t, b, u = path, g = tag, a };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Options);
            if (bytes.Length <= WebPush.MaxPayload) return bytes;
            if (b.Length > 0) b = b[..(b.Length / 2)];
            else if (t.Length > 1) t = t[..(t.Length / 2)];
            else throw new ArgumentException("The payload does not fit.");
        }
    }

    /// <summary>
    /// Urgency of the push service (RFC 8030): every notification is for a person and is shown at once, so it is always "high" (decision 1094). With "low" or "normal" a phone that sleeps keeps it back until it is charged, unlocked or the
    /// app is opened, and a reminder comes too late. What must not disturb is held by the person's quiet hours, never by the push service.
    /// </summary>
    public const string Urgency = "high";

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

/// <summary>
/// The phone's push as a sink of the notifications (decision 399 and 403, SHELL-05): when a notification is stored, a job for the person's devices is put on a bounded queue and the call returns at once, so the write that told the person is never
/// held up by a push service. It only queues; the worker reads the devices, encrypts and sends (<see cref="PushDispatcher"/>). Without the address of the app (the setting <c>site.address</c>) there is no push, so nothing is queued.
/// </summary>
public sealed class PushSink(PushDispatcher dispatcher, PasskeySite site) : INotificationSink
{
    public ValueTask SentAsync(NotificationSent sent, CancellationToken ct)
    {
        if (!site.Available) return ValueTask.CompletedTask;
        if (sent.HeldUntil is not null) return ValueTask.CompletedTask;      // the person's quiet hours (decision 783): the summary of the window's end tells it, the bell has it already
        var n = sent.Row;
        dispatcher.Enqueue(new PushJob(sent.Person, PushPayload.Build(n.Title, n.Body, n.Link, "n" + n.Id, sent.IconApp), PushPayload.Urgency));
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The queue and the sending of the push, in the background (decision 403): a bounded queue (the oldest job is dropped when it is full), at most <see cref="Parallel"/> persons being sent to at once, at most <see cref="PerPersonPerHour"/>
/// messages per person and hour (more are not sent; they stand in the bell all the same). Every job has its own time limits (<see cref="PushSender"/>) and a failing job is logged and goes no further: it never reaches the write that queued it.
/// </summary>
public sealed class PushDispatcher
{
    public const int QueueSize = 256, Parallel = 4, PerPersonPerHour = 60;

    private readonly PushSender _sender;
    private readonly TimeProvider _time;
    private readonly ILogger<PushDispatcher> _log;
    private readonly Channel<PushJob> _jobs;
    private readonly ConcurrentDictionary<Guid, (long Hour, int Count)> _hours = new();
    private int _pending;

    public PushDispatcher(PushSender sender, TimeProvider time, ILogger<PushDispatcher> log)
    {
        _sender = sender; _time = time; _log = log;
        _jobs = Channel.CreateBounded<PushJob>(new BoundedChannelOptions(QueueSize) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }, _ => Interlocked.Decrement(ref _pending));
    }

    public void Enqueue(PushJob job)
    {
        Interlocked.Increment(ref _pending);
        _jobs.Writer.TryWrite(job);
    }

    /// <summary>Reads the queue until the server stops. Run by <see cref="PushWorker"/>.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        using var gate = new SemaphoreSlim(Parallel);
        try
        {
            await foreach (var job in _jobs.Reader.ReadAllAsync(stop))
            {
                await gate.WaitAsync(stop);
                _ = Task.Run(async () =>
                {
                    try { await DeliverAsync(job, stop); }
                    finally { gate.Release(); Interlocked.Decrement(ref _pending); }
                }, CancellationToken.None);
            }
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }

    private async Task DeliverAsync(PushJob job, CancellationToken stop)
    {
        try
        {
            if (!Allow(job.Person)) { _log.LogInformation("Push: the hourly limit of a person is reached, the message stays in the bell only"); return; }
            await _sender.SendAsync(job.Person, job.Payload, job.Urgency, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* the server stops */ }
        catch (Exception e) { _log.LogWarning(e, "Push: a message could not be delivered"); }
    }

    private bool Allow(Guid person)
    {
        var hour = _time.GetUtcNow().ToUnixTimeSeconds() / 3600;
        if (_hours.Count > 5000) foreach (var (k, v) in _hours) if (v.Hour < hour) _hours.TryRemove(k, out _);
        var entry = _hours.AddOrUpdate(person, (hour, 1), (_, old) => old.Hour == hour ? (hour, old.Count + 1) : (hour, 1));
        return entry.Count <= PerPersonPerHour;
    }

    /// <summary>Waits until everything queued so far has been delivered or dropped (for tests; the server never waits for it).</summary>
    public async Task IdleAsync(TimeSpan timeout)
    {
        for (var waited = TimeSpan.Zero; Volatile.Read(ref _pending) > 0; waited += TimeSpan.FromMilliseconds(10))
        {
            if (waited > timeout) throw new TimeoutException("The push queue did not run empty.");
            await Task.Delay(10);
        }
    }
}

/// <summary>Runs the <see cref="PushDispatcher"/> for the life of the server.</summary>
internal sealed class PushWorker(PushDispatcher dispatcher) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => dispatcher.RunAsync(stoppingToken);
}
