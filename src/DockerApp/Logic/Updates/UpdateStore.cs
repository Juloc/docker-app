using Base.Data;
using Npgsql;

namespace DockerApp.Updates;

/// <summary>
/// The marks of failed updates and the list of what was done lately (slice 6, decision 74): plain SQL, every method takes the read scope or the transaction of the caller and never opens one (SVC-01). The rows are the machine's, not a person's: the
/// permission of the service is the owner check (DATA-03).
/// </summary>
public sealed class UpdateStore
{
    /// <summary>The history line that sums up one stack's update (<c>update.run</c>): its result is the fixed code it ended with.</summary>
    public const string RunAction = "update.run";

    private static UpdateFailure Read(NpgsqlDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3));

    public async ValueTask<List<UpdateFailure>> FailuresAsync(SqlScope sql, CancellationToken ct) =>
        await sql.QueryAsync("select stack, target, result, failed_at from update_failures order by failed_at desc", Read, ct);

    public async ValueTask<List<UpdateFailure>> FailuresAsync(SqlTx tx, CancellationToken ct) =>
        await tx.QueryAsync("select stack, target, result, failed_at from update_failures order by failed_at desc", Read, ct);

    public async ValueTask MarkAsync(SqlTx tx, string stack, string target, string result, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("insert into update_failures (stack, target, result, failed_at) values ($1, $2, $3, $4) on conflict (stack, target) do update set result = excluded.result, failed_at = excluded.failed_at", ct, stack, target, result, now);

    /// <summary>A good update of a stack takes every mark of it away.</summary>
    public async ValueTask ClearAsync(SqlTx tx, string stack, CancellationToken ct) =>
        await tx.ExecAsync("delete from update_failures where stack = $1", ct, stack);

    public async ValueTask<List<UpdateSkip>> SkipsAsync(SqlScope sql, CancellationToken ct) =>
        await sql.QueryAsync("select stack, target, version from update_skips order by stack, target", r => new UpdateSkip(r.GetString(0), r.GetString(1), r.GetString(2)), ct);

    public async ValueTask<List<UpdateSkip>> SkipsAsync(SqlTx tx, CancellationToken ct) =>
        await tx.QueryAsync("select stack, target, version from update_skips order by stack, target", r => new UpdateSkip(r.GetString(0), r.GetString(1), r.GetString(2)), ct);

    public async ValueTask SkipAsync(SqlTx tx, UpdateSkip skip, string who, CancellationToken ct) =>
        await tx.ExecAsync("insert into update_skips (stack, target, version, who) values ($1, $2, $3, $4) on conflict (stack, target) do nothing", ct, skip.Stack, skip.Target, skip.Version, who);

    public async ValueTask UnskipAsync(SqlTx tx, string stack, CancellationToken ct) =>
        await tx.ExecAsync("delete from update_skips where stack = $1", ct, stack);

    /// <summary>The apps an icon is stored for, of the catalog or of a source of apps, in one read (decision 262).</summary>
    public async ValueTask<List<string>> IconsAsync(SqlScope sql, CancellationToken ct) => await sql.QueryAsync(
        "select app from app_catalog_assets where kind = 'icon' union select e.app_id from app_source_assets a join app_source_entries e on e.source_id = a.source_id and e.path = a.path where a.kind = 'icon' and e.app_id is not null",
        r => r.GetString(0), ct);

    /// <summary>The pictures of these stacks: the family's own of the base, else the icon the catalog or a source of apps stored for this app (served to a signed-in person by StoreImageDoors).</summary>
    public async ValueTask<Dictionary<string, string>> PicturesAsync(SqlScope sql, IEnumerable<string> names, CancellationToken ct)
    {
        var stored = (await IconsAsync(sql, ct)).ToHashSet(StringComparer.Ordinal);
        return names.Distinct(StringComparer.Ordinal)
            .Select(name => (Name: name, Path: Base.Web.FamilyIcons.Path(name == "todo" ? "to-do" : name) ?? (stored.Contains(name) ? DockerApp.Install.StoreImageDoors.PagePath(name) : null)))
            .Where(x => x.Path is not null).ToDictionary(x => x.Name, x => x.Path!, StringComparer.Ordinal);
    }

    /// <summary>The newest updates that were done, newest first: when, which stack, from which words, how it ended and who did it.</summary>
    public async ValueTask<List<UpdateDone>> DoneAsync(SqlScope sql, int count, CancellationToken ct) =>
        await sql.QueryAsync("select at, coalesce(stack, ''), target, result, who_kind from history where action = $1 order by id desc limit $2",
            r => new UpdateDone(r.GetFieldValue<DateTimeOffset>(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3), r.GetString(4)), ct, RunAction, count);
}
