using System.Threading.Channels;
using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp.Events;

/// <summary>The pauses of the follower: the first wait after a lost stream, the longest, and how long a stream must have lasted to count as healthy (then the wait starts again at the first). Tests make them short.</summary>
public sealed record EventTiming(TimeSpan First, TimeSpan Longest, TimeSpan Healthy, TimeSpan FlushEvery)
{
    public static readonly EventTiming Default = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(30));
}

/// <summary>
/// Follows the engine's events (slice 7, decision 75) and hands them one by one to the <see cref="EventProcessor"/>. The stream starts at the moment the app starts (what happened before is not an alarm); after a lost stream it starts again where it stopped
/// (<c>since</c> is the last moment seen; the events of that one second that were already handled are skipped), with a wait that doubles from one second to a minute and starts again after a stream that lasted a minute. The engine's side is read on one task and the
/// events are handled on another through a bounded queue (1000, the oldest goes when it is full), so a slow database never stops the socket. The API version is the engine client's pin; the line reader is bounded.
/// </summary>
public sealed class EventFollower(DockerEngine engine, EventProcessor processor, EventTiming timing, TimeProvider time, ILogger<EventFollower> log)
{
    public const int Queue = 1000;
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(5);

    /// <summary>How many times the stream was opened (tests wait for it).</summary>
    public int Connections => _connections;
    private int _connections;

    public async Task RunAsync(CancellationToken ct)
    {
        var started = time.GetUtcNow();
        var since = started;
        var handled = new Dictionary<string, int>();            // the events of the last second seen, by what they are: a stream that starts at that second again repeats them, and they are not counted twice
        var queue = Channel.CreateBounded<EngineEvent>(new BoundedChannelOptions(Queue) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        var consumer = Task.Run(async () =>
        {
            await foreach (var e in queue.Reader.ReadAllAsync(ct)) await processor.HandleAsync(e, ct);
        }, ct);
        var wait = timing.First;
        var failures = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var opened = time.GetUtcNow();
                Interlocked.Increment(ref _connections);
                var repeats = new Dictionary<string, int>(handled);
                var reply = await engine.StreamEventsAsync(since, e =>
                {
                    if (e.At < started - Slack) return;
                    if (e.At > since) { since = e.At; handled.Clear(); repeats.Clear(); }
                    var key = e.Action + "/" + e.Id + "/" + e.At.ToUnixTimeSeconds();
                    if (repeats.TryGetValue(key, out var again) && again > 0) { repeats[key] = again - 1; return; }      // the engine says it a second time after a new start
                    handled[key] = handled.GetValueOrDefault(key) + 1;
                    queue.Writer.TryWrite(e);
                }, ct);
                if (ct.IsCancellationRequested) break;
                if (time.GetUtcNow() - opened >= timing.Healthy) { wait = timing.First; failures = 0; }
                else wait = failures == 0 ? timing.First : TimeSpan.FromTicks(Math.Min(timing.Longest.Ticks, wait.Ticks * 2));
                if (failures++ % 10 == 0) log.LogWarning("The stream of Docker's events ended ({Code}); it starts again in {Seconds} s", reply.Code, (int)wait.TotalSeconds);
                await Task.Delay(wait, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            queue.Writer.TryComplete();
            try { await consumer; } catch (OperationCanceledException) { }
        }
    }
}
