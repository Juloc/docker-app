using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>The housekeeping of <see cref="JobRuns"/> (decision 785): at the start and then every day it removes ended runs older than 30 days, keeping the newest 200, and ends the runs whose gap nobody came back to. A fault is logged and tried again at the next round.</summary>
/// <param name="every">The time between two rounds (a day; a test shortens it).</param>
public sealed class JobRunsWorker(JobRuns runs, ILogger<JobRunsWorker> log, TimeSpan? every = null, ErrorBuffer? errors = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(every ?? TimeSpan.FromDays(1));
        try
        {
            do
            {
                try
                {
                    await runs.ExpireStaleGapsAsync(stoppingToken);
                    var removed = await runs.CleanupAsync(stoppingToken);
                    if (removed > 0) log.LogInformation("The housekeeping of the job runs removed {Count} old run(s).", removed);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "The housekeeping of the job runs failed; it is tried again at the next round."); errors?.Worker(nameof(JobRunsWorker), e); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
