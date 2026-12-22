using Base.Data;
using Npgsql;

namespace DockerApp.Copies;

/// <summary>The pre-update points (decision 187, migration 019): plain SQL, every method takes the read scope or the transaction of the caller and never opens one (SVC-01). The rows are the machine's; the permission of the service is the owner check (DATA-03).</summary>
public sealed class PointStore
{
    private const string Columns = "id, job, stack, version_before, version_after, created_at, expires_at, removed_at";
    private const string FileColumns = "id, kind, name, engine, path, size_bytes, sha256, copy_id, keep";

    private static PointRow Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4), r.GetFieldValue<DateTimeOffset>(5), r.GetFieldValue<DateTimeOffset>(6), r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7));

    private static PointFile ReadFile(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetGuid(7), r.IsDBNull(8) ? null : r.GetFieldValue<string[]>(8));

    public async ValueTask InsertAsync(SqlTx tx, PointRow row, IReadOnlyList<PointFile> files, CancellationToken ct)
    {
        await tx.ExecAsync("insert into update_points (id, job, stack, version_before, version_after, created_at, expires_at) values ($1, $2, $3, $4, $5, $6, $7)", ct, row.Id, row.Job, row.Stack, row.VersionBefore, row.VersionAfter, row.CreatedAt, row.ExpiresAt);
        foreach (var f in files)
            await tx.ExecAsync("insert into update_point_files (id, point_id, kind, name, engine, path, size_bytes, sha256, copy_id, keep) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)", ct, f.Id, row.Id, f.Kind, f.Name, f.Engine, f.Path, f.SizeBytes, f.Sha256, f.CopyId, f.Keep);
    }

    /// <summary>The newest point that was made for exactly this step: before the update the stack ran <paramref name="before"/>, and now (after it) it runs <paramref name="after"/>.</summary>
    public async ValueTask<PointRow?> ForStepAsync(ISqlRead sql, string stack, int before, int after, CancellationToken ct) =>
        (await sql.QueryAsync($"select {Columns} from update_points where stack = $1 and version_before = $2 and version_after = $3 and removed_at is null order by created_at desc limit 1", Read, ct, stack, before, after)).FirstOrDefault();

    /// <summary>The versions that a usable point leads back to from <paramref name="after"/> (the version that runs): the "version before" of each.</summary>
    public async ValueTask<HashSet<int>> BeforeAsync(ISqlRead sql, string stack, int after, CancellationToken ct) =>
        [.. await sql.QueryAsync("select distinct version_before from update_points where stack = $1 and version_after = $2 and removed_at is null and expires_at > now()", r => r.GetInt32(0), ct, stack, after)];

    public async ValueTask<PointRow?> OfJobAsync(ISqlRead sql, string job, CancellationToken ct) =>
        (await sql.QueryAsync($"select {Columns} from update_points where job = $1 order by created_at desc limit 1", Read, ct, job)).FirstOrDefault();

    /// <summary>The points whose job starts with <paramref name="prefix"/> (a restore from a machine backup makes one per stack, <c>restore-&lt;job&gt;-&lt;stack&gt;</c>), oldest first. The prefix is matched literally.</summary>
    public async ValueTask<List<PointRow>> OfJobPrefixAsync(ISqlRead sql, string prefix, CancellationToken ct) =>
        await sql.QueryAsync($"select {Columns} from update_points where starts_with(job, $1) order by created_at, stack", Read, ct, prefix);

    public async ValueTask<Point?> GetAsync(SqlTx tx, Guid id, CancellationToken ct)
    {
        var row = (await tx.QueryAsync($"select {Columns} from update_points where id = $1", Read, ct, id)).FirstOrDefault();
        return row is null ? null : new Point(row, await tx.QueryAsync($"select {FileColumns} from update_point_files where point_id = $1 order by name", ReadFile, ct, id));
    }

    public async ValueTask<List<PointFile>> FilesAsync(ISqlRead sql, Guid id, CancellationToken ct) =>
        await sql.QueryAsync($"select {FileColumns} from update_point_files where point_id = $1 order by name", ReadFile, ct, id);

    /// <summary>The points whose time is over and whose files are still kept.</summary>
    public async ValueTask<List<PointRow>> ExpiredAsync(SqlTx tx, DateTimeOffset now, CancellationToken ct) =>
        await tx.QueryAsync($"select {Columns} from update_points where removed_at is null and expires_at <= $1 order by expires_at", Read, ct, now);

    public async ValueTask MarkRemovedAsync(SqlTx tx, Guid id, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("update update_points set removed_at = $2 where id = $1 and removed_at is null", ct, id, now);
}
