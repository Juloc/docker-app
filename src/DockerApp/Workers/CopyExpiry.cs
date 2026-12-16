using DockerApp.Copies;

namespace DockerApp;

/// <summary>Removes the copies whose time is over (decision 62: seven days): shortly after the start and then every hour. The work is <see cref="StorageDesk.RemoveExpiredAsync"/>, which a test calls directly.</summary>
public sealed class CopyExpiry(StorageDesk storage, PointDesk points, ILogger<CopyExpiry> log) : BackgroundService
{
    private static readonly TimeSpan First = TimeSpan.FromMinutes(2), Every = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            await Task.Delay(First, stopping);
            while (!stopping.IsCancellationRequested)
            {
                var removed = await storage.RemoveExpiredAsync(stopping) + await points.RemoveExpiredAsync(stopping);
                if (removed > 0) log.LogInformation("{Count} copies whose time was over were removed", removed);
                await Task.Delay(Every, stopping);
            }
        }
        catch (OperationCanceledException) { }
    }
}
