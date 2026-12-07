using DockerApp.Updates;

namespace DockerApp;

/// <summary>The update window's clock (slice 6, decision 74): a look every minute, the first one a little after the start. The work is <see cref="UpdateRunner.TickAsync"/>, which the tests call with a clock of their own; a fault of one look is logged and the next minute goes on.</summary>
public sealed class UpdateWindow(UpdateRunner runner, ILogger<UpdateWindow> log) : BackgroundService
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(90), Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            await Task.Delay(First, stopping);
            while (!stopping.IsCancellationRequested)
            {
                try { await runner.TickAsync(stopping); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "A look of the update window failed"); }
                await Task.Delay(Every, stopping);
            }
        }
        catch (OperationCanceledException) { }
    }
}
