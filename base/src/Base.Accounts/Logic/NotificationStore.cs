using System.Text.Json;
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
        select id, app, kind, title, body, link, level, created_at, read_at is not null, actions::text, icon_app, from_name
        from notifications
        where user_id = $1 and ($2::bigint is null or id < $2) and ($3::bigint is null or id = $3)
        order by id desc limit $4
        """;

    public const string UnreadSql = "select count(*) from notifications where user_id = $1 and read_at is null";

    public static NotificationRow ReadRow(NpgsqlDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.TextOrNull(5), r.GetString(6), r.Time(7), r.GetBoolean(8), ReadActions(r.TextOrNull(9)), r.TextOrNull(10), r.TextOrNull(11));

    private static IReadOnlyList<NotificationAction>? ReadActions(string? json)
    {
        if (json is null) return null;
        using var doc = JsonDocument.Parse(json);
        return [.. doc.RootElement.EnumerateArray().Select(a => new NotificationAction(
            a.GetProperty("text").GetString()!, a.GetProperty("path").GetString()!, a.GetProperty("kind").GetString()!,
            a.TryGetProperty("icon", out var icon) ? icon.GetString() : null,
            a.TryGetProperty("confirms", out var confirms) ? confirms.GetString() : null))];
    }

    private static string? WriteActions(IReadOnlyList<NotificationAction>? actions)
    {
        if (actions is not { Count: > 0 }) return null;
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartArray();
            foreach (var a in actions)
            {
                w.WriteStartObject();
                w.WriteString("text", a.Text.Trim());
                w.WriteString("path", a.Path);
                w.WriteString("kind", a.Kind);
                if (a.Icon is not null) w.WriteString("icon", a.Icon);
                if (a.Confirms is not null) w.WriteString("confirms", a.Confirms);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// Stores one notification and returns its id and the number of unread the person has now. A notification with the same kind and key replaces the earlier one (it is deleted first), and the older rows beyond
    /// <see cref="NotificationRules.Keep"/> go in the same transaction, so the table of a person never grows past the cap. The buttons of the draft are stored only with <paramref name="ownActions"/> (decision 949), which only the app's own
    /// <c>Notifier</c> says: whatever else puts a notification here (a hub passing on another app's message) has its buttons dropped, so no other app places a button that posts here.
    /// </summary>
    public static async ValueTask<(long Id, int Unread)> AddAsync(SqlTx tx, Guid person, string app, NotificationDraft d, CancellationToken ct, DateTimeOffset? heldUntil = null, bool ownActions = false)
    {
        if (d.Key is not null) await tx.ExecAsync("delete from notifications where user_id = $1 and app = $2 and kind = $3 and key = $4", ct, person, app, d.Kind, d.Key);
        var ids = await tx.QueryAsync("""
            insert into notifications (user_id, app, kind, key, title, body, link, level, held_until, actions, icon_app, from_name) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10::jsonb, $11, $12) returning id
            """, static r => r.GetInt64(0), ct, person, app, d.Kind, d.Key, d.Title.Trim(), d.Body, d.Link, d.Level, heldUntil, ownActions ? WriteActions(d.Actions) : null, d.IconApp, d.FromName?.Trim());
        await tx.ExecAsync("""
            delete from notifications where user_id = $1 and id < coalesce((select min(id) from (select id from notifications where user_id = $1 order by id desc limit $2) k), 0)
            """, ct, person, NotificationRules.Keep);
        var unread = await tx.QueryAsync(UnreadSql, static r => (int)r.GetInt64(0), ct, person);
        return (ids[0], unread[0]);
    }

    /// <summary>
    /// The person answered with a button (decision 949): when the notification is theirs, still has buttons and one of them posts to <paramref name="path"/> (the decoded path of the request, without its query), it is read and its buttons
    /// go. False: nothing changed (not theirs, answered already, replaced, or another page).
    /// </summary>
    public static async ValueTask<bool> AnswerAsync(SqlTx tx, Guid person, long id, string path, CancellationToken ct)
    {
        var stored = await tx.QueryAsync("select actions::text from notifications where user_id = $1 and id = $2 and actions is not null for update", static r => r.GetString(0), ct, person, id);
        if (stored.Count == 0 || !ReadActions(stored[0])!.Any(a => string.Equals(Uri.UnescapeDataString(a.Path.Split('?')[0]), path, StringComparison.OrdinalIgnoreCase))) return false;
        await tx.ExecAsync("update notifications set actions = null, read_at = coalesce(read_at, now()) where user_id = $1 and id = $2", ct, person, id);
        return true;
    }

    /// <summary>What a notification asked is settled (decision 949): the person's rows of this app, kind and key are read and have no buttons any more; the number that changed.</summary>
    public static async ValueTask<int> ResolveAsync(SqlTx tx, Guid person, string app, string kind, string key, CancellationToken ct) =>
        await tx.ExecAsync("update notifications set actions = null, read_at = coalesce(read_at, now()) where user_id = $1 and app = $2 and kind = $3 and key = $4 and (actions is not null or read_at is null)", ct, person, app, kind, key);

    /// <summary>What waits for the end of the person's quiet hours: how many unread notices are held, and when the first of them comes (<c>$1</c> the person).</summary>
    public const string WaitingSql = "select count(*), min(held_until) from notifications where user_id = $1 and held_until is not null and read_at is null";

    public static NotificationWaiting ReadWaiting(NpgsqlDataReader r) => new((int)r.GetInt64(0), r.IsDBNull(1) ? null : r.Time(1));

    /// <summary>
    /// Takes every held notification whose time has come (<c>$1</c> is now) in ONE statement and says, per person, how many of them are still unread: that is the count of the summary. The rows are released in the same statement,
    /// so a second worker or a restart can never take them again (a summary is told once; a crash between the claim and the push loses the push, never doubles it, and the bell has every row anyway).
    /// </summary>
    public const string ClaimDueSql = """
        with c as (update notifications set held_until = null where held_until <= $1 returning user_id, read_at)
        select user_id, count(*) filter (where read_at is null) from c group by user_id
        """;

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
