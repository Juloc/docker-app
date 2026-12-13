using Base.Core;
using Base.Data;
using Npgsql;

namespace DockerApp.History;

/// <summary>
/// The reading side of the history (decision 69): a page of lines, the newest first, by cursor (LIST-01, never an offset). One statement on the request's read connection. The rows are the machine's (docs/V1-BUILD.md "Tables"); the permission of the
/// service is the owner check (DATA-03).
/// </summary>
public sealed class HistoryStore
{
    public const int MaxLimit = 100;

    private static HistoryLine Read(NpgsqlDataReader r) =>
        new(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetString(8),
            r.IsDBNull(9) ? null : r.GetGuid(9), r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? 0 : r.GetInt64(11), !r.IsDBNull(9) && !r.IsDBNull(12) && r.IsDBNull(13), r.GetInt32(14), r.IsDBNull(15) ? null : r.GetGuid(15));

    /// <summary>The cursor of a line: when it happened and its id (the list is newest first by time, F18). A cursor that is not ours starts at the top.</summary>
    public static (DateTimeOffset At, long Id)? Decode(string? cursor) =>
        Cursor.TryDecode(cursor, 2, out var parts) && long.TryParse(parts[0], out var ticks) && long.TryParse(parts[1], out var id) && id > 0 && ticks > 0 && ticks <= DateTimeOffset.MaxValue.Ticks ? (new DateTimeOffset(ticks, TimeSpan.Zero), id) : null;

    public static string Encode(HistoryLine l) => Cursor.Encode(l.At.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture), l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async ValueTask<HistoryPageView> PageAsync(SqlScope sql, HistoryIn input, string filter, CancellationToken ct)
    {
        var limit = Math.Clamp(input.Limit, 1, MaxLimit);
        var after = Decode(input.Cursor);
        var rows = await sql.QueryAsync(
            """
            select h.id, h.at, h.who_kind, h.who_id, h.chat, h.action, h.stack, h.target, h.result, h.copy_id, h.undo_state, c.size_bytes, c.id, c.removed_at, h.times, t.id
            from history h left join copies c on c.id = h.copy_id left join terminal_sessions t on t.id = h.terminal_id
            where ($1::timestamptz is null or (h.at, h.id) < ($1::timestamptz, $6::bigint)) and ($2::text is null or h.stack = $2)
              and ($3 = 'all' or ($3 = 'actions' and h.who_kind <> 'docker') or ($3 = 'errors' and (h.result = any($4) or h.result like 'failed:%' or (h.result = 'running' and h.at < $7))))
            order by h.at desc, h.id desc limit $5
            """, Read, ct, after?.At, input.Stack, filter, HistoryRules.Failures, limit + 1, after?.Id, DateTimeOffset.UtcNow - HistoryRules.StaleAfter);
        var more = rows.Count > limit;
        var lines = more ? rows[..limit] : rows;
        return new HistoryPageView(lines, more ? Encode(lines[^1]) : null, filter, input.Stack);
    }
}
