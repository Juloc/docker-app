using DockerApp.Deploy;

namespace DockerApp;

/// <summary>
/// Once at start, after the migrations (decision 185): the core projects that run on the machine and that the app does not know yet (julos, docker-app, caddy, db) are taken over as core stacks, with no redeploy. Docker may not
/// answer in the first moments, so the look is tried a few times; a fault is logged and never stops the app.
/// </summary>
public sealed class StartAdopter(DriftDesk drift, ILogger<StartAdopter> log) : BackgroundService
{
    public static TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var adopted = await drift.AdoptAtStartAsync(stopping);
                if (adopted.Count > 0) log.LogInformation("Took over at start: {Names}", string.Join(", ", adopted));
                if (adopted.Count > 0 || attempt == 2) return;
                await Task.Delay(Wait, stopping);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { log.LogError(e, "The take-over at start failed"); }
    }
}
