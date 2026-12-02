namespace DockerApp;

/// <summary>Looks at the machine every 20 seconds through the filter and keeps <see cref="MachineSnapshot"/> fresh (so a page never waits for Docker). Nothing is written anywhere.</summary>
public sealed class MachineWatcher(MachineSnapshot snapshot, ILogger<MachineWatcher> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(20);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await snapshot.RefreshAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogWarning(e, "Looking at the machine failed"); }
            try { await Task.Delay(Every, stop); }
            catch (OperationCanceledException) { return; }
        }
    }
}
