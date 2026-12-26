using System.Text.Json;
using Base.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Web;

/// <summary>
/// Runs the jobs of <see cref="Jobs"/> (decision 739): in a loop it takes the oldest due job of a kind that has a handler (<c>FOR UPDATE SKIP LOCKED</c>, so two workers, in this process or another, never take the same one), runs its
/// <see cref="IJobHandler"/> and marks it. ONE job at a time per process. A handler that throws is tried again after a back-off (30 seconds, 2 minutes, 8, 32, then an hour) until its <see cref="IJobHandler.MaxTries"/> runs were made, then the
/// job is failed with the error kept. A job is leased while it runs (<see cref="IJobHandler.Lease"/>): when the process dies the lease runs out and the job is taken again, also by another process; a job whose runs were lost that
/// often is failed, so one poisonous job cannot stop the app in a loop. The server stopping puts the running job back as if it had not been tried, and so does a handler that throws <see cref="JobLaterException"/>, which also says when it starts again. Jobs of a kind without a handler here are left alone (another version of the app may run them).
/// Done jobs are deleted after a week, failed ones after a month. A fault of the database is logged and the loop goes on. It runs only for an app that says <see cref="BaseAppOptions.UsesJobs"/>.
/// </summary>
public sealed class JobWorker : BackgroundService
{
    /// <summary>How long the loop waits when nothing is due.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1), PurgeEvery = TimeSpan.FromHours(1);

    private readonly NpgsqlDataSource _db;
    private readonly Dictionary<string, IJobHandler> _handlers;
    private readonly string[] _kinds;
    private readonly TimeProvider _clock;
    private readonly ILogger<JobWorker> _log;
    private readonly ErrorBuffer? _errors;
    private DateTimeOffset _purgedAt = DateTimeOffset.MinValue;

    public JobWorker(NpgsqlDataSource db, IEnumerable<IJobHandler> handlers, TimeProvider clock, ILogger<JobWorker> log, ErrorBuffer? errors = null)
    {
        (_db, _clock, _log, _errors) = (db, clock, log, errors);
        _handlers = [];
        foreach (var handler in handlers)
            if (!_handlers.TryAdd(handler.Kind, handler)) throw new ArgumentException($"Two handlers work the job kind '{handler.Kind}'.", nameof(handlers));
        _kinds = [.. _handlers.Keys];
    }

    /// <summary>The loop does nothing while this is set. For tests only, which run a job by hand at the moment they choose.</summary>
    internal bool Paused { get; set; }

    private readonly SemaphoreSlim _round = new(1, 1);

    /// <summary>Pauses the loop and waits for the round it is in. For tests only: setting <see cref="Paused"/> alone leaves a first round that still waits for its connection, and it takes the job the test queues next.</summary>
    internal async Task PauseAsync(CancellationToken ct)
    {
        Paused = true;
        await _round.WaitAsync(ct);
        _round.Release();
    }

    /// <summary>How long a job waits after its <paramref name="tries"/>-th failed run: 30 seconds, 2 minutes, 8, 32, then an hour at most.</summary>
    internal static TimeSpan Backoff(int tries) => TimeSpan.FromSeconds(Math.Min(LongestWait.TotalSeconds, 30 * Math.Pow(4, Math.Clamp(tries, 1, 6) - 1)));

    /// <summary>Takes the oldest due job and runs it; false when none was due. A fault of the handler is the job's, not the caller's (but the caller's own cancellation).</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        if (_kinds.Length == 0) return false;
        var taken = await TakeAsync(ct);
        if (taken is null) return false;
        if (taken is { Job: null }) return true;                                      // a lost job was failed: look again
        var (job, handler) = (taken.Job!, taken.Handler!);
        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        run.CancelAfter(handler.Lease);
        try
        {
            await handler.RunAsync(job, run.Token);
            await _db.ExecAsync(JobStore.DoneSql, CancellationToken.None, job.Id, job.Tries, _clock.GetUtcNow());
            _log.LogInformation("Job {Id} ({Kind}) done after {Tries} run(s)", job.Id, job.Kind, job.Tries);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await _db.ExecAsync(JobStore.ReleaseSql, CancellationToken.None, job.Id, job.Tries, _clock.GetUtcNow());       // the server stops: not the job's fault
            throw;
        }
        catch (JobLaterException later)
        {
            var now = _clock.GetUtcNow();
            var next = later.Until < now + JobLaterException.Shortest ? now + JobLaterException.Shortest : later.Until > now + JobLaterException.Longest ? now + JobLaterException.Longest : later.Until;
            await _db.ExecAsync(JobStore.LaterSql, CancellationToken.None, job.Id, job.Tries, next, now);
            _log.LogInformation("Job {Id} ({Kind}) put off until {Until}", job.Id, job.Kind, next);
        }
        catch (Exception e)
        {
            var now = _clock.GetUtcNow();
            _errors?.Worker(nameof(JobWorker), e);        // a job that went wrong is a worker's exception: the handler's own frames tell which (decision 784)
            var failed = job.Tries >= handler.MaxTries;
            var next = now + Backoff(job.Tries);
            await _db.ExecAsync(JobStore.FailSql, CancellationToken.None, job.Id, job.Tries, failed, next, ErrorText(e, run.IsCancellationRequested), now);
            if (failed) _log.LogWarning(e, "Job {Id} ({Kind}) failed after {Tries} run(s)", job.Id, job.Kind, job.Tries);
            else _log.LogInformation("Job {Id} ({Kind}) went wrong (run {Tries} of {Max}), it is tried again later: {Error}", job.Id, job.Kind, job.Tries, handler.MaxTries, e.GetType().Name);
        }
        return true;
    }

    private sealed record Taken(JobContext? Job, IJobHandler? Handler);

    private async Task<Taken?> TakeAsync(CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(_db, ct);
        var now = _clock.GetUtcNow();
        var due = await tx.QueryAsync(JobStore.DueSql, static r => (Id: r.GetInt64(0), Kind: r.GetString(1), Key: r.GetString(2), Payload: r.GetString(3), Tries: r.GetInt32(4), State: r.GetString(5)), ct, now, _kinds);
        if (due.Count == 0) return null;
        var row = due[0];
        var handler = _handlers[row.Kind];
        if (row.State == "running" && row.Tries >= handler.MaxTries)
        {
            await tx.ExecAsync(JobStore.LostSql, ct, row.Id, now);
            await tx.CommitAsync(ct);
            _log.LogWarning("Job {Id} ({Kind}) was lost {Tries} times (its lease ran out) and is failed", row.Id, row.Kind, row.Tries);
            return new Taken(null, null);
        }
        var lease = handler.Lease > TimeSpan.Zero ? handler.Lease : Jobs.DefaultLease;
        await tx.ExecAsync(JobStore.StartSql, ct, row.Id, now + lease, now);
        await tx.CommitAsync(ct);
        using var payload = JsonDocument.Parse(row.Payload);
        return new Taken(new JobContext(row.Id, row.Kind, row.Key, payload.RootElement.Clone(), row.Tries + 1), handler);
    }

    /// <summary>Deletes what was done a week ago or failed a month ago. Returns how many rows went.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        await _db.ExecAsync(AiOrderStore.PurgeSql, ct, now - AiOrders.Keep);      // the AI orders that ended a month ago: their jobs are this queue's
        return await _db.ExecAsync(JobStore.PurgeSql, ct, now - Jobs.KeepDone, now - Jobs.KeepFailed);
    }

    private static string ErrorText(Exception e, bool leaseRanOut)
    {
        var text = leaseRanOut && e is OperationCanceledException ? "The run was cut off: its lease ran out." : $"{e.GetType().Name}: {e.Message}";
        var clean = new string([.. text.Where(c => !char.IsControl(c))]);
        return clean.Length > 400 ? clean[..400] : clean;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var ran = false;
                await _round.WaitAsync(stoppingToken);
                try
                {
                    if (!Paused)
                    {
                        ran = await RunOnceAsync(stoppingToken);
                        if (_clock.GetUtcNow() - _purgedAt >= PurgeEvery) { _purgedAt = _clock.GetUtcNow(); await PurgeAsync(stoppingToken); }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception e) { _log.LogWarning(e, "The job queue could not be read or written; it is tried again."); _errors?.Worker(nameof(JobWorker), e); }
                finally { _round.Release(); }
                if (!ran) await Task.Delay(Period, stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
