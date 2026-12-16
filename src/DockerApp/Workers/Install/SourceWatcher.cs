namespace DockerApp.Install;

/// <summary>The daily look at the sources of apps (decision 182): the first one a few minutes after the start, then one an hour; a source is fetched when its last fetch is a day old. A fault is logged and the next look goes on.</summary>
public sealed class SourceWatcher(SourceDesk desk, ILogger<SourceWatcher> log) : BackgroundService
{
    private static readonly TimeSpan First = TimeSpan.FromMinutes(3), Look = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            await Task.Delay(First, stopping);
            while (!stopping.IsCancellationRequested)
            {
                try { await desk.FetchDueAsync(stopping); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "A look at the sources of apps failed"); }
                await Task.Delay(Look, stopping);
            }
        }
        catch (OperationCanceledException) { }
    }
}
