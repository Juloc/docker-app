using Base.Data;
using DockerApp.History;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp;

/// <summary>
/// The history lines of the jobs (V1-BUILD "Tables"): a line says "running" before the work starts and its result when it has ended, each in a short transaction of its own (the job runs far longer than any transaction should). A line that cannot be
/// written is logged and the job goes on: the security history (<c>AuditStore</c>) is what stops an action that cannot be noted, this is the page "History".
/// </summary>
public sealed class JobHistory(NpgsqlDataSource db, HistoryLog history, ILogger<JobHistory> log)
{
    public async Task<long?> BeginAsync(Actor actor, string action, string? stack, string? target)
    {
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            var id = await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id.Length > 64 ? actor.Id[..64] : actor.Id, actor.Chat is { Length: > 100 } c ? c[..100] : actor.Chat, action, stack, target, HistoryRules.Running), CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
            return id;
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            log.LogError(e, "A line of the history could not be written");
            return null;
        }
    }

    /// <summary>The line says how the job ended; <paramref name="copyId"/> and <paramref name="undo"/> (<c>available</c>) say that something was copied that can be put back.</summary>
    public async Task EndAsync(long? id, string result, Guid? copyId = null, string? undo = null)
    {
        if (id is not { } line) return;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            if (copyId is null) await history.SetResultAsync(tx, line, result, CancellationToken.None);
            else await history.SetOutcomeAsync(tx, line, result, copyId, undo, CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            log.LogError(e, "The end of a line of the history could not be written");
        }
    }
}
