namespace DockerApp;

/// <summary>Looks at the shared server's app databases every 30 seconds and keeps <see cref="DatabaseSnapshot"/> fresh. Reads only.</summary>
public sealed class DatabaseWatcher(DatabaseSnapshot snapshot, ILogger<DatabaseWatcher> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await snapshot.RefreshAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogWarning(e, "Looking at the shared databases failed"); }
            try { await Task.Delay(Every, stop); }
            catch (OperationCanceledException) { return; }
        }
    }
}
