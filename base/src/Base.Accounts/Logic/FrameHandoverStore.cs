using System.Security.Cryptography;
using System.Text;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The hand-over of a session to an app in a cross-site frame of a desk (decision 759, the table <c>frame_handovers</c>, migration 029). The window the frame opened signs in through the hub and, with its session, asks for a code: 256 random bits, of which only the SHA-256
/// is stored, valid for <see cref="Lifetime"/>, bound to the person of that session and to that session itself: the code dies with it (the row names the session and is deleted with it), and a trade needs the session to be valid still. The frame trades the code once: the row is deleted by the trade, whether the code was right in time or not, so a code is never tried twice. The new session is the caller's to make.
/// </summary>
public sealed class FrameHandoverStore(NpgsqlDataSource db)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>At most this many codes of a person are alive at once (a code lives a minute: ten a minute).</summary>
    public const int MaxLive = 10;

    public static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    /// <summary>A code for the person of this session, or null when the session is not there (any more). The person and the hub's session are read from the session's row, never from the request.</summary>
    public async Task<string?> IssueAsync(Guid sessionId, DateTimeOffset now, CancellationToken ct = default)
    {
        var code = SessionTokens.New();
        await db.ExecAsync("delete from frame_handovers where expires_at < $1", ct, now);
        // the person's live codes are counted in the same statement that inserts: ten a minute, never more
        var made = await db.ExecAsync(
            "insert into frame_handovers (hash, user_id, hub_sid, expires_at, session_id) select $1, s.user_id, s.hub_sid, $3, s.id from sessions s " +
            "where s.id = $2 and (select count(*) from frame_handovers h where h.user_id = s.user_id and h.expires_at >= $4) < $5", ct, Hash(code), sessionId, now + Lifetime, now, MaxLive);
        return made == 1 ? code : null;
    }

    /// <summary>Trades a code (once): the person and the hub's session it was made for, or null for an unknown, a used or an old code.</summary>
    public async Task<(Guid UserId, string? HubSid)?> RedeemAsync(string? code, DateTimeOffset now, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(code) || code.Length > 100) return null;
        // the session that made the code must be there and valid still (the same condition as every request)
        var rows = await db.QueryAsync(
            $"delete from frame_handovers h where h.hash = $1 returning h.user_id, h.hub_sid, h.expires_at, exists (select 1 from sessions s join users u on u.id = s.user_id where s.id = h.session_id and {SessionStore.Valid})",
            r => (r.GetGuid(0), r.IsDBNull(1) ? null : r.GetString(1), r.Time(2), r.GetBoolean(3)), ct, Hash(code));
        return rows.Count == 1 && rows[0].Item3 >= now && rows[0].Item4 ? (rows[0].Item1, rows[0].Item2) : null;
    }

    public Task<int> PurgeAsync(CancellationToken ct = default) => db.ExecAsync("delete from frame_handovers where expires_at < now()", ct);
}
