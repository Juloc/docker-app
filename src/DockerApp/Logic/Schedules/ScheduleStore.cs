using Base.Data;
using Npgsql;

namespace DockerApp.Schedules;

/// <summary>
/// The schedules and their runs (decision 91): plain SQL, every method takes the read scope or the transaction of the caller and never opens one (SVC-01). The rows are the machine's, not a person's: the permission of the service is the owner
/// check (DATA-03), as for the history and the marks of the updates.
/// </summary>
public sealed class ScheduleStore
{
    private const string Columns = "id, name, kind, target, freq, weekday, month_day, hour, minute, paused, created_at, created_by, next_run_at, next_zone";

    private static ScheduleRow Row(NpgsqlDataReader r, int o = 0) => new(r.GetGuid(o), r.GetString(o + 1), r.GetString(o + 2), r.IsDBNull(o + 3) ? null : r.GetString(o + 3),
        new ScheduleWhen(r.GetString(o + 4), r.IsDBNull(o + 5) ? null : r.GetInt32(o + 5), r.IsDBNull(o + 6) ? null : r.GetInt32(o + 6), r.GetInt32(o + 7), r.GetInt32(o + 8)),
        r.GetBoolean(o + 9), r.GetFieldValue<DateTimeOffset>(o + 10), r.GetString(o + 11), r.IsDBNull(o + 12) ? null : r.GetFieldValue<DateTimeOffset>(o + 12), r.IsDBNull(o + 13) ? null : r.GetString(o + 13));

    private const string RunColumns = "id, schedule_id, started_at, finished_at, result, by_hand, freed, history_id";

    private static ScheduleRun Run(NpgsqlDataReader r, int o = 0) => new(r.GetInt64(o), r.GetGuid(o + 1), r.GetFieldValue<DateTimeOffset>(o + 2), r.IsDBNull(o + 3) ? null : r.GetFieldValue<DateTimeOffset>(o + 3),
        r.GetString(o + 4), r.GetBoolean(o + 5), r.IsDBNull(o + 6) ? null : r.GetInt64(o + 6), r.IsDBNull(o + 7) ? null : r.GetInt64(o + 7));

    /// <summary>Every schedule with its last run, by name (at most <see cref="ScheduleRules.MaxSchedules"/> exist).</summary>
    public async ValueTask<List<ScheduleLine>> ListAsync(SqlScope sql, CancellationToken ct) =>
        await sql.QueryAsync($"""
            select s.{Columns.Replace(", ", ", s.")}, r.id, r.schedule_id, r.started_at, r.finished_at, r.result, r.by_hand, r.freed, r.history_id
            from schedules s
            left join lateral (select * from schedule_runs where schedule_id = s.id order by id desc limit 1) r on true
            order by s.name limit {ScheduleRules.MaxSchedules}
            """, r => new ScheduleLine(Row(r), r.IsDBNull(14) ? null : Run(r, 14)), ct);

    public async ValueTask<ScheduleRow?> FindAsync(SqlScope sql, Guid id, CancellationToken ct) =>
        (await sql.QueryAsync($"select {Columns} from schedules where id = $1", r => Row(r), ct, id)).FirstOrDefault();

    public async ValueTask<ScheduleRow?> FindAsync(SqlTx tx, Guid id, CancellationToken ct) =>
        (await tx.QueryAsync($"select {Columns} from schedules where id = $1", r => Row(r), ct, id)).FirstOrDefault();

    /// <summary>The schedules that are on (not paused): what the worker looks at every minute.</summary>
    public async ValueTask<List<ScheduleRow>> ActiveAsync(SqlTx tx, CancellationToken ct) =>
        await tx.QueryAsync($"select {Columns} from schedules where not paused order by next_run_at nulls first limit {ScheduleRules.MaxSchedules}", r => Row(r), ct);

    public async ValueTask<List<ScheduleRun>> RunsAsync(SqlScope sql, Guid id, int count, CancellationToken ct) =>
        await sql.QueryAsync($"select {RunColumns} from schedule_runs where schedule_id = $1 order by id desc limit $2", r => Run(r), ct, id, count);

    public async ValueTask<int> CountAsync(SqlTx tx, CancellationToken ct) =>
        (await tx.QueryAsync("select count(*)::int from schedules", r => r.GetInt32(0), ct)).Single();

    public async ValueTask<bool> NameTakenAsync(SqlTx tx, string name, Guid? except, CancellationToken ct) =>
        (await tx.QueryAsync("select exists (select 1 from schedules where name = $1 and id is distinct from $2::uuid)", r => r.GetBoolean(0), ct, name, except)).Single();

    public async ValueTask InsertAsync(SqlTx tx, ScheduleRow s, CancellationToken ct) =>
        await tx.ExecAsync("insert into schedules (id, name, kind, target, freq, weekday, month_day, hour, minute, paused, created_at, created_by, next_run_at, next_zone) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)", ct,
            s.Id, s.Name, s.Kind, s.Target, s.When.Freq, s.When.Weekday, s.When.MonthDay, s.When.Hour, s.When.Minute, s.Paused, s.CreatedAt, s.CreatedBy, s.NextRunAt, s.NextZone);

    /// <summary>A change of what, when and how it is called; the next run is worked out again by the caller.</summary>
    public async ValueTask<bool> UpdateAsync(SqlTx tx, ScheduleRow s, CancellationToken ct) =>
        await tx.ExecAsync("update schedules set name = $2, kind = $3, target = $4, freq = $5, weekday = $6, month_day = $7, hour = $8, minute = $9, next_run_at = $10, next_zone = $11 where id = $1", ct,
            s.Id, s.Name, s.Kind, s.Target, s.When.Freq, s.When.Weekday, s.When.MonthDay, s.When.Hour, s.When.Minute, s.NextRunAt, s.NextZone) > 0;

    public async ValueTask<bool> SetPausedAsync(SqlTx tx, Guid id, bool paused, DateTimeOffset? next, string? zone, CancellationToken ct) =>
        await tx.ExecAsync("update schedules set paused = $2, next_run_at = $3, next_zone = $4 where id = $1", ct, id, paused, next, zone) > 0;

    /// <summary>The next run (and the zone it was worked out in) after a run, a skipped run or a change of the zone.</summary>
    public async ValueTask SetNextAsync(SqlTx tx, Guid id, DateTimeOffset? next, string? zone, CancellationToken ct) =>
        await tx.ExecAsync("update schedules set next_run_at = $2, next_zone = $3 where id = $1 and not paused", ct, id, next, zone);

    public async ValueTask<bool> DeleteAsync(SqlTx tx, Guid id, CancellationToken ct) =>
        await tx.ExecAsync("delete from schedules where id = $1", ct, id) > 0;

    /// <summary>The line of a run that begins ("running"); the id of the run.</summary>
    public async ValueTask<long> BeginRunAsync(SqlTx tx, Guid id, DateTimeOffset at, bool byHand, CancellationToken ct) =>
        (await tx.QueryAsync("insert into schedule_runs (schedule_id, started_at, by_hand) values ($1, $2, $3) returning id", r => r.GetInt64(0), ct, id, at, byHand)).Single();

    /// <summary>The end of a run, and the trim to the last <see cref="ScheduleRules.KeepRuns"/> runs of that schedule.</summary>
    public async ValueTask EndRunAsync(SqlTx tx, long run, Guid id, DateTimeOffset at, string result, long? freed, long? historyId, CancellationToken ct)
    {
        await tx.ExecAsync("update schedule_runs set finished_at = $2, result = $3, freed = $4, history_id = $5 where id = $1", ct, run, at, result.Length > 100 ? result[..100] : result, freed, historyId);
        await tx.ExecAsync("delete from schedule_runs where schedule_id = $1 and id not in (select id from schedule_runs where schedule_id = $1 order by id desc limit $2)", ct, id, ScheduleRules.KeepRuns);
    }

    /// <summary>Runs that say "running" when the app starts are the ones it stopped in: they end as "interrupted".</summary>
    public async ValueTask InterruptedAsync(SqlTx tx, DateTimeOffset at, CancellationToken ct) =>
        await tx.ExecAsync("update schedule_runs set finished_at = $1, result = 'interrupted' where result = 'running'", ct, at);
}
