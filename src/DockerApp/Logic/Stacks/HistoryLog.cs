using Base.Data;

namespace DockerApp.Stacks;

/// <summary>The history of what was done (V1-BUILD "Tables"): a line is written inside the transaction of the caller, so it commits or goes back with the change it tells of (SVC-01: a method takes a transaction, never opens one). A line holds names and codes, never a setting, a file or a log line.</summary>
public sealed class HistoryLog(TimeProvider time)
{
    public async ValueTask<long> AddAsync(SqlTx tx, HistoryEntry e, CancellationToken ct) =>
        (await tx.QueryAsync("insert into history (at, who_kind, who_id, chat, action, stack, target, result, copy_id, undo_state) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) returning id", r => r.GetInt64(0), ct,
            time.GetUtcNow(), e.WhoKind, e.WhoId ?? "", e.Chat, e.Action, e.Stack, e.Target, e.Result ?? "", e.CopyId, e.UndoState)).Single();

    /// <summary>A job that ran on: its line said "started", now it says how it ended.</summary>
    public async ValueTask SetResultAsync(SqlTx tx, long id, string result, CancellationToken ct) =>
        await tx.ExecAsync("update history set result = $2 where id = $1", ct, id, result);
}
