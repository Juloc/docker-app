using Base.Data;

namespace DockerApp.Stacks;

/// <summary>The history of what was done (V1-BUILD "Tables"): a line is written inside the transaction of the caller, so it commits or goes back with the change it tells of (SVC-01: a method takes a transaction, never opens one). A line holds names and codes, never a setting, a file or a log line.</summary>
public sealed class HistoryLog(TimeProvider time)
{
    public async ValueTask<long> AddAsync(SqlTx tx, HistoryEntry e, CancellationToken ct) =>
        (await tx.QueryAsync("insert into history (at, who_kind, who_id, chat, action, stack, target, result, copy_id, undo_state) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) returning id", r => r.GetInt64(0), ct,
            time.GetUtcNow(), e.WhoKind, e.WhoId ?? "", e.Chat, e.Action, e.Stack, e.Target, e.Result ?? "", e.CopyId, e.UndoState)).Single();

    /// <summary>A job that ran on: its line said "running", now it says how it ended.</summary>
    public async ValueTask SetResultAsync(SqlTx tx, long id, string result, CancellationToken ct) =>
        await tx.ExecAsync("update history set result = $2 where id = $1", ct, id, result);

    /// <summary>The end of a job that made a copy: the result, the copy it made and whether it can be undone with it (<c>available</c>).</summary>
    public async ValueTask SetOutcomeAsync(SqlTx tx, long id, string result, Guid? copyId, string? undoState, CancellationToken ct) =>
        await tx.ExecAsync("update history set result = $2, copy_id = $3, undo_state = $4 where id = $1", ct, id, result, copyId, undoState);

    /// <summary>The lines whose copy was used to undo them: nothing is left to undo.</summary>
    public async ValueTask UndoDoneAsync(SqlTx tx, Guid copyId, CancellationToken ct) =>
        await tx.ExecAsync("update history set undo_state = 'done' where copy_id = $1 and undo_state = 'available'", ct, copyId);

    /// <summary>The lines whose copy is gone (its time was over): they can no longer be undone.</summary>
    public async ValueTask UndoExpiredAsync(SqlTx tx, Guid copyId, CancellationToken ct) =>
        await tx.ExecAsync("update history set undo_state = 'expired' where copy_id = $1 and undo_state = 'available'", ct, copyId);
}
