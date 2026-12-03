namespace DockerApp;

/// <summary>
/// Looks at the load through the filter: every 5 seconds while somebody has looked at a page in the last ten minutes, every minute otherwise (so the ten minutes of the small chart are there when a page is opened). Nothing is written anywhere.
/// </summary>
public sealed class LoadWatcher(LoadSnapshot snapshot, ILogger<LoadWatcher> log) : BackgroundService
{
    public static readonly TimeSpan Watched = TimeSpan.FromSeconds(5), Idle = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await snapshot.RefreshAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogWarning(e, "Looking at the load failed"); }
            try { await Task.Delay(snapshot.Watched ? Watched : Idle, stop); }
            catch (OperationCanceledException) { return; }
        }
    }
}
