using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The notifications of the people (migration <c>019</c>, decision 399, SHELL-05). A row belongs to one person and every statement names that person (DATA-03); an input that is not the caller's is "not found". Writes take the transaction of the
/// write that calls (SVC-01); a read is a statement for the request's read connection. The store knows no live channel and no sink: <c>Notifier</c> of the web module tells them after the commit.
/// </summary>
public static class NotificationStore
{
    /// <summary>The newest of a person, paged by the id of the oldest seen (<c>$2</c>, null for the first page) or one by its id (<c>$3</c>); the number of unread comes in the same batch.</summary>
    public const string ListSql = """
        select id, app, kind, title, body, link, level, created_at, read_at is not null
        from notifications
        where user_id = $1 and ($2::bigint is null or id < $2) and ($3::bigint is null or id = $3)
        order by id desc limit $4
        """;

    public const string UnreadSql = "select count(*) from notifications where user_id = $1 and read_at is null";

    public static NotificationRow ReadRow(NpgsqlDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.TextOrNull(5), r.GetString(6), r.Time(7), r.GetBoolean(8));

    /// <summary>
    /// Stores one notification and returns its id and the number of unread the person has now. A notification with the same kind and key replaces the earlier one (it is deleted first), and the older rows beyond
    /// <see cref="NotificationRules.Keep"/> go in the same transaction, so the table of a person never grows past the cap.
    /// </summary>
    public static async ValueTask<(long Id, int Unread)> AddAsync(SqlTx tx, Guid person, string app, NotificationDraft d, CancellationToken ct)
    {
        if (d.Key is not null) await tx.ExecAsync("delete from notifications where user_id = $1 and app = $2 and kind = $3 and key = $4", ct, person, app, d.Kind, d.Key);
        var ids = await tx.QueryAsync("""
            insert into notifications (user_id, app, kind, key, title, body, link, level) values ($1, $2, $3, $4, $5, $6, $7, $8) returning id
            """, static r => r.GetInt64(0), ct, person, app, d.Kind, d.Key, d.Title.Trim(), d.Body, d.Link, d.Level);
        await tx.ExecAsync("""
            delete from notifications where user_id = $1 and id < coalesce((select min(id) from (select id from notifications where user_id = $1 order by id desc limit $2) k), 0)
            """, ct, person, NotificationRules.Keep);
        var unread = await tx.QueryAsync(UnreadSql, static r => (int)r.GetInt64(0), ct, person);
        return (ids[0], unread[0]);
    }

    /// <summary>Marks one of the person's notifications read (it stays read when it was). False: no such notification of theirs.</summary>
    public static async ValueTask<bool> MarkReadAsync(SqlTx tx, Guid person, long id, CancellationToken ct) =>
        await tx.ExecAsync("update notifications set read_at = coalesce(read_at, now()) where user_id = $1 and id = $2", ct, person, id) == 1;

    /// <summary>Marks every unread one of the person read; the number that changed.</summary>
    public static async ValueTask<int> MarkAllReadAsync(SqlTx tx, Guid person, CancellationToken ct) =>
        await tx.ExecAsync("update notifications set read_at = now() where user_id = $1 and read_at is null", ct, person);

    /// <summary>Deletes one of the person's notifications. False: no such notification of theirs.</summary>
    public static async ValueTask<bool> DismissAsync(SqlTx tx, Guid person, long id, CancellationToken ct) =>
        await tx.ExecAsync("delete from notifications where user_id = $1 and id = $2", ct, person, id) == 1;

    /// <summary>Deletes every notification of the person; the number that went.</summary>
    public static async ValueTask<int> ClearAsync(SqlTx tx, Guid person, CancellationToken ct) =>
        await tx.ExecAsync("delete from notifications where user_id = $1", ct, person);
}
