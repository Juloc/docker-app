using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Npgsql;

namespace DockerApp.Stacks;

/// <summary>
/// The stacks and their versions (DECISIONS 55, 66): plain SQL, every method takes the transaction or the read scope of the caller and never opens one (SVC-01). The rows are the machine's, not a person's: the app is a single-owner tool and the
/// permission of the service (<c>docker.read</c>, <c>docker.write</c>) is the owner check (DATA-03, docs/V1-BUILD.md "Tables"). The settings of a version (the .env text) are sealed with the base's <see cref="SecretBox"/>, bound to the id of the
/// version's row, and opened only here; they never leave the server unmasked.
/// </summary>
public sealed class StackStore(SecretBox secrets)
{
    private const string StackColumns = "id, name, kind, adopted_at, current_version, auto_update, address, database";
    private const string VersionColumns = "id, stack_id, version, compose, env, note, author_kind, author_id, chat, digests::text, created_at";

    private static StackRow ReadStack(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3), r.IsDBNull(4) ? null : r.GetInt32(4), r.GetBoolean(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7));

    private StackVersion ReadVersion(NpgsqlDataReader r)
    {
        var id = r.GetGuid(0);
        var env = r.IsDBNull(4) ? "" : secrets.Decrypt(r.GetFieldValue<byte[]>(4), id) ?? throw new InvalidOperationException("The settings of a stack version cannot be opened: the key is not the one that sealed them.");
        var digests = JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(9)) ?? [];
        return new(id, r.GetGuid(1), r.GetInt32(2), r.GetString(3), env, r.GetString(5), r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), digests, r.GetFieldValue<DateTimeOffset>(10));
    }

    // ---- reads (the request's read scope, or a transaction of an execute step)

    public async ValueTask<List<StackRow>> ListAsync(SqlScope sql, CancellationToken ct) =>
        await sql.QueryAsync($"select {StackColumns} from stacks order by name", ReadStack, ct);

    public async ValueTask<StackRow?> FindAsync(SqlScope sql, string name, CancellationToken ct) =>
        (await sql.QueryAsync($"select {StackColumns} from stacks where name = $1", ReadStack, ct, name)).FirstOrDefault();

    public async ValueTask<StackRow?> FindAsync(SqlTx tx, string name, CancellationToken ct) =>
        (await tx.QueryAsync($"select {StackColumns} from stacks where name = $1", ReadStack, ct, name)).FirstOrDefault();

    public async ValueTask<StackVersion?> VersionAsync(SqlScope sql, Guid stackId, int version, CancellationToken ct) =>
        (await sql.QueryAsync($"select {VersionColumns} from stack_versions where stack_id = $1 and version = $2", ReadVersion, ct, stackId, version)).FirstOrDefault();

    public async ValueTask<StackVersion?> VersionAsync(SqlTx tx, Guid stackId, int version, CancellationToken ct) =>
        (await tx.QueryAsync($"select {VersionColumns} from stack_versions where stack_id = $1 and version = $2", ReadVersion, ct, stackId, version)).FirstOrDefault();

    /// <summary>Every version of a stack, newest first (the settings are opened: the callers carry them over or leave them out, never show them).</summary>
    public async ValueTask<List<StackVersion>> ListVersionsAsync(SqlScope sql, Guid stackId, CancellationToken ct) =>
        await sql.QueryAsync($"select {VersionColumns} from stack_versions where stack_id = $1 order by version desc", ReadVersion, ct, stackId);

    /// <summary>The newest version below <paramref name="below"/>: the one a way back goes to (null when there is none).</summary>
    public async ValueTask<int?> PreviousVersionAsync(SqlTx tx, Guid stackId, int below, CancellationToken ct) =>
        (await tx.QueryAsync("select max(version) from stack_versions where stack_id = $1 and version < $2", r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0), ct, stackId, below)).FirstOrDefault();

    // ---- writes (the transaction of the caller)

    public async ValueTask<Guid> CreateAsync(SqlTx tx, NewStack stack, CancellationToken ct)
    {
        var id = Ids.New();
        await tx.ExecAsync("insert into stacks (id, name, kind, address, database) values ($1, $2, $3, $4, $5)", ct, id, stack.Name, stack.Kind, stack.Address, stack.Database);
        return id;
    }

    /// <summary>Adds a version with the next number (the stack's row is locked, so two writers never take the same one) and returns the number. The settings are sealed here.</summary>
    public async ValueTask<int> AddVersionAsync(SqlTx tx, Guid stackId, NewVersion v, CancellationToken ct)
    {
        await tx.QueryAsync("select 1 from stacks where id = $1 for update", r => 1, ct, stackId);
        var number = (await tx.QueryAsync("select coalesce(max(version), 0) + 1 from stack_versions where stack_id = $1", r => r.GetInt32(0), ct, stackId)).Single();
        var id = Ids.New();
        byte[]? sealedEnv = string.IsNullOrEmpty(v.Env) ? null : secrets.Encrypt(v.Env, id);
        await tx.ExecAsync("insert into stack_versions (id, stack_id, version, compose, env, note, author_kind, author_id, chat) values ($1, $2, $3, $4, $5, $6, $7, $8, $9)", ct,
            id, stackId, number, v.Compose, sealedEnv, v.Note ?? "", v.AuthorKind, v.AuthorId ?? "", v.Chat);
        return number;
    }

    /// <summary>The version that runs now. The version must exist (a foreign key says so).</summary>
    public async ValueTask SetCurrentAsync(SqlTx tx, Guid stackId, int version, CancellationToken ct) =>
        await tx.ExecAsync("update stacks set current_version = $2 where id = $1", ct, stackId, version);

    /// <summary>The image fingerprints (service to repo digest) a version ran with, written before the version was left.</summary>
    public async ValueTask SetDigestsAsync(SqlTx tx, Guid stackId, int version, IReadOnlyDictionary<string, string> digests, CancellationToken ct) =>
        await tx.ExecAsync("update stack_versions set digests = $3::text::jsonb where stack_id = $1 and version = $2", ct, stackId, version, JsonSerializer.Serialize(digests));
}
