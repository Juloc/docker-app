using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>One change of an AI as the page shows it (<see cref="AiChangeStore.ListSql"/>): the call it belongs to, the thing, before and after as JSON text, the time the call was undone (<c>UndoneAt</c>, set on every change of the call), and the archive of a delete with whether it was restored and whether the archived row still exists (<c>ArchiveKept</c>: false once the purge took it, then nothing can be restored).</summary>
public sealed record AiChangeRow(long Id, long CallLine, DateTimeOffset At, string Tool, string Kind, string Entity, string EntityId, string? Before, string? After, Guid? ArchiveId, DateTimeOffset? RestoredAt, bool ArchiveKept, DateTimeOffset? UndoneAt = null);

/// <summary>A change to store: the strings are JSON text already cleaned and cut by the caller (the base's tool door).</summary>
public sealed record AiChangeEntry(string Kind, string Entity, string EntityId, string? Before, string? After, Guid? ArchiveId);

/// <summary>What <see cref="AiChangeStore.ClaimRestoreAsync"/> claimed: the delete tool (it names the restore service), the thing and the row as it was archived.</summary>
public sealed record AiRestoreClaim(string Tool, string Entity, string EntityId, string Content);

/// <summary>A person's AI made changes that no notice told about yet: the count, the first and the last of them (<see cref="AiChangeStore.DueNoticesAsync"/>).</summary>
public sealed record AiDueNotice(Guid UserId, string Person, int Count, DateTimeOffset Since, long LastId);

/// <summary>
/// The changes of an AI and its archive of deleted rows (migration <c>015</c>, decision 375, TOOL-06). Writes take the transaction of the write they tell about (SVC-01); every statement names the person (DATA-03). The store knows no tools and no
/// secrets: the tool door cleans and cuts what it gives. A restore is claimed once (<see cref="ClaimRestoreAsync"/>) inside the very transaction of the restore, so a restore that fails takes its claim back with the rollback.
/// </summary>
public static class AiChangeStore
{
    /// <summary>How many changes of a person stay (the older ones go when a new call writes), and how many rows one person may hold in the archive: a delete that would pass the second is refused and rolled back, so nothing is ever lost for room.</summary>
    public const int KeepChanges = 500, MaxArchive = 2000;

    /// <summary>The largest a stored side of a change is (characters of JSON text) and the largest an archived row is: an archived row is never cut (the restore would not be the row), so one above the limit is refused.</summary>
    public const int MaxSideChars = 16_000, MaxRowChars = 262_144;

    /// <summary>The newest changes of one person, with the state of the archive of a delete (one statement on the request's read connection).</summary>
    public const string ListSql = """
        select c.id, c.call_line, c.at, c.tool, c.kind, c.entity, c.entity_id, c.before_json::text, c.after_json::text, c.archive_id, a.restored_at, a.id is not null, c.undone_at
        from ai_changes c left join ai_archive a on a.id = c.archive_id and a.user_id = c.user_id
        where c.user_id = $1 order by c.id desc limit $2
        """;

    /// <summary>One change of one person by its id (the same columns).</summary>
    public const string OneSql = """
        select c.id, c.call_line, c.at, c.tool, c.kind, c.entity, c.entity_id, c.before_json::text, c.after_json::text, c.archive_id, a.restored_at, a.id is not null, c.undone_at
        from ai_changes c left join ai_archive a on a.id = c.archive_id and a.user_id = c.user_id
        where c.user_id = $1 and c.id = $2
        """;

    public static AiChangeRow ReadRow(NpgsqlDataReader r) =>
        new(r.GetInt64(0), r.GetInt64(1), r.Time(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.TextOrNull(7), r.TextOrNull(8), r.IsDBNull(9) ? null : r.GetGuid(9), r.IsDBNull(10) ? null : r.Time(10), r.GetBoolean(11), r.IsDBNull(12) ? null : r.Time(12));

    /// <summary>
    /// Writes the changes of one call, inside the transaction of the write (ONE statement: all the rows, and the trim of the older rows of this person to <see cref="KeepChanges"/>; the change of a delete whose archived row still waits for a restore is never trimmed, it is the only way to the Restore button). The archive itself has its own age limit (<see cref="PurgeAsync"/>).
    /// </summary>
    public static async ValueTask AddChangesAsync(SqlTx tx, Guid person, long callLine, DateTimeOffset now, string tool, IReadOnlyList<AiChangeEntry> entries, CancellationToken ct)
    {
        if (entries.Count == 0) return;
        await tx.ExecAsync("""
            with added as (
              insert into ai_changes (user_id, call_line, at, tool, kind, entity, entity_id, before_json, after_json, archive_id)
              select $1, $2, $3, $4, t.kind, t.entity, t.eid, t.before_json::jsonb, t.after_json::jsonb, t.archive
              from unnest($5::text[], $6::text[], $7::text[], $8::text[], $9::text[], $10::uuid[]) as t(kind, entity, eid, before_json, after_json, archive)
            )
            delete from ai_changes c where c.user_id = $1 and c.id < coalesce((select min(id) from (select id from ai_changes where user_id = $1 order by id desc limit $11) k), 0)
              and not exists (select 1 from ai_archive a where a.id = c.archive_id and a.user_id = c.user_id and a.restored_at is null)
            """, ct, person, callLine, now, tool,
            (object)entries.Select(e => e.Kind).ToArray(), (object)entries.Select(e => e.Entity).ToArray(), (object)entries.Select(e => e.EntityId).ToArray(),
            (object)entries.Select(e => e.Before).ToArray(), (object)entries.Select(e => e.After).ToArray(), (object)entries.Select(e => e.ArchiveId).ToArray(), KeepChanges - entries.Count);
    }

    /// <summary>
    /// Keeps a deleted row in the archive, inside the transaction of the delete (TOOL-06): false when the person already holds <see cref="MaxArchive"/> rows (the caller then refuses the delete: nothing is deleted without a copy). The row is exactly the JSON text
    /// the delete service gave.
    /// </summary>
    public static async ValueTask<bool> AddArchiveAsync(SqlTx tx, Guid person, Guid id, DateTimeOffset now, string tool, string entity, string entityId, string content, CancellationToken ct) =>
        await tx.ExecAsync("""
            insert into ai_archive (id, user_id, at, tool, entity, entity_id, content)
            select $1, $2, $3, $4, $5, $6, $7::jsonb where (select count(*) from ai_archive where user_id = $2) < $8
            """, ct, id, person, now, tool, entity, entityId, content, MaxArchive) == 1;

    /// <summary>
    /// Claims the restore of one archived row of the person inside the caller's transaction: the row must be the person's, and not restored before; it is marked restored (the claim) and returned. Two presses at once cannot both claim it (an advisory lock on the row,
    /// and the update itself runs only for a row that is not marked). Null: no such row, not theirs, or already restored.
    /// </summary>
    public static async ValueTask<AiRestoreClaim?> ClaimRestoreAsync(SqlTx tx, Guid person, Guid archive, DateTimeOffset now, CancellationToken ct)
    {
        await tx.ExecAsync("select pg_advisory_xact_lock(hashtextextended('ai.restore:' || $1::text, 0))", ct, archive);
        var rows = await tx.QueryAsync("update ai_archive set restored_at = $3 where id = $1 and user_id = $2 and restored_at is null returning tool, entity, entity_id, content::text",
            static r => new AiRestoreClaim(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)), ct, archive, person, now);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>The state of the undo of each call of a person that has changes: the call line and whether it was undone (every change of a call carries the same mark). A call without a row here has no change, so no undo is offered for it (decision 383).</summary>
    public const string UndoStateSql = "select call_line, bool_or(undone_at is not null) from ai_changes where user_id = $1 group by call_line";

    /// <summary>
    /// Claims the undo of one call of the person inside the caller's transaction, which is the transaction of the undo itself (decision 383): the changes of the call that are not undone yet get <c>undone_at</c>, and true is returned when there were any.
    /// So a failed undo (an error or an exception) rolls the mark back with it and the person may press again, and a crash between the mark and the undo cannot happen. The call line must still be the person's own <c>tool.call</c> line of
    /// <paramref name="tool"/> that ran in the mode <c>do_and_tell</c> with <paramref name="id"/> (checked again here, inside the transaction). Two presses at once cannot both claim it: the update waits for the row lock of the first and then finds the rows marked
    /// (read committed re-reads the row), so no advisory lock is needed.
    /// </summary>
    public static async ValueTask<bool> ClaimUndoAsync(SqlTx tx, Guid person, long callLine, string tool, Guid id, DateTimeOffset now, CancellationToken ct)
    {
        var lines = await tx.QueryAsync("select detail from account_audit where id = $1 and user_id = $2 and event = $3", static r => r.GetString(0), ct, callLine, person, AuditStore.ToolCallEvent);
        if (lines.Count != 1) return false;
        var d = AuditStore.Details(lines[0]);
        if (d.GetValueOrDefault("mode") != "do_and_tell" || d.GetValueOrDefault("result") != "ok" || d.GetValueOrDefault("tool") != tool || !Guid.TryParse(d.GetValueOrDefault("id"), out var made) || made != id) return false;
        return await tx.ExecAsync("update ai_changes set undone_at = $3 where user_id = $1 and call_line = $2 and undone_at is null", ct, person, callLine, now) > 0;
    }

    /// <summary>
    /// The archived row of the person that waits for a restore, to look at before the claim (a read on the request's connection): null when it is not theirs, gone or restored already. The claim itself is <see cref="ClaimRestoreAsync"/>, inside the write that restores.
    /// </summary>
    public static async ValueTask<AiRestoreClaim?> ReadWaitingAsync(SqlScope sql, Guid person, Guid archive, CancellationToken ct)
    {
        var rows = await sql.QueryAsync("select tool, entity, entity_id, content::text from ai_archive where id = $1 and user_id = $2 and restored_at is null",
            static r => new AiRestoreClaim(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)), ct, archive, person);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>
    /// Deletes what is older than <paramref name="before"/>: the changes and the archived rows (the keep time of the setting <c>ai.keepDays</c>). Only old rows go: a row written after the limit is never touched. Returns how many of each.
    /// </summary>
    public static async Task<(int Archived, int Changes)> PurgeAsync(NpgsqlDataSource db, DateTimeOffset before, CancellationToken ct)
    {
        var archived = await db.ExecAsync("delete from ai_archive where at < $1", ct, before);
        var changes = await db.ExecAsync("delete from ai_changes where at < $1", ct, before);
        return (archived, changes);
    }

    /// <summary>
    /// The people whose AI made changes that no notice told about, whose first such change is older than <paramref name="window"/> (so the notice is ONE for the whole stretch and a person is told at most once per window), with the count and the newest row
    /// at the time of the look: <see cref="MarkNoticedAsync"/> marks up to that row, so a change made while the notice goes out is told by the next one.
    /// </summary>
    public static async Task<IReadOnlyList<AiDueNotice>> DueNoticesAsync(NpgsqlDataSource db, DateTimeOffset now, TimeSpan window, CancellationToken ct) =>
        await db.QueryAsync("""
            select c.user_id, u.name, count(*)::int, min(c.at), max(c.id)
            from ai_changes c join users u on u.id = c.user_id
            where not c.noticed group by c.user_id, u.name having min(c.at) <= $1 order by min(c.at)
            """, static r => new AiDueNotice(r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.Time(3), r.GetInt64(4)), ct, now - window);

    /// <summary>Marks the changes of a person up to and including <paramref name="lastId"/> as told.</summary>
    public static async Task MarkNoticedAsync(NpgsqlDataSource db, Guid person, long lastId, CancellationToken ct) =>
        await db.ExecAsync("update ai_changes set noticed = true where user_id = $1 and id <= $2 and not noticed", ct, person, lastId);

    /// <summary>The names of the people who hold the administrator role (the notice is for them).</summary>
    public static async Task<IReadOnlyList<string>> AdministratorsAsync(NpgsqlDataSource db, CancellationToken ct) =>
        await db.QueryAsync("select name from users where $1 = any(roles) order by lower(name)", static r => r.GetString(0), ct, Roles.Admin);
}
