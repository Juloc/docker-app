namespace DockerApp;

/// <summary>
/// Looks at the load: every 5 seconds while somebody has looked at a page in the last ten minutes, every minute otherwise (so the ten minutes of the small chart are there when a page is opened). Each round also judges the disk (the message "disk nearly full", decision 207): read on its own, so a Docker that does not answer on a full disk does not hide it.
/// </summary>
public sealed class LoadWatcher(LoadSnapshot snapshot, DockerApp.Docker.DockerAccess docker, DockerApp.Events.Notices notices, ILogger<LoadWatcher> log) : BackgroundService
{
    public static readonly TimeSpan Watched = TimeSpan.FromSeconds(5), Idle = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await snapshot.RefreshAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogWarning(e, "Looking at the load failed"); }
            try { var (total, free) = docker.Disk(); await notices.DiskAsync(total, free, stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogWarning(e, "Looking at the disk failed"); }
            try { await snapshot.WaitAsync(snapshot.Watched ? Watched : Idle, stop); }
            catch (OperationCanceledException) { return; }
        }
    }
}
