using Base.Core;
using Base.Data;

namespace Base.Accounts;

/// <summary>
/// The people a signed-in person may see by name (decision 906): the active people who share at least one group with them, as id and display name only, never the
/// person themselves and never anybody else. One bounded page by cursor on the name (LIST-01).
/// </summary>
public sealed class OwnGroupDirectory
{
    /// <param name="me">The signed-in person: the caller's id, never an input of theirs (DATA-03).</param>
    public async Task<Page<OwnPerson>> ListAsync(ISqlRead sql, Guid me, string? after, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, PageRequest.MaxLimit);
        var from = Cursor.TryDecode(after, 1, out var parts) ? parts[0] : "";
        var rows = await sql.QueryAsync("""
            select u.id, u.name from users u
            where exists (select 1 from person_peers p where p.person_id = $1 and p.peer_id = u.id) and lower(u.name) > $2
            order by lower(u.name) limit $3
            """, static r => new OwnPerson(r.GetGuid(0), r.GetString(1)), ct, me, from, limit + 1);
        return Page<OwnPerson>.From(rows, limit, p => Cursor.Encode(p.Name.ToLowerInvariant()));
    }
}
