using Base.Data;
using Npgsql;

namespace DockerApp.Stacks;

/// <summary>
/// The exceptions per stack (decision 71): plain SQL, every method takes the read scope or the transaction of the caller and never opens one (SVC-01). The rows are the machine's, not a person's: the permission of the service
/// (<c>docker.write</c>) and the person in the browser are the owner check (DATA-03, as in <see cref="StackStore"/>).
/// </summary>
public sealed class ExceptionStore
{
    private const string Columns = "id, stack, kind, value, target, read_only, below, granted_by, granted_at, note, image";

    private static StackExceptionRow Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), new(r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetBoolean(5), r.GetBoolean(6), r.IsDBNull(10) ? null : r.GetString(10)), r.GetString(7), r.GetFieldValue<DateTimeOffset>(8), r.GetString(9));

    public async ValueTask<List<StackExceptionRow>> OfAsync(SqlScope sql, string stack, CancellationToken ct) =>
        await sql.QueryAsync($"select {Columns} from stack_exceptions where stack = $1 order by granted_at, id", Read, ct, stack);

    public async ValueTask<List<StackExceptionRow>> OfAsync(SqlTx tx, string stack, CancellationToken ct) =>
        await tx.QueryAsync($"select {Columns} from stack_exceptions where stack = $1 order by granted_at, id", Read, ct, stack);

    /// <summary>What covers a check: the grants of one stack, as the check reads them.</summary>
    public async ValueTask<IReadOnlyList<StackException>> GrantsAsync(SqlScope sql, string stack, CancellationToken ct) => [.. (await OfAsync(sql, stack, ct)).Select(r => r.Grant)];

    public async ValueTask<IReadOnlyList<StackException>> GrantsAsync(SqlTx tx, string stack, CancellationToken ct) => [.. (await OfAsync(tx, stack, ct)).Select(r => r.Grant)];

    /// <summary>The grants of every stack, by its name (the list of what can be taken over looks at many).</summary>
    public async ValueTask<IReadOnlyDictionary<string, IReadOnlyList<StackException>>> AllAsync(SqlScope sql, CancellationToken ct) =>
        (await sql.QueryAsync($"select {Columns} from stack_exceptions order by granted_at, id", Read, ct)).GroupBy(r => r.Stack).ToDictionary(g => g.Key, g => (IReadOnlyList<StackException>)[.. g.Select(r => r.Grant)]);

    public async ValueTask<StackExceptionRow?> FindAsync(SqlTx tx, Guid id, CancellationToken ct) =>
        (await tx.QueryAsync($"select {Columns} from stack_exceptions where id = $1 for update", Read, ct, id)).FirstOrDefault();

    /// <summary>Adds one; false when the same exception is there already.</summary>
    public async ValueTask<bool> AddAsync(SqlTx tx, Guid id, string stack, StackException g, string grantedBy, DateTimeOffset at, string note, CancellationToken ct) =>
        (await tx.QueryAsync("insert into stack_exceptions (id, stack, kind, value, target, read_only, below, granted_by, granted_at, note, image) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11) on conflict do nothing returning id", r => r.GetGuid(0), ct,
            id, stack, g.Kind, g.Value, g.Target, g.ReadOnly, g.Below, grantedBy, at, note, g.Image)).Count == 1;

    /// <summary>Every exception of a stack that is forgotten (an install that is taken back, an uninstall).</summary>
    public async ValueTask RemoveOfStackAsync(SqlTx tx, string stack, CancellationToken ct) => await tx.ExecAsync("delete from stack_exceptions where stack = $1", ct, stack);

    public async ValueTask RemoveAsync(SqlTx tx, Guid id, CancellationToken ct) => await tx.ExecAsync("delete from stack_exceptions where id = $1", ct, id);
}
