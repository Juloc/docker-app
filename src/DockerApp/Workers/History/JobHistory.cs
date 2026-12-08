using Base.Data;
using DockerApp.Events;
using DockerApp.History;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.History;

/// <summary>
/// The history lines of the jobs (V1-BUILD "Tables"): a line says "running" before the work starts and its result when it has ended, each in a short transaction of its own (the job runs far longer than any transaction should). A line that cannot be
/// written is logged and the job goes on: the security history (<c>AuditStore</c>) is what stops an action that cannot be noted, this is the page "History".
/// </summary>
public sealed class JobHistory(NpgsqlDataSource db, HistoryLog history, OwnWork own, ILogger<JobHistory> log)
{
    // the key of the own-work entry of a line that is running, by the line (slice 7: what this app does is no alarm of Docker's)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, long> _work = new();

    public async Task<long?> BeginAsync(Actor actor, string action, string? stack, string? target)
    {
        var work = own.Began(stack, target);                // before the line: the work covers its own first event
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            var id = await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id.Length > 64 ? actor.Id[..64] : actor.Id, actor.Chat is { Length: > 100 } c ? c[..100] : actor.Chat, action, stack, target, HistoryRules.Running), CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
            _work[id] = work;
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
        if (_work.TryRemove(line, out var work)) own.Ended(work);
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
