using Base.Data;
using Base.Web;
using DockerApp.Events;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Terminal;

/// <summary>
/// The terminal's rows (slice 9, decision 77): the session and its frames, and the history's two lines (<c>terminal.open</c>, <c>terminal.close</c>). Plain SQL; every method takes the transaction or the scope of the caller and never opens one
/// (SVC-01). A line of the history holds the container, who and the recording's id, never what was typed or shown. The rows are the machine's, not a person's: the permission of the service is the owner check (DATA-03).
/// </summary>
public sealed class TerminalStore(HistoryLog history, HubMessages messages, EventMessages texts)
{
    private static string Cut(string? text, int max) => text is null ? "" : text.Length > max ? text[..max] : text;

    /// <summary>A session opens: its row, and the history line that names it. An AI's session also queues the message that tells the administrators (through the hub, in this transaction) (decision 64).</summary>
    public async ValueTask OpenAsync(SqlTx tx, Guid id, string container, string? stack, Actor who, DateTimeOffset now, DateTimeOffset expires, CancellationToken ct)
    {
        await tx.ExecAsync("insert into terminal_sessions (id, container, stack, who_kind, who_id, chat, started_at, expires_at) values ($1, $2, $3, $4, $5, $6, $7, $8)", ct,
            id, container, stack, who.Kind, Cut(who.Id, 64), who.Chat is null ? null : Cut(who.Chat, 100), now, expires);
        var line = await history.AddAsync(tx, new HistoryEntry(who.Kind, Cut(who.Id, 64), who.Chat is null ? null : Cut(who.Chat, 100), "terminal.open", stack, container, "ok"), ct);
        await tx.ExecAsync("update history set terminal_id = $2 where id = $1", ct, line, id);
        if (who.Kind == "ai") await messages.QueueAsync(tx, texts.AiOpenedTerminal(container, id), ct);
    }

    /// <summary>Frames, in order, from the number <paramref name="first"/> on.</summary>
    public async ValueTask AddFramesAsync(SqlTx tx, Guid id, int first, IReadOnlyList<TerminalFrame> frames, CancellationToken ct)
    {
        for (var i = 0; i < frames.Count; i++)
            await tx.ExecAsync("insert into terminal_frames (session_id, seq, at, dir, bytes, data) values ($1, $2, $3, $4, $5, $6)", ct,
                id, first + i, frames[i].At, frames[i].Dir.ToString(), frames[i].Bytes, frames[i].Data);
    }

    /// <summary>A session ends: its row says how, the history says it ended, and the recording is kept for the days of the setting from now.</summary>
    public async ValueTask CloseAsync(SqlTx tx, Guid id, Actor who, string container, string? stack, string reason, int? exit, long input, long output, bool truncated, DateTimeOffset now, TimeSpan keep, CancellationToken ct)
    {
        await tx.ExecAsync("update terminal_sessions set ended_at = $2, end_reason = $3, exit_code = $4, input_bytes = $5, output_bytes = $6, truncated = $7, expires_at = $8 where id = $1", ct,
            id, now, reason, exit, input, output, truncated, now + keep);
        var line = await history.AddAsync(tx, new HistoryEntry(who.Kind, Cut(who.Id, 64), who.Chat is null ? null : Cut(who.Chat, 100), "terminal.close", stack, container, "ok"), ct);
        await tx.ExecAsync("update history set terminal_id = $2 where id = $1", ct, line, id);
    }

    public async ValueTask<TerminalRecord?> FindAsync(SqlScope sql, Guid id, CancellationToken ct) =>
        (await sql.QueryAsync("select id, container, stack, who_kind, who_id, chat, started_at, ended_at, end_reason, exit_code, input_bytes, output_bytes, truncated, expires_at from terminal_sessions where id = $1",
            r => new TerminalRecord(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetFieldValue<DateTimeOffset>(6),
                r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7), r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetInt32(9), r.GetInt64(10), r.GetInt64(11), r.GetBoolean(12), r.GetFieldValue<DateTimeOffset>(13)),
            ct, id)).FirstOrDefault();

    /// <summary>The output frames in order, the first <paramref name="maxBytes"/> bytes of them (the page shows what the cap kept; a frame that would pass the limit is cut).</summary>
    public async ValueTask<byte[]> OutputAsync(SqlScope sql, Guid id, int maxBytes, CancellationToken ct)
    {
        var rows = await sql.QueryAsync("select data from terminal_frames where session_id = $1 and dir = 'o' order by seq", r => r.IsDBNull(0) ? [] : r.GetFieldValue<byte[]>(0), ct, id);
        var all = new MemoryStream();
        foreach (var data in rows)
        {
            if (all.Length + data.Length > maxBytes) { all.Write(data, 0, (int)(maxBytes - all.Length)); break; }
            all.Write(data, 0, data.Length);
        }
        return all.ToArray();
    }

    /// <summary>The frames of a session that are kept, by direction: how many (for tests and the page's numbers).</summary>
    public async ValueTask<int> CountFramesAsync(SqlScope sql, Guid id, CancellationToken ct) =>
        (await sql.QueryAsync("select count(*)::int from terminal_frames where session_id = $1", r => r.GetInt32(0), ct, id)).Single();

    /// <summary>Takes away the recordings whose time is over (the frames go with them); a session that has not ended is never taken. Returns how many.</summary>
    public async ValueTask<int> ExpireAsync(SqlTx tx, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("delete from terminal_sessions where ended_at is not null and expires_at < $1", ct, now);

    /// <summary>Sessions that were open when the app stopped (a crash): they ended with it. Called once at the start.</summary>
    public async ValueTask<int> CloseLeftOpenAsync(SqlTx tx, DateTimeOffset now, TimeSpan keep, CancellationToken ct) =>
        await tx.ExecAsync("update terminal_sessions set ended_at = $1, end_reason = 'lost', expires_at = $1::timestamptz + $2::interval where ended_at is null", ct, now, keep);
}
