using Base.Data;
using Npgsql;

namespace DockerApp.Events;

/// <summary>
/// The messages that wait for JulOS (slice 7, decision 75; the shape of the outbox in the base's CONTRACT: at most 100 waiting, none older than 24 hours): plain SQL, every method takes the transaction or the scope of the caller. A row is a code, a
/// container and a path of this app, never a text of Docker or a log line. The rows are the machine's, not a person's (DATA-03: the permission of the service is the owner check).
/// </summary>
public sealed class OutboxStore
{
    public const int MaxWaiting = 100;
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private static OutboxMessage Read(NpgsqlDataReader r) =>
        new(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), r.GetString(6), r.GetInt32(7));

    private const string Columns = "id, at, what, subject, stack, severity, link, attempts";

    /// <summary>Queues a message and drops what is too old or too many (the newest 100 stay).</summary>
    public ValueTask AddAsync(SqlTx tx, FoundEvent found, long historyId, DateTimeOffset now, CancellationToken ct) =>
        AddAsync(tx, EventRules.Action(found.Kind), found.Container, found.Stack, EventRules.Severity(found.Kind), "/containers/" + found.Container, historyId, now, ct);

    /// <summary>The same for any kind of message the app tells the owner of (slice 9: an AI opened a terminal): a code, the subject, a path of this app, how bad it is (<c>danger</c> or <c>warn</c>).</summary>
    public async ValueTask AddAsync(SqlTx tx, string what, string subject, string? stack, string severity, string link, long historyId, DateTimeOffset now, CancellationToken ct)
    {
        await tx.ExecAsync("insert into outbox (at, what, subject, stack, severity, link, history_id) values ($1, $2, $3, $4, $5, $6, $7)", ct, now, what, subject, stack, severity, link, historyId);
        await TrimAsync(tx, now, ct);
    }

    private static async ValueTask TrimAsync(SqlTx tx, DateTimeOffset now, CancellationToken ct)
    {
        await tx.ExecAsync("delete from outbox where sent_at is null and at < $1", ct, now - MaxAge);
        await tx.ExecAsync("delete from outbox where sent_at is not null and sent_at < $1", ct, now - TimeSpan.FromDays(7));
        await tx.ExecAsync("delete from outbox where sent_at is null and id not in (select id from outbox where sent_at is null order by id desc limit $1)", ct, MaxWaiting);
    }

    /// <summary>What waits, oldest first (the sender takes them in the order they happened).</summary>
    public async ValueTask<List<OutboxMessage>> WaitingAsync(SqlTx tx, int count, CancellationToken ct) =>
        await tx.QueryAsync($"select {Columns} from outbox where sent_at is null order by id limit $1 for update skip locked", Read, ct, count);

    public async ValueTask SentAsync(SqlTx tx, long id, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("update outbox set sent_at = $2 where id = $1", ct, id, now);

    public async ValueTask TriedAsync(SqlTx tx, long id, CancellationToken ct) =>
        await tx.ExecAsync("update outbox set attempts = attempts + 1 where id = $1", ct, id);

    /// <summary>How many wait and since when (for the settings page).</summary>
    public async ValueTask<(int Waiting, DateTimeOffset? Oldest)> StateAsync(SqlScope sql, CancellationToken ct) =>
        (await sql.QueryAsync("select count(*)::int, min(at) from outbox where sent_at is null", r => (r.GetInt32(0), r.IsDBNull(1) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(1)), ct)).Single();

    /// <summary>Takes away what is too old (the flush calls it every round, so a quiet machine does not keep a day-old message).</summary>
    public async ValueTask ExpireAsync(SqlTx tx, DateTimeOffset now, CancellationToken ct) => await TrimAsync(tx, now, ct);
}
