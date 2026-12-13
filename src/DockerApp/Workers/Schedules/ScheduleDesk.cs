using Base.Data;
using Base.Service;
using Base.Web;
using DockerApp.Actions;
using DockerApp.Cleanup;
using DockerApp.Events;
using DockerApp.History;
using DockerApp.Stacks;
using DockerApp.Updates;
using Npgsql;

namespace DockerApp.Schedules;

/// <summary>
/// Does the work of one schedule (decision 91), by the jobs the app already has and by nothing new: a clean-up of unused images (never a volume, never a container), the check for updates, a restart of one stack or one container, and the update of one stack by
/// the update path with its copy, its guard and its way back (<see cref="UpdateRunner"/>, the same as the update window, so no major version and only a stack that keeps its updates on). The actor of every line is "schedule", so the history says
/// "Zeitplan &lt;name&gt;". One schedule at a time; a job that is busy with another is waited for. A run is a row that says "running" first and its result after; a failed run queues the app's message to the administrators.
/// </summary>
public sealed class ScheduleDesk(NpgsqlDataSource db, ScheduleStore store, ActionRunner actions, UpdateRunner updates, UpdateScanner scanner, JobHistory history, HubMessages messages, EventMessages texts,
    Zones zones, TimeProvider time, ILogger<ScheduleDesk> log, IHostApplicationLifetime lifetime)
{
    /// <summary>How long a job that is busy with another is waited for, and how often it is asked.</summary>
    public static readonly TimeSpan BusyFor = TimeSpan.FromMinutes(10), BusyEvery = TimeSpan.FromSeconds(5), JobFor = TimeSpan.FromMinutes(90);

    /// <summary>The check for updates as a line of the history.</summary>
    public const string CheckAction = "updates.check";

    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>The actor of every line of a run: the kind "schedule", the id is the name (with a word in front, so a person of that name is never mistaken for it).</summary>
    public static Actor ActorOf(string name) => new("schedule", "schedule " + name, null);

    /// <summary>The name a history line of a schedule holds, as the page writes it.</summary>
    public static string NameOf(string whoId) => whoId.StartsWith("schedule ", StringComparison.Ordinal) ? whoId["schedule ".Length..] : whoId;

    private async Task InTxAsync(Func<SqlTx, ValueTask> work)
    {
        await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
        await work(tx);
        await tx.CommitAsync(CancellationToken.None);
    }

    /// <summary>The runs that stood at "running" when the app stopped end as "interrupted" (called once at the start).</summary>
    public async Task SettleAsync() => await InTxAsync(tx => store.InterruptedAsync(tx, time.GetUtcNow(), CancellationToken.None));

    /// <summary>
    /// One look of the clock: every schedule that is on and due is run (one after the other); one that is late by more than the catch-up time is skipped to its next run. A schedule with no next run, or with one worked out in another zone, gets it now.
    /// Returns the ids of the schedules it ran, for the tests.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> TickAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var zone = zones.Default;
        List<ScheduleRow> active;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            active = await store.ActiveAsync(tx, ct);
            foreach (var s in active.Where(s => s.NextRunAt is null || s.NextZone != zone.Id))
                await store.SetNextAsync(tx, s.Id, ScheduleRules.NextRun(s.When, zone, now), zone.Id, ct);
            foreach (var s in active.Where(s => s.NextRunAt is { } next && s.NextZone == zone.Id && ScheduleRules.Due(next, now) == DueState.Missed))
                await store.SetNextAsync(tx, s.Id, ScheduleRules.NextRun(s.When, zone, now), zone.Id, ct);
            await tx.CommitAsync(ct);
        }
        var ran = new List<Guid>();
        foreach (var s in active.Where(s => s.NextRunAt is { } next && s.NextZone == zone.Id && ScheduleRules.Due(next, now) == DueState.Run).OrderBy(s => s.NextRunAt))
        {
            ct.ThrowIfCancellationRequested();
            if (await RunAsync(s.Id, byHand: false, ct) is not null) ran.Add(s.Id);
        }
        return ran;
    }

    /// <summary>Runs one schedule now, as the clock does (or at a person's wish: <paramref name="byHand"/>). The id of its run, or null when it is gone (or, for the clock, no longer due when its turn came).</summary>
    public async Task<long?> RunAsync(Guid id, bool byHand, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            ScheduleRow? s;
            long run;
            await using (var tx = await SqlTx.BeginAsync(db, ct))
            {
                s = await store.FindAsync(tx, id, ct);
                if (s is null) return null;
                // a tick that waited for the one place looks again: a hand run that ended meanwhile has moved the next run, a pause or a delete is respected
                if (!byHand && !(s is { Paused: false, NextRunAt: { } due } && ScheduleRules.Due(due, time.GetUtcNow()) == DueState.Run)) return null;
                run = await store.BeginRunAsync(tx, id, time.GetUtcNow(), byHand, ct);
                await tx.CommitAsync(ct);
            }
            var done = await DoAsync(s, ct);
            await EndAsync(s, run, done, ct);
            return run;
        }
        finally { _one.Release(); }
    }

    /// <summary>Starts a run of its own (a person asked for it) and answers at once with the id of its run; the run goes on in the background.</summary>
    public async Task<long?> StartAsync(Guid id, CancellationToken ct)
    {
        long run;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await store.FindAsync(tx, id, ct) is null) return null;
            run = await store.BeginRunAsync(tx, id, time.GetUtcNow(), true, ct);
            await tx.CommitAsync(ct);
        }
        _ = Task.Run(async () =>
        {
            try { await RunBeganAsync(id, run, lifetime.ApplicationStopping); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "A schedule that was run by hand failed"); }
        });
        return run;
    }

    private async Task RunBeganAsync(Guid id, long run, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            ScheduleRow? s;
            await using (var tx = await SqlTx.BeginAsync(db, ct)) s = await store.FindAsync(tx, id, ct);
            if (s is null) return;                                                       // deleted while it waited: its runs went with it
            var done = await DoAsync(s, ct);
            await EndAsync(s, run, done, ct);
        }
        finally { _one.Release(); }
    }

    private sealed record Done(string Result, long? Freed = null, long? HistoryId = null);

    private async Task EndAsync(ScheduleRow s, long run, Done done, CancellationToken ct)
    {
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            var now = time.GetUtcNow();
            await store.EndRunAsync(tx, run, s.Id, now, done.Result, done.Freed, done.HistoryId, CancellationToken.None);
            // the next run is always after the moment the run ended, so a run that took long (or that a person asked for) is never run twice
            var zone = zones.Default;
            if (await store.FindAsync(tx, s.Id, CancellationToken.None) is { Paused: false } current) await store.SetNextAsync(tx, s.Id, ScheduleRules.NextRun(current.When, zone, now), zone.Id, CancellationToken.None);
            if (done.Result != "ok") await messages.QueueAsync(tx, texts.ScheduleFailed(s.Name, s.Id), CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            log.LogError(e, "The end of a run of a schedule could not be written");
        }
    }

    private async Task<Done> DoAsync(ScheduleRow s, CancellationToken ct)
    {
        var actor = ActorOf(s.Name);
        try
        {
            switch (s.Kind)
            {
                case ScheduleRules.CleanupImages: return await JobAsync(actor, new JobSpec("cleanup", "run", "all", Groups: [CleanupPlan.Images]), ct);
                case ScheduleRules.RestartStack: return await JobAsync(actor, new JobSpec("project", "restart", s.Target!), ct);
                case ScheduleRules.RestartContainer: return await JobAsync(actor, new JobSpec("container", "restart", s.Target!), ct);
                case ScheduleRules.CheckUpdates:
                {
                    var line = await history.BeginAsync(actor, CheckAction, null, null);
                    var scan = await scanner.ScanAsync(true, ct);
                    var result = scan is null ? "busy" : "ok";
                    await history.EndAsync(line, result);
                    return new Done(result, HistoryId: line);
                }
                case ScheduleRules.UpdateStack: return await UpdateAsync(actor, s.Target!, ct);
                default: return new Done("failed");
            }
        }
        catch (OperationCanceledException) { return new Done("cancelled"); }
        catch (Exception e)
        {
            log.LogWarning(e, "A schedule failed");
            return new Done("failed");
        }
    }

    private async Task<Done> JobAsync(Actor actor, JobSpec spec, CancellationToken ct)
    {
        var until = time.GetUtcNow() + BusyFor;
        while (true)
        {
            var (id, code) = await actions.StartAsync(actor, null, spec, ct);
            if (id is not null) return await WaitJobAsync(id, ct);
            if (code != "busy" || time.GetUtcNow() >= until) return new Done(code ?? "failed");
            await Task.Delay(BusyEvery, ct);
        }
    }

    private async Task<Done> WaitJobAsync(string id, CancellationToken ct)
    {
        var until = time.GetUtcNow() + JobFor;
        while (time.GetUtcNow() < until)
        {
            if (actions.Find(id) is { Done: true } view) return new Done(view.Outcome!, view.Freed, view.HistoryId);
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
        return new Done("timeout");
    }

    private async Task<Done> UpdateAsync(Actor actor, string stack, CancellationToken ct)
    {
        var until = time.GetUtcNow() + BusyFor;
        while (true)
        {
            var (id, code) = updates.Start(actor, null, [stack], window: true);
            if (id is not null) return await WaitUpdateAsync(id, ct);
            if (code != "busy" || time.GetUtcNow() >= until) return new Done(code ?? "failed");
            await Task.Delay(BusyEvery, ct);
        }
    }

    private async Task<Done> WaitUpdateAsync(string id, CancellationToken ct)
    {
        var until = time.GetUtcNow() + JobFor;
        while (time.GetUtcNow() < until)
        {
            if (updates.Find(id) is { Done: true } view)
            {
                var item = view.Items[0];
                // nothing newer for this stack is no fault: the check found nothing to do
                return new Done(item.State == StepState.Done || item.Code == "nothing_to_do" ? "ok" : item.Code ?? "failed");
            }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
        return new Done("timeout");
    }
}
