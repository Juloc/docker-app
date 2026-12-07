using Base.Data;
using DockerApp.Stacks;

namespace DockerApp.Events;

/// <summary>
/// The events as lines of the history (slice 7, decision 75): plain SQL, every method takes the read scope or the transaction of the caller and never opens one (SVC-01). A line is written by "docker" (action <c>event.&lt;kind&gt;</c>); the same
/// container and kind inside the repeat window is the same line (it counts and moves to the newest moment, and is open again if somebody had marked it as seen). The rows are the machine's, not a person's: the permission of the service is the owner check (DATA-03).
/// </summary>
public sealed class EventStore(HistoryLog history)
{
    /// <summary>Writes a found event: counts a repeat of the line that is still inside the window, or opens a new line.</summary>
    public async ValueTask<RecordedEvent> RecordAsync(SqlTx tx, FoundEvent found, TimeSpan window, DateTimeOffset now, CancellationToken ct)
    {
        var action = EventRules.Action(found.Kind);
        var same = await tx.QueryAsync("select id from history where who_kind = 'docker' and action = $1 and target = $2 and at > $3 order by id desc limit 1 for update", r => r.GetInt64(0), ct, action, found.Container, now - window);
        if (same.Count > 0)
        {
            var times = (await tx.QueryAsync("update history set times = times + 1, at = $2, seen_at = null, seen_by = null where id = $1 returning times", r => r.GetInt32(0), ct, same[0], now)).Single();
            return new RecordedEvent(same[0], times, false);
        }
        var id = await history.AddAsync(tx, new HistoryEntry("docker", "", null, action, found.Stack, found.Container, EventRules.Result(found.Kind)), ct);
        return new RecordedEvent(id, 1, true);
    }

    /// <summary>
    /// Everything besides the live state that needs a look, in ONE trip to the database (the first page has three): the open events, newest first (unseen lines of Docker's, not older than <see cref="EventRules.OpenFor"/>) and the failed updates that
    /// the window still holds back (slice 6: held for three days), one for each stack.
    /// </summary>
    public async ValueTask<NeedList> NeedsAsync(SqlScope sql, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await sql.QueryAsync(
            """
            select 'e', id, action, stack, target, times, at from history where who_kind = 'docker' and seen_at is null and at > $1 and action like 'event.%'
            union all
            select 'u', 0, min(result), stack, null, 0, max(failed_at) from update_failures where failed_at > $2 group by stack
            order by 7 desc limit 200
            """, r => (Kind: r.GetString(0), Id: r.GetInt64(1), Action: r.GetString(2), Stack: r.IsDBNull(3) ? null : r.GetString(3), Target: r.IsDBNull(4) ? null : r.GetString(4), Times: r.GetInt32(5), At: r.GetFieldValue<DateTimeOffset>(6)),
            ct, now - EventRules.OpenFor, now - Updates.UpdateRules.FailureHold);
        return new NeedList(
            [.. rows.Where(r => r.Kind == "e" && EventRules.KindOf(r.Action) is not null && r.Target is not null).Take(100).Select(r => new NeedEvent(r.Id, EventRules.KindOf(r.Action)!.Value, r.Target!, r.Stack, r.Times, r.At))],
            [.. rows.Where(r => r.Kind == "u" && r.Stack is not null).Select(r => new NeedUpdate(r.Stack!, r.Action, r.At))]);
    }

    /// <summary>Marks one open event as seen by a person; false when there is no such open line (gone, not an event, already seen).</summary>
    public async ValueTask<bool> MarkSeenAsync(SqlTx tx, long id, string person, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("update history set seen_at = $2, seen_by = $3 where id = $1 and who_kind = 'docker' and action like 'event.%' and seen_at is null", ct, id, now, person.Length > 64 ? person[..64] : person) > 0;
}
