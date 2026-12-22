using Base.Core;
using Base.Data;

namespace DockerApp.Stacks;

/// <summary>What a tool changed in a stack and can be undone (decision 205, migration 029): <c>version</c> (<see cref="FromVersion"/> ran before, <see cref="ToVersion"/> after), <c>down</c>, <c>uninstall</c> (<see cref="Address"/> is the host the app had).</summary>
public sealed record StackChange(Guid Id, string Kind, string Stack, int? FromVersion, int? ToVersion, string? Address);

/// <summary>The notes of the changes that have an undo: plain SQL, every method takes the transaction of the caller and never opens one (SVC-01). The row is the machine's; the permission of the service is the owner check (DATA-03).</summary>
public sealed class ChangeStore
{
    /// <summary>Writes the note of a change and answers its id (the id the tool's call is recorded with).</summary>
    public async ValueTask<Guid> AddAsync(SqlTx tx, string kind, string stack, int? from, int? to, string? address, CancellationToken ct)
    {
        var id = Ids.New();
        await tx.ExecAsync("insert into stack_changes (id, kind, stack, from_version, to_version, address) values ($1, $2, $3, $4, $5, $6)", ct, id, kind, stack, (object?)from ?? DBNull.Value, (object?)to ?? DBNull.Value, (object?)address ?? DBNull.Value);
        return id;
    }

    public async ValueTask<StackChange?> FindAsync(SqlTx tx, Guid id, CancellationToken ct) =>
        (await tx.QueryAsync("select id, kind, stack, from_version, to_version, address from stack_changes where id = $1",
            static r => new StackChange(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetInt32(3), r.IsDBNull(4) ? null : r.GetInt32(4), r.IsDBNull(5) ? null : r.GetString(5)), ct, id)).FirstOrDefault();
}
