using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>What a person decided for a write tool (TOOL-03): <see cref="Free"/> it runs when an AI calls it; <see cref="DoAndTell"/> it runs, the history says so and the person may undo it. Without a row the tool asks first.</summary>
public enum FreedMode { Free, DoAndTell }

/// <summary>One freed tool of one person.</summary>
public sealed record FreedTool(string Tool, FreedMode Mode, DateTimeOffset FreedAt);

/// <summary>
/// The freed tools of the people (1.3, TOOL-03), kept by the app because the app enforces them. A row belongs to exactly one person and every statement names that person (DATA-03). The store knows nothing of which tools exist or how dangerous they are: the
/// gate and the services that call it decide that (only a routine tool may be freed). Writes take the transaction of the service that calls (SVC-01); a read is a statement for the request's read connection.
/// </summary>
public sealed class FreedToolStore
{
    /// <summary>The words of the modes in the table.</summary>
    public static string Word(FreedMode mode) => mode == FreedMode.Free ? "free" : "do_and_tell";

    public static FreedMode? Parse(string? word) => word switch { "free" => FreedMode.Free, "do_and_tell" => FreedMode.DoAndTell, _ => null };

    /// <summary>The tools of one person, by name (an installation has a handful at most; the limit is a guard).</summary>
    public const string ListSql = "select tool, mode, freed_at from freed_tools where user_id = $1 order by tool limit 500";

    public static FreedTool ReadRow(NpgsqlDataReader r) => new(r.GetString(0), Parse(r.GetString(1)) ?? FreedMode.Free, r.Time(2));

    /// <summary>What this person decided for one tool, null when it asks first. One statement on the request's read connection.</summary>
    public static async ValueTask<FreedMode?> ModeAsync(SqlScope sql, Guid person, string tool, CancellationToken ct)
    {
        var rows = await sql.QueryAsync("select mode from freed_tools where user_id = $1 and tool = $2", static r => r.GetString(0), ct, person, tool);
        return rows.Count == 1 ? Parse(rows[0]) : null;
    }

    /// <summary>
    /// What this person decided for one tool, read AGAIN inside the transaction of the write that is about to run, and held (<c>for share</c>) until it commits: taking the tool back (a delete of the row) waits for the write that is running, and a write that starts
    /// after sees the row gone, so "ask again" stops a call that was already past the gate (decision 352). Null when the tool asks first.
    /// </summary>
    public static async ValueTask<FreedMode?> ModeInAsync(SqlTx tx, Guid person, string tool, CancellationToken ct)
    {
        var rows = await tx.QueryAsync("select mode from freed_tools where user_id = $1 and tool = $2 for share", static r => r.GetString(0), ct, person, tool);
        return rows.Count == 1 ? Parse(rows[0]) : null;
    }

    /// <summary>
    /// Deletes the rows of tools this app does not have (any more), in one statement, at start (decision 352): a row is keyed by the name of a tool only, so a later tool that took over the name of one that was removed would be free without the person ever having said so.
    /// Returns how many rows went.
    /// </summary>
    public static async Task<int> RemoveUnknownAsync(NpgsqlDataSource db, IReadOnlyCollection<string> known, CancellationToken ct) =>
        await db.ExecAsync("delete from freed_tools where not (tool = any($1))", ct, (object)known.ToArray());

    /// <summary>Frees a tool for the person (or changes how), inside the caller's transaction.</summary>
    public static async ValueTask SetAsync(SqlTx tx, Guid person, string tool, FreedMode mode, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("insert into freed_tools (user_id, tool, mode, freed_at) values ($1, $2, $3, $4) on conflict (user_id, tool) do update set mode = excluded.mode, freed_at = excluded.freed_at", ct, person, tool, Word(mode), now);

    /// <summary>Takes a tool back to "asks first"; false when it was not freed.</summary>
    public static async ValueTask<bool> RemoveAsync(SqlTx tx, Guid person, string tool, CancellationToken ct) =>
        await tx.ExecAsync("delete from freed_tools where user_id = $1 and tool = $2", ct, person, tool) == 1;
}
