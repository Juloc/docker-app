using DockerApp.Events;

namespace DockerApp;

/// <summary>
/// The two long jobs of the events (slice 7, decision 75): the follower of the engine's event stream, and the flush of the outbox every half minute (with no sender connected the flush only drops what is too old). The work is in
/// <see cref="EventFollower"/> and <see cref="OutboxFlusher"/>, which the tests run on their own; a fault in one is logged and does not stop the other.
/// </summary>
public sealed class EventWatcher(EventFollower follower, OutboxFlusher flusher, EventTiming timing, ILogger<EventWatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        var flush = Task.Run(async () =>
        {
            try
            {
                while (!stopping.IsCancellationRequested)
                {
                    await Task.Delay(timing.FlushEvery, stopping);
                    await flusher.FlushAsync(stopping);
                }
            }
            catch (OperationCanceledException) { }
        }, stopping);
        try { await follower.RunAsync(stopping); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The follower of Docker's events stopped"); }
        try { await flush; } catch (OperationCanceledException) { }
    }
}
