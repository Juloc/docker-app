using Base.Data;
using Npgsql;

namespace DockerApp.Copies;

/// <summary>
/// The copies (docs/V1-BUILD.md "Tables", decision 69): plain SQL, every method takes the read scope or the transaction of the caller and never opens one (SVC-01). The rows are the machine's, not a person's: the permission of the service
/// (<c>docker.read</c> or <c>docker.write</c>) is the owner check (DATA-03).
/// </summary>
public sealed class CopyStore
{
    private const string Columns = "id, kind, target, path, size_bytes, sha256, created_at, expires_at, removed_at, stack_project, stack_volume, partial";

    private static CopyRow Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetFieldValue<DateTimeOffset>(6), r.GetFieldValue<DateTimeOffset>(7), r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10), r.GetBoolean(11));

    public async ValueTask<CopyRow?> FindAsync(SqlScope sql, Guid id, CancellationToken ct) =>
        (await sql.QueryAsync($"select {Columns} from copies where id = $1", Read, ct, id)).FirstOrDefault();

    public async ValueTask<CopyRow?> FindAsync(SqlTx tx, Guid id, CancellationToken ct) =>
        (await tx.QueryAsync($"select {Columns} from copies where id = $1", Read, ct, id)).FirstOrDefault();

    /// <summary>The moment of the newest copy of each volume that can still be used.</summary>
    public async ValueTask<Dictionary<string, DateTimeOffset>> LastOfVolumesAsync(SqlScope sql, CancellationToken ct) =>
        (await sql.QueryAsync("select target, max(created_at) from copies where kind = 'volume' and removed_at is null group by target", r => (r.GetString(0), r.GetFieldValue<DateTimeOffset>(1)), ct)).ToDictionary(x => x.Item1, x => x.Item2);

    public async ValueTask InsertAsync(SqlTx tx, NewCopy c, CancellationToken ct) =>
        await tx.ExecAsync("insert into copies (id, kind, target, path, size_bytes, sha256, created_at, expires_at, stack_project, stack_volume, partial) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)", ct, c.Id, c.Kind, c.Target, c.Path, c.SizeBytes, c.Sha256, c.CreatedAt, c.ExpiresAt, c.StackProject, c.StackVolume, c.Partial);

    /// <summary>The copies whose time is over and whose file is still kept.</summary>
    public async ValueTask<List<CopyRow>> ExpiredAsync(SqlTx tx, DateTimeOffset now, CancellationToken ct) =>
        await tx.QueryAsync($"select {Columns} from copies where removed_at is null and expires_at <= $1 order by expires_at", Read, ct, now);

    public async ValueTask MarkRemovedAsync(SqlTx tx, Guid id, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("update copies set removed_at = $2 where id = $1 and removed_at is null", ct, id, now);
}
