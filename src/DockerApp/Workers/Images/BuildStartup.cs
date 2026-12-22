namespace DockerApp.Images;

/// <summary>At the start of the app (decision 208): builds that a gone process left are marked interrupted before the first request; their containers and images are removed beside it.</summary>
public sealed class BuildStartup(BuildDesk desk, ILogger<BuildStartup> log) : BackgroundService
{
    private IReadOnlyList<long> _left = [];

    public override async Task StartAsync(CancellationToken ct)
    {
        try { _left = await desk.MarkInterruptedAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The builds left running could not be marked"); }
        await base.StartAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await desk.SweepAsync(_left, stoppingToken); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The leftovers of an interrupted build could not be removed"); }
    }
}
