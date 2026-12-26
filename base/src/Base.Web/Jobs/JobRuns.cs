using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Data;
using Base.Service;
using Base.Ui;
using Npgsql;

namespace Base.Web;

/// <summary>One run of a job with steps as the store has it (the header, not the events).</summary>
public sealed record JobRunInfo(long Id, string Kind, string Title, string? Subject, string? Actor, string State, string? Outcome, IReadOnlyList<JobStepDef> Steps, long LastSeq, long Change, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);

/// <summary>The runs that changed after a cursor, and the cursor to ask with next.</summary>
public sealed record JobRunList(IReadOnlyList<JobRunInfo> Runs, long Cursor);

/// <summary>
/// A job with steps that survives a restart (decision 785): an update, an import, anything an app wants to show as steps with a real bar, announce a gap for ("restarts, about 20 s") and let another app follow. Everything is in the database
/// (tables <c>job_runs</c> and <c>job_run_events</c>), so a page that comes back after a restart, and the hub that follows, read where the run is. This is the REPORT of work, not its queue (that is <see cref="Jobs"/>); a run can be the report of a queued job.
/// <code>
/// var id = await runs.StartAsync("update", "Update Calendar", [new("pull", 3), new("restart", 1)], actor: caller.UserId.ToString());
/// await runs.StepAsync(id, "pull", "running"); await runs.ProgressAsync(id, "pull", 40, 100, "MB"); await runs.StepAsync(id, "pull", "done");
/// await runs.GapAsync(id, "Calendar restarts", 20);        // before the restart
/// await runs.EndAsync(id);                                  // "ok", or a short code of the reason: await runs.EndAsync(id, "pull_failed")
/// </code>
/// Every call is one statement of its own and returns false when the run does not exist, has ended, or does not have that step (nothing is written then). Events are numbered 1, 2, 3 ... per run; a run keeps at most <see cref="MostEvents"/> events
/// (report in meaningful pieces, not every byte), only the end is always kept. A run that is being reported in this process also feeds the <see cref="ActivityList"/> (its title and the bar's share) for the ring at the person button; <c>actor</c> that is the
/// id of a person shows it to that person, anything else to everyone. After a restart call <see cref="MarkInterruptedAsync"/> once at the start. The hub's door shows only runs whose actor is not a person, and never the actor.
/// Known limits: a run is ended only by <see cref="EndAsync"/>, so job code that throws without it leaves the run <c>running</c> (and its live handle in the ring) until the process stops or, for a gap, until <see cref="GapStale"/> has passed; after <see cref="MostEvents"/> events further events are dropped silently (<c>false</c>), only the end is kept.
/// </summary>
public sealed partial class JobRuns(NpgsqlDataSource db, TimeProvider clock, ActivityList? activity = null)
{
    public const int MostEvents = 5000, MostSteps = 30, MaxWaitSeconds = 25, ReadPage = 500, ListPage = 100;
    /// <summary>The waits at a time: this many for the pages of the app, this many for the door of the hub, and at most <see cref="DoorKeyWaiters"/> of those for one key (one caller).</summary>
    public const int PageWaiters = 48, DoorWaiters = 16, DoorKeyWaiters = 8;
    /// <summary>A run whose newest event is a gap, and whose announced gap ended longer ago than this, is not waited for any more: it is ended as interrupted (at the start and when it is read).</summary>
    public static readonly TimeSpan GapStale = TimeSpan.FromMinutes(10);
    /// <summary>The cleanup removes ended runs older than <see cref="KeepDays"/> days, but always keeps the newest <see cref="KeepRuns"/> ended runs.</summary>
    public const int KeepDays = 30, KeepRuns = 200;
    private const string PersonSql = "actor ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'";

    private const string Columns = "id, kind, title, subject, actor, state, outcome, steps::text, last_seq, change, created_at, finished_at";

    [GeneratedRegex("^[a-z0-9._-]{1,60}$")]
    private static partial Regex Word();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record StepJson(string Key, double Weight);

    private readonly ConcurrentDictionary<long, Live> _live = new();
    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _pageWaiting, _doorWaiting;
    private readonly Dictionary<string, int> _doorKeys = [];
    private long _expiredTicks;

    private sealed record Live(ActivityHandle Handle, StepJobView View);

    // ---- writing ----

    /// <summary>Starts a run and returns its id. <paramref name="steps"/> are 0 to <see cref="MostSteps"/> steps (a key of a-z, 0-9, dot, dash and underscore, once each, and a weight above 0): the bar is their weighted share.</summary>
    public async Task<long> StartAsync(string kind, string title, IEnumerable<JobStepDef> steps, string? subject = null, string? actor = null, CancellationToken ct = default)
    {
        if (kind is null || !Word().IsMatch(kind)) throw new ArgumentException("The kind is 1 to 60 characters of a-z, 0-9, dot, dash and underscore.", nameof(kind));
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200) throw new ArgumentException("The title is 1 to 200 characters.", nameof(title));
        if ((subject?.Length ?? 0) > 200 || (actor?.Length ?? 0) > 100) throw new ArgumentException("The subject is at most 200 characters, the actor at most 100.");
        var list = steps.ToList();
        if (list.Count > MostSteps) throw new ArgumentException($"A run has at most {MostSteps} steps.", nameof(steps));
        foreach (var s in list)
            if (!Word().IsMatch(s.Key ?? "") || !(s.Weight > 0) || !double.IsFinite(s.Weight)) throw new ArgumentException($"The step '{s.Key}' is not a plain key with a weight above 0.", nameof(steps));
        if (list.Select(s => s.Key).Distinct().Count() != list.Count) throw new ArgumentException("A step key is used twice.", nameof(steps));
        if (actor is not null && Guid.TryParse(actor, out var who)) actor = who.ToString();        // one spelling for a person's id, so "is it a person" is one question everywhere
        var json = JsonSerializer.Serialize(list.Select(s => new StepJson(s.Key, s.Weight)), Json);
        var id = (await db.QueryAsync("insert into job_runs (kind, title, subject, actor, steps, created_at) values ($1, $2, $3, $4, $5::jsonb, $6) returning id", static r => r.GetInt64(0), ct,
            kind, title.Trim(), subject, actor, json, clock.GetUtcNow())).Single();
        // the ring shows a run only to the person who started it: a run of the app itself (an update) is not shown to everyone, who may see only that the app is updating
        if (activity is not null && Guid.TryParse(actor, out var person))
        {
            var handle = activity.Begin(ActivityScope.Of(person), title.Trim());
            handle.Report(list.Count == 0 ? null : 0);
            _live[id] = new Live(handle, new StepJobView(list));
        }
        Wake();
        return id;
    }

    /// <summary>The step <paramref name="key"/> is now <c>running</c>, <c>done</c>, <c>failed</c> or <c>skipped</c>.</summary>
    public Task<bool> StepAsync(long id, string key, string state, CancellationToken ct = default) =>
        state is "running" or "done" or "failed" or "skipped" ? Append(id, new("step", key, state), ct) : throw new ArgumentException("A step is running, done, failed or skipped.", nameof(state));

    /// <summary>The step <paramref name="key"/> has done <paramref name="done"/> of <paramref name="total"/> <paramref name="unit"/> (total 0: it cannot say). The bar moves by this; a step that was waiting is then running.</summary>
    public Task<bool> ProgressAsync(long id, string key, long done, long total, string? unit = null, CancellationToken ct = default)
    {
        if (done < 0 || total < 0) throw new ArgumentOutOfRangeException(nameof(done), "Done and total are not negative.");
        if ((unit?.Length ?? 0) > 20) throw new ArgumentException("The unit is at most 20 characters.", nameof(unit));
        return Append(id, new("progress", key, null, done, total, unit), ct);
    }

    /// <summary>The app is away for about <paramref name="seconds"/> seconds: <paramref name="what"/> ("Calendar restarts"). The panel shows "{what} – back in about N s" and the bar stands still; the next event of any kind ends the gap.</summary>
    public Task<bool> GapAsync(long id, string what, int seconds, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(what) || what.Length > 80) throw new ArgumentException("What is 1 to 80 characters.", nameof(what));
        if (seconds is < 1 or > 3600) throw new ArgumentOutOfRangeException(nameof(seconds), "A gap is 1 to 3600 seconds.");
        return Append(id, new("gap", null, null, GapWhat: what.Trim(), GapSeconds: seconds), ct);
    }

    /// <summary>Ends the run: <c>ok</c> (state ok), <c>cancelled</c> (state cancelled), or the short code of the reason it failed (state failed; the panel shows the text <c>err.&lt;code&gt;</c>). Only the first end counts.</summary>
    public async Task<bool> EndAsync(long id, string outcome = "ok", CancellationToken ct = default)
    {
        if (outcome is null || !Word().IsMatch(outcome)) throw new ArgumentException("The outcome is a short code of a-z, 0-9, dot, dash and underscore.", nameof(outcome));
        var ended = await Append(id, new("end", Outcome: outcome), ct);
        if (_live.TryRemove(id, out var live))
        {
            if (outcome == "ok") live.Handle.Finish(); else if (outcome != "cancelled") live.Handle.Fail();       // the profile says "finished" or "failed" until the person has seen it
            live.Handle.Dispose();
        }
        return ended;
    }

    /// <summary>
    /// For the start of the app, once, after the migrations: every run that is still <c>running</c> belongs to a process that is gone, so it is ended with the outcome <paramref name="outcome"/> (default <c>interrupted</c>), except, with
    /// <paramref name="keepAnnouncedGaps"/>, a run whose newest event is a gap that is not older than <see cref="GapStale"/>: the app announced its own restart, so the new process continues that run (and ends it). An older gap is a restart that never came back. Returns how many were ended.
    /// </summary>
    public async Task<int> MarkInterruptedAsync(string outcome = "interrupted", bool keepAnnouncedGaps = true, CancellationToken ct = default)
    {
        var ids = await db.QueryAsync("""
            select r.id from job_runs r where r.state = 'running'
              and not ($1::boolean and exists (select 1 from job_run_events e where e.job_id = r.id and e.seq = r.last_seq and e.kind = 'gap' and e.at + make_interval(secs => coalesce(e.gap_seconds, 0)) > $2))
            order by r.id
            """, static r => r.GetInt64(0), ct, keepAnnouncedGaps, clock.GetUtcNow() - GapStale);
        var n = 0;
        foreach (var id in ids) if (await EndAsync(id, outcome, ct)) n++;
        return n;
    }

    /// <summary>Ends (as <c>interrupted</c>) the runs whose newest event is a gap older than <see cref="GapStale"/>: nobody came back to them. Returns how many. Reads do this by themselves, at most every 30 seconds.</summary>
    public async Task<int> ExpireStaleGapsAsync(CancellationToken ct = default)
    {
        var ids = await db.QueryAsync("""
            select r.id from job_runs r where r.state = 'running'
              and exists (select 1 from job_run_events e where e.job_id = r.id and e.seq = r.last_seq and e.kind = 'gap' and e.at + make_interval(secs => coalesce(e.gap_seconds, 0)) <= $1)
            order by r.id
            """, static r => r.GetInt64(0), ct, clock.GetUtcNow() - GapStale);
        var n = 0;
        foreach (var id in ids) if (await EndAsync(id, "interrupted", ct)) n++;
        return n;
    }

    private async Task ExpireOnReadAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _expiredTicks);
        if (last != 0 && now - last < TimeSpan.FromSeconds(30).Ticks) return;
        if (Interlocked.CompareExchange(ref _expiredTicks, now, last) != last) return;
        await ExpireStaleGapsAsync(ct);
    }

    /// <summary>
    /// The housekeeping: removes the ended runs (and their events) that finished more than <see cref="KeepDays"/> days ago, except the newest <see cref="KeepRuns"/> ended runs, so the tables do not grow for ever. A run that is still running is never removed.
    /// <see cref="JobRunsWorker"/> calls it at the start and every day. Returns how many runs were removed.
    /// </summary>
    public Task<int> CleanupAsync(CancellationToken ct = default) =>
        db.ExecAsync("""
            delete from job_runs where state <> 'running' and finished_at < $1
              and id not in (select id from job_runs where state <> 'running' order by id desc limit $2)
            """, ct, clock.GetUtcNow().AddDays(-KeepDays), KeepRuns);

    private sealed record Ev(string Kind, string? Step = null, string? StepState = null, long? Done = null, long? Total = null, string? Unit = null, string? GapWhat = null, int? GapSeconds = null, string? Outcome = null);

    // one statement: the run's counter moves, and the event is written with the new number; nothing happens (no row) when the run is not running, lacks the step, or is full
    private const string AppendSql = """
        with j as (
          update job_runs set last_seq = last_seq + 1,
                 state = coalesce($12::text, state), outcome = coalesce($11::text, outcome), finished_at = case when $12::text is not null then $2 else finished_at end
          where id = $1 and state = 'running'
            and ($4::text is null or steps @> jsonb_build_array(jsonb_build_object('key', $4::text)))
            and (last_seq < 5000 or $3::text = 'end')
          returning last_seq)
        insert into job_run_events (job_id, seq, at, kind, step, step_state, done, total, unit, gap_what, gap_seconds, outcome)
        select $1, last_seq, $2, $3::text, $4::text, $5::text, $6::bigint, $7::bigint, $8::text, $9::text, $10::int, $11::text from j returning seq
        """;

    private async Task<bool> Append(long id, Ev e, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ended = e.Kind == "end" ? (e.Outcome == "ok" ? "ok" : e.Outcome == "cancelled" ? "cancelled" : "failed") : null;
        var seq = await db.QueryAsync(AppendSql, static r => r.GetInt32(0), ct, id, now, e.Kind, e.Step, e.StepState, e.Done, e.Total, e.Unit, e.GapWhat, e.GapSeconds, e.Outcome, ended);
        if (seq.Count == 0) return false;
        if (_live.TryGetValue(id, out var live))
        {
            lock (live.View) live.View.Apply(new JobEvent(seq[0], now, e.Kind, e.Step, e.StepState, e.Done, e.Total, e.Unit, e.GapWhat, e.GapSeconds, e.Outcome));
            if (e.Kind != "end" && e.Kind != "gap") live.Handle.Report(live.View.Fraction);
        }
        Wake();
        return true;
    }

    // ---- reading ----

    private static JobRunInfo ReadInfo(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.TextOrNull(3), r.TextOrNull(4), r.GetString(5), r.TextOrNull(6), ParseSteps(r.GetString(7)), r.GetInt32(8), r.GetInt64(9), r.Time(10), r.IsDBNull(11) ? null : r.Time(11));

    private static IReadOnlyList<JobStepDef> ParseSteps(string json) => [.. (JsonSerializer.Deserialize<List<StepJson>>(json, Json) ?? []).Select(s => new JobStepDef(s.Key, s.Weight))];

    /// <summary>The run's header, or null when there is none.</summary>
    public async Task<JobRunInfo?> FindAsync(long id, CancellationToken ct = default)
    {
        await ExpireOnReadAsync(ct);
        return await db.FirstAsync($"select {Columns} from job_runs where id = $1", ReadInfo, ct, id);
    }

    /// <summary>The events of run <paramref name="id"/> after <paramref name="since"/> (a seq; 0 for all), oldest first, at most <see cref="ReadPage"/>. Never an event of another run.</summary>
    public Task<List<JobEvent>> ReadAsync(long id, long since = 0, CancellationToken ct = default) =>
        db.QueryAsync("select seq, at, kind, step, step_state, done, total, unit, gap_what, gap_seconds, outcome from job_run_events where job_id = $1 and seq > $2 order by seq limit " + ReadPage.ToString(CultureInfo.InvariantCulture),
            static r => new JobEvent(r.GetInt32(0), r.Time(1), r.GetString(2), r.TextOrNull(3), r.TextOrNull(4), r.IsDBNull(5) ? null : r.GetInt64(5), r.IsDBNull(6) ? null : r.GetInt64(6), r.TextOrNull(7), r.TextOrNull(8), r.IsDBNull(9) ? null : r.GetInt32(9), r.TextOrNull(10)),
            ct, id, since);

    /// <summary>The run as the panel shows it: its header and the view folded from all its events, or null when there is none.</summary>
    public async Task<(JobRunInfo Run, StepJobView View)?> ReadViewAsync(long id, CancellationToken ct = default)
    {
        var run = await FindAsync(id, ct);
        if (run is null) return null;
        var view = new StepJobView(run.Steps);
        long since = 0;
        while (true)
        {
            var page = await ReadAsync(id, since, ct);
            foreach (var e in page) view.Apply(e);
            if (page.Count < ReadPage) break;
            since = page[^1].Seq;
        }
        return (run, view);
    }

    /// <summary>The runs that changed after the global <paramref name="cursor"/> (0 for all), oldest change first, at most <see cref="ListPage"/>; the cursor to ask with next.</summary>
    public Task<JobRunList> ListAsync(long cursor = 0, CancellationToken ct = default) => ListCoreAsync(cursor, false, ct);

    /// <summary>As <see cref="ListAsync"/>, but only the runs of the app itself (an update, an import): the runs whose actor is a person are left out. This is what the door of the hub gets.</summary>
    public Task<JobRunList> ListAppRunsAsync(long cursor = 0, CancellationToken ct = default) => ListCoreAsync(cursor, true, ct);

    // The cursor is a number from a sequence that a trigger hands out under a lock held until the commit (migration 010): a change that is visible is never followed by a smaller one that is still to come, so the cursor loses nothing.
    private async Task<JobRunList> ListCoreAsync(long cursor, bool appOnly, CancellationToken ct)
    {
        await ExpireOnReadAsync(ct);
        var runs = await db.QueryAsync($"select {Columns} from job_runs where change > $1 {(appOnly ? "and (actor is null or not " + PersonSql + ")" : "")} order by change limit " + ListPage.ToString(CultureInfo.InvariantCulture), ReadInfo, ct, cursor);
        return new JobRunList(runs, runs.Count == 0 ? cursor : runs[^1].Change);
    }

    // ---- waiting for news (the long poll) ----

    private void Wake() => Interlocked.Exchange(ref _signal, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    /// <summary>
    /// Waits up to <paramref name="wait"/> (at most <see cref="MaxWaitSeconds"/> seconds) until <paramref name="news"/> finds something, then returns it; null on the time out. It looks at once, again when this process reports an event, and every 2 seconds
    /// (another process may write). At most <see cref="PageWaiters"/> waits for pages at a time; with a <paramref name="doorKey"/> (the caller of the door) it counts against <see cref="DoorWaiters"/> and at most <see cref="DoorKeyWaiters"/> of one key:
    /// beyond that the answer is given at once, empty.
    /// </summary>
    public async Task<T?> WaitAsync<T>(Func<CancellationToken, Task<T?>> news, TimeSpan wait, CancellationToken ct, string? doorKey = null) where T : class
    {
        wait = wait > TimeSpan.FromSeconds(MaxWaitSeconds) ? TimeSpan.FromSeconds(MaxWaitSeconds) : wait;
        var first = await news(ct);
        if (first is not null || wait <= TimeSpan.Zero) return first;
        if (!Enter(doorKey)) return null;
        try
        {
            var until = clock.GetUtcNow() + wait;
            while (!ct.IsCancellationRequested)
            {
                var signal = _signal.Task;                    // taken BEFORE looking, so an event between the look and the wait is not lost
                var found = await news(ct);
                if (found is not null) return found;
                var left = until - clock.GetUtcNow();
                if (left <= TimeSpan.Zero) return null;
                await Task.WhenAny(signal, Task.Delay(left < TimeSpan.FromSeconds(2) ? left : TimeSpan.FromSeconds(2), ct)).ConfigureAwait(false);
            }
            return null;
        }
        catch (OperationCanceledException) { return null; }
        finally { Leave(doorKey); }
    }

    private bool Enter(string? doorKey)
    {
        if (doorKey is null)
        {
            if (Interlocked.Increment(ref _pageWaiting) <= PageWaiters) return true;
            Interlocked.Decrement(ref _pageWaiting);
            return false;
        }
        lock (_doorKeys)
        {
            _doorKeys.TryGetValue(doorKey, out var mine);
            if (_doorWaiting >= DoorWaiters || mine >= DoorKeyWaiters) return false;
            _doorKeys[doorKey] = mine + 1; _doorWaiting++;
            return true;
        }
    }

    private void Leave(string? doorKey)
    {
        if (doorKey is null) { Interlocked.Decrement(ref _pageWaiting); return; }
        lock (_doorKeys)
        {
            _doorWaiting--;
            if (_doorKeys[doorKey] <= 1) _doorKeys.Remove(doorKey); else _doorKeys[doorKey]--;
        }
    }

    // ---- the answer (the door of the hub and the part of a page) ----

    /// <summary>
    /// Writes the answer a poll gets for ONE run: <c>{"job":{...},"events":[...],"seq":n,"now":"..."}</c>, the events after <c>since</c> of the query (a seq), waiting up to <c>wait</c> seconds (0 to 25, default 0) for the first new one. 404 when the run
    /// does not exist, 400 for a query that is no number. It checks NOTHING about who asks: the door of the hub (<c>GET /api/jobs/v1</c>) checks the scope, and an app's own part for its page checks that the person may see this run before it calls this.
    /// </summary>
    public Task WriteAnswerAsync(HttpContext ctx, long id) => AnswerAsync(ctx, id, null);

    // doorKey set: the door of the hub, which sees only the app's own runs (a run of a person is "no such job") and never the actor
    internal Task WriteDoorAnswerAsync(HttpContext ctx, long id, string doorKey) => AnswerAsync(ctx, id, doorKey);

    private async Task AnswerAsync(HttpContext ctx, long id, string? doorKey)
    {
        if (!JobJson.Number(ctx, "since", out var since) || !JobJson.Seconds(ctx, out var wait)) { await JobJson.Bad(ctx); return; }
        var ct = ctx.RequestAborted;
        var found = await WaitAsync(async c => { var run = await FindAsync(id, c); if (run is null || (doorKey is not null && IsPerson(run.Actor))) return new Answer(null, []); var ev = await ReadAsync(id, since, c); return ev.Count > 0 || run.State != "running" ? new Answer(run, ev) : null; }, wait, ct, doorKey)       // an ended run has nothing more to wait for, so the lambda answers at once for it
            ?? new Answer(await FindAsync(id, ct) is { } again && !(doorKey is not null && IsPerson(again.Actor)) ? again : null, []);
        if (found.Run is null) { await JobJson.NotFound(ctx); return; }
        await JobJson.Json(ctx, w =>
        {
            w.WritePropertyName("job"); JobJson.WriteRun(w, found.Run, doorKey is null);
            w.WriteStartArray("events");
            foreach (var e in found.Events) JobJson.WriteEvent(w, e);
            w.WriteEndArray();
            w.WriteNumber("seq", found.Events.Count > 0 ? found.Events[^1].Seq : since);
            w.WriteString("now", clock.GetUtcNow());
        });
    }

    /// <summary>Writes the answer for the list of runs: <c>{"jobs":[...],"cursor":n,"now":"..."}</c>, the runs that changed after <c>since</c> (the global cursor), waiting as <see cref="WriteAnswerAsync"/> does. Checks nothing about who asks.</summary>
    public Task WriteListAsync(HttpContext ctx) => ListAnswerAsync(ctx, null);

    // the door of the hub: only the app's own runs, without the actor
    internal Task WriteDoorListAsync(HttpContext ctx, string doorKey) => ListAnswerAsync(ctx, doorKey);

    private static bool IsPerson(string? actor) => actor is not null && Guid.TryParse(actor, out _);

    private async Task ListAnswerAsync(HttpContext ctx, string? doorKey)
    {
        if (!JobJson.Number(ctx, "since", out var since) || !JobJson.Seconds(ctx, out var wait)) { await JobJson.Bad(ctx); return; }
        var list = await WaitAsync(async c => { var l = await ListCoreAsync(since, doorKey is not null, c); return l.Runs.Count > 0 ? l : null; }, wait, ctx.RequestAborted, doorKey) ?? new JobRunList([], since);
        await JobJson.Json(ctx, w =>
        {
            w.WriteStartArray("jobs");
            foreach (var r in list.Runs) JobJson.WriteRun(w, r, doorKey is null);
            w.WriteEndArray();
            w.WriteNumber("cursor", list.Cursor);
            w.WriteString("now", clock.GetUtcNow());
        });
    }

    private sealed record Answer(JobRunInfo? Run, List<JobEvent> Events);
}

/// <summary>The query and the JSON of the answers of <see cref="JobRuns"/>.</summary>
internal static class JobJson
{
    public static bool Number(HttpContext ctx, string name, out long value)
    {
        value = 0;
        var raw = ctx.Request.Query[name];
        if (raw.Count == 0) return true;
        return raw.Count == 1 && long.TryParse(raw[0], NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    public static bool Seconds(HttpContext ctx, out TimeSpan wait)
    {
        wait = TimeSpan.Zero;
        var raw = ctx.Request.Query["wait"];
        if (raw.Count == 0) return true;
        if (raw.Count != 1 || !int.TryParse(raw[0], NumberStyles.None, CultureInfo.InvariantCulture, out var s)) return false;
        wait = TimeSpan.FromSeconds(Math.Min(s, JobRuns.MaxWaitSeconds));
        return true;
    }

    public static Task Bad(HttpContext ctx) => Fail(ctx, 400, "bad_request", "since, job and wait are whole numbers.");

    public static Task NotFound(HttpContext ctx) => Fail(ctx, 404, "not_found", "No such job.");

    public static async Task Fail(HttpContext ctx, int status, string code, string message)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { error = code, message }), ctx.RequestAborted);
    }

    public static async Task Json(HttpContext ctx, Action<Utf8JsonWriter> body)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) { w.WriteStartObject(); body(w); w.WriteEndObject(); }
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        await ctx.Response.Body.WriteAsync(ms.ToArray(), ctx.RequestAborted);
    }

    public static void WriteRun(Utf8JsonWriter w, JobRunInfo r, bool withActor)
    {
        w.WriteStartObject();
        w.WriteNumber("id", r.Id); w.WriteString("kind", r.Kind); w.WriteString("title", r.Title);
        if (r.Subject is not null) w.WriteString("subject", r.Subject);
        if (withActor && r.Actor is not null) w.WriteString("actor", r.Actor);
        w.WriteString("state", r.State);
        if (r.Outcome is not null) w.WriteString("outcome", r.Outcome);
        w.WriteStartArray("steps");
        foreach (var s in r.Steps) { w.WriteStartObject(); w.WriteString("key", s.Key); w.WriteNumber("weight", s.Weight); w.WriteEndObject(); }
        w.WriteEndArray();
        w.WriteNumber("seq", r.LastSeq); w.WriteString("createdAt", r.CreatedAt);
        if (r.FinishedAt is { } f) w.WriteString("finishedAt", f);
        w.WriteEndObject();
    }

    public static void WriteEvent(Utf8JsonWriter w, JobEvent e)
    {
        w.WriteStartObject();
        w.WriteNumber("seq", e.Seq); w.WriteString("at", e.At); w.WriteString("kind", e.Kind);
        if (e.Step is not null) w.WriteString("step", e.Step);
        if (e.StepState is not null) w.WriteString("stepState", e.StepState);
        if (e.Done is { } d) w.WriteNumber("done", d);
        if (e.Total is { } t) w.WriteNumber("total", t);
        if (e.Unit is not null) w.WriteString("unit", e.Unit);
        if (e.GapWhat is not null) w.WriteString("gapWhat", e.GapWhat);
        if (e.GapSeconds is { } g) w.WriteNumber("gapSeconds", g);
        if (e.Outcome is not null) w.WriteString("outcome", e.Outcome);
        w.WriteEndObject();
    }
}
