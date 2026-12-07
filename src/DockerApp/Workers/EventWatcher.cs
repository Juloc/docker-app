using DockerApp.Events;

namespace DockerApp;

/// <summary>
/// The long job of the events (slice 7, decision 75): the follower of the engine's event stream. The work is in <see cref="EventFollower"/>, which the tests run on their own; a fault of it is logged. The messages to people are
/// the base's (<c>HubMessages</c>, decision 78): an event queues its message in its own write and the base sends it.
/// </summary>
public sealed class EventWatcher(EventFollower follower, ILogger<EventWatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try { await follower.RunAsync(stopping); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The follower of Docker's events stopped"); }
    }
}
