using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Data;
using Npgsql;

namespace Base.Web;

/// <summary>How many jobs of a kind are in each state.</summary>
public sealed record JobCounts(int Waiting, int Running, int Done, int Failed)
{
    /// <summary>Waiting and running: the work that is still to be done.</summary>
    public int Open => Waiting + Running;
}

/// <summary>
/// The durable job queue of an app (decision 739): <c>await jobs.QueueAsync(tx, "derive", fileId.ToString(), new { size = 256 }, ct: ct)</c> INSIDE the write that causes the work. The job is stored in the caller's transaction (table <c>jobs</c>),
/// so it exists exactly when that write does; <see cref="JobWorker"/> runs it later with the <see cref="IJobHandler"/> of its kind, retries a failure with a back-off, fails it after the handler's tries and takes it again
/// when the process died while it ran. A job is queued ONCE per (kind, key): while one is waiting or running a second call adds nothing (false), and one that is done or failed is made new by the next call (the same key can be
/// asked for again). The app says it uses the queue with <see cref="BaseAppOptions.UsesJobs"/>; without it no worker runs and a call is an <see cref="InvalidOperationException"/>.
/// </summary>
public sealed partial class Jobs(bool enabled, TimeProvider clock)
{
    public const int DefaultMaxTries = 5, MaxPayloadBytes = 64 * 1024;

    /// <summary>How long one run may take unless its handler says otherwise.</summary>
    public static readonly TimeSpan DefaultLease = TimeSpan.FromMinutes(15);

    /// <summary>How long a finished job stays in the table.</summary>
    public static readonly TimeSpan KeepDone = TimeSpan.FromDays(7), KeepFailed = TimeSpan.FromDays(30);

    [GeneratedRegex("^[a-z0-9._-]{1,60}$")]
    private static partial Regex KindShape();

    /// <summary>
    /// Queues the job in the caller's transaction. True: it is queued (new, or made new again after it was done or failed). False: the same (kind, key) is waiting or running, so this call adds nothing. The caller commits or rolls back, and the job follows.
    /// <paramref name="payload"/> is anything System.Text.Json writes (an object, a string, a <see cref="JsonElement"/>; at most <see cref="MaxPayloadBytes"/>), null for none; <paramref name="runAfter"/> is the earliest start (default now).
    /// </summary>
    public async ValueTask<bool> QueueAsync(SqlTx tx, string kind, string key, object? payload = null, DateTimeOffset? runAfter = null, CancellationToken ct = default)
    {
        if (!enabled) throw new InvalidOperationException("The app has not said that it uses the job queue (BaseAppOptions.UsesJobs).");
        ArgumentNullException.ThrowIfNull(tx);
        if (kind is null || !KindShape().IsMatch(kind)) throw new ArgumentException("The kind is 1 to 60 characters of a-z, 0-9, dot, dash and underscore.", nameof(kind));
        if (string.IsNullOrEmpty(key) || key.Length > 200) throw new ArgumentException("The key is 1 to 200 characters.", nameof(key));
        var json = payload is null ? "{}" : JsonSerializer.Serialize(payload, JobPayload.Options);
        if (json.Length > MaxPayloadBytes) throw new ArgumentException($"The payload is larger than {MaxPayloadBytes} characters.", nameof(payload));
        var now = clock.GetUtcNow();
        return (await tx.QueryAsync(JobStore.QueueSql, static r => r.GetInt64(0), ct, kind, key, json, runAfter ?? now, now)).Count == 1;
    }

    /// <summary>How many jobs of this kind are in each state (a read; the page's own read connection will do).</summary>
    public async ValueTask<JobCounts> CountsAsync(ISqlRead db, string kind, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.QueryAsync(JobStore.CountsSql, static r => (State: r.GetString(0), Count: (int)r.GetInt64(1)), ct, kind);
        int Of(string state) => rows.Where(r => r.State == state).Sum(r => r.Count);
        return new JobCounts(Of("waiting"), Of("running"), Of("done"), Of("failed"));
    }
}

internal static class JobPayload
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>The statements of the queue, in one place; every one is a plain statement with its values as parameters (DATA-01).</summary>
internal static class JobStore
{
    // a finished or failed job of the same (kind, key) is made new; one that waits or runs stays as it is (no row comes back)
    public const string QueueSql = """
        insert into jobs (kind, key, payload, run_after, created_at, updated_at) values ($1, $2, $3::jsonb, $4, $5, $5)
        on conflict (kind, key) do update set payload = excluded.payload, state = 'waiting', tries = 0, run_after = excluded.run_after, leased_until = null, last_error = null, updated_at = excluded.updated_at
        where jobs.state in ('done', 'failed')
        returning id
        """;

    // the oldest due job of a kind this process handles, locked so that no other worker looks at it; a running job whose lease ran out is due again
    public const string DueSql = """
        select id, kind, key, payload::text, tries, state from jobs
        where kind = any($2) and ((state = 'waiting' and run_after <= $1) or (state = 'running' and leased_until <= $1))
        order by run_after, id limit 1 for update skip locked
        """;

    public const string StartSql = "update jobs set state = 'running', tries = tries + 1, leased_until = $2, updated_at = $3 where id = $1";

    public const string LostSql = "update jobs set state = 'failed', leased_until = null, last_error = 'The run did not finish within its lease, too often.', updated_at = $2 where id = $1";

    public const string DoneSql = "update jobs set state = 'done', leased_until = null, last_error = null, updated_at = $3 where id = $1 and state = 'running' and tries = $2";

    // $3 true: out of tries, the job is failed; false: it waits for the back-off ($4)
    public const string FailSql = "update jobs set state = case when $3::boolean then 'failed' else 'waiting' end, run_after = $4, leased_until = null, last_error = $5, updated_at = $6 where id = $1 and state = 'running' and tries = $2";

    // the server stops: the job goes back as if it had not been tried
    public const string ReleaseSql = "update jobs set state = 'waiting', tries = tries - 1, leased_until = null, updated_at = $3 where id = $1 and state = 'running' and tries = $2";

    // the handler put the job off (JobLaterException): like ReleaseSql, but it starts at $3
    public const string LaterSql = "update jobs set state = 'waiting', tries = tries - 1, run_after = $3, leased_until = null, updated_at = $4 where id = $1 and state = 'running' and tries = $2";

    public const string PurgeSql = "delete from jobs where (state = 'done' and updated_at < $1) or (state = 'failed' and updated_at < $2)";

    public const string CountsSql = "select state, count(*) from jobs where kind = $1 group by state";
}
