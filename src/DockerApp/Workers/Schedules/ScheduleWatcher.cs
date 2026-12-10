using DockerApp.Schedules;

namespace DockerApp;

/// <summary>The clock of the schedules (decision 91): a look every minute, the first one a little after the start (the machine is read by then). The work is <see cref="ScheduleDesk.TickAsync"/>, which the tests call with a clock of their own; a fault of one look is logged and the next minute goes on. A run that was due while the app was down is made up by that look when it is at most an hour late.</summary>
public sealed class ScheduleWatcher(ScheduleDesk desk, ILogger<ScheduleWatcher> log) : BackgroundService
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(45), Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            try { await desk.SettleAsync(); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The runs that the last stop interrupted could not be settled"); }
            await Task.Delay(First, stopping);
            while (!stopping.IsCancellationRequested)
            {
                try { await desk.TickAsync(stopping); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "A look of the schedules failed"); }
                await Task.Delay(Every, stopping);
            }
        }
        catch (OperationCanceledException) { }
    }
}
