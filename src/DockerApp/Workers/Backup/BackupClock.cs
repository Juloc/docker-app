using Base.Service;
using Base.Web;

namespace DockerApp.Backup;

/// <summary>
/// The clock of the machine backup (decision 188): the daily set at <c>DOCKER_BACKUP_AT</c> (default 03:30, in the installation's time zone) and the test restore once a week. A look is <see cref="TickAsync"/>, which the tests call with a clock of their own.
/// A daily set that was due while the app was down is made up when the app is back within <see cref="BackupRules.CatchUp"/>; never twice for one due moment. Only a run that ended ok counts: a failed one is tried again, at most every <see cref="BackupRules.RetryEvery"/> inside that window, except one that ended with <c>backup_space</c> (<see cref="BackupRules.RetryHelps"/>: room does not come back within the hour; a person can still press "Back up now"). A retry does not wake the NAS that refused the earlier try (<see cref="BackupRules.SkipNas"/>), and since the set goes to the NAS only, such a retry is not started at all.
/// </summary>
public sealed class BackupClock(BackupDesk desk, BackupTestDesk tests, BackupStore store, BackupTemp temp, JobRuns runs, Zones zones, IConfiguration configuration, TimeProvider time)
{
    public static readonly TimeSpan TestEvery = TimeSpan.FromDays(7);

    public TimeOnly At => BackupRules.At(configuration["DOCKER_BACKUP_AT"]);

    public DateTimeOffset Next => BackupRules.NextDue(time.GetUtcNow(), zones.Default, At);

    /// <summary>Runs that stood at "running" when the app stopped did not end, and what a kill left in the private temp folder is removed (called once at the start).</summary>
    public async Task SettleAsync()
    {
        temp.Sweep();
        await store.SettleRunsAsync(time.GetUtcNow(), CancellationToken.None);
        await runs.MarkInterruptedAsync();
    }

    /// <summary>One look: the daily set when it is due, then the weekly test when it is due. Returns what it started, for the tests.</summary>
    public async Task<IReadOnlyList<string>> TickAsync(CancellationToken ct)
    {
        var did = new List<string>();
        var now = time.GetUtcNow();
        var due = BackupRules.LastDue(now, zones.Default, At);
        if (now - due < BackupRules.CatchUp && !await store.AnyGoodSinceAsync(BackupRules.KindDaily, due, ct)
            && (await store.LastStartSinceAsync(BackupRules.KindDaily, due, ct)) is var tried && (tried is null || now - tried.Value >= BackupRules.RetryEvery && BackupRules.RetryHelps(await store.LastErrorSinceAsync(BackupRules.KindDaily, due, ct))
                && !BackupRules.SkipNas(true, (await store.NasTargetAsync(ct))?.LastCode))          // the set goes to the NAS only: a retry the NAS would refuse for its hours or its cap is not started
            && desk.TryStart(BackupRules.KindDaily, BackupDesk.Scheduled, out _)) did.Add("daily");
        if (!desk.Busy && await store.LastGoodAsync(ct) is not null && (await store.TestsAsync(1, ct)).FirstOrDefault() is var last && (last is null || now - last.RunAt >= TestEvery) && await tests.RunAsync(ct) is not null) did.Add("test");
        return did;
    }
}

/// <summary>The hosted part of <see cref="BackupClock"/>: a look every minute, the first one a little after the start. A fault of one look is logged and the next minute goes on.</summary>
public sealed class BackupWatcher(BackupClock clock, RestoreDesk restore, ILogger<BackupWatcher> log) : BackgroundService
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(60), Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            try { await restore.NoticeInterruptedAsync(CancellationToken.None); }          // before the runs that stood at "running" are ended: it reads them
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The restores that the last stop interrupted could not be looked at"); }
            try { await clock.SettleAsync(); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The backup runs that the last stop interrupted could not be settled"); }
            await Task.Delay(First, stopping);
            while (!stopping.IsCancellationRequested)
            {
                try { await clock.TickAsync(stopping); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "A look of the machine backup failed"); }
                await Task.Delay(Every, stopping);
            }
        }
        catch (OperationCanceledException) { }
    }
}
