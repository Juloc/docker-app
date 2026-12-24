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
    private const string StackColumns = "id, name, kind, adopted_at, current_version, auto_update, address, database, reach";
    private const string VersionColumns = "id, stack_id, version, compose, env, note, author_kind, author_id, chat, digests::text, created_at";

    private static StackRow ReadStack(NpgsqlDataReader r) => ReadStack(r, 0);

    private static StackRow ReadStack(NpgsqlDataReader r, int o) =>
        new(r.GetGuid(o), r.GetString(o + 1), r.GetString(o + 2), r.GetFieldValue<DateTimeOffset>(o + 3), r.IsDBNull(o + 4) ? null : r.GetInt32(o + 4), r.GetBoolean(o + 5), r.IsDBNull(o + 6) ? null : r.GetString(o + 6), r.IsDBNull(o + 7) ? null : r.GetString(o + 7), r.IsDBNull(o + 8) ? null : r.GetString(o + 8));

    private StackVersion ReadVersion(NpgsqlDataReader r) => ReadVersion(r, 0);

    private StackVersion ReadVersion(NpgsqlDataReader r, int o)
    {
        var id = r.GetGuid(o);
        var env = r.IsDBNull(o + 4) ? "" : secrets.Decrypt(r.GetFieldValue<byte[]>(o + 4), id) ?? throw new InvalidOperationException("The settings of a stack version cannot be opened: the key is not the one that sealed them.");
        var digests = JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(o + 9)) ?? [];
        return new(id, r.GetGuid(o + 1), r.GetInt32(o + 2), r.GetString(o + 3), env, r.GetString(o + 5), r.GetString(o + 6), r.GetString(o + 7), r.IsDBNull(o + 8) ? null : r.GetString(o + 8), digests, r.GetFieldValue<DateTimeOffset>(o + 10));
    }

    // ---- reads (the request's read scope, or a transaction of an execute step)

    /// <summary>The names of the kept stacks (for the search, which has no request's connection).</summary>
    public async ValueTask<List<string>> NamesAsync(ISqlRead sql, CancellationToken ct) => await sql.QueryAsync("select name from stacks order by name", r => r.GetString(0), ct);

    public async ValueTask<List<StackRow>> ListAsync(SqlScope sql, CancellationToken ct) =>
        await sql.QueryAsync($"select {StackColumns} from stacks order by name", ReadStack, ct);

    public async ValueTask<StackRow?> FindAsync(SqlScope sql, string name, CancellationToken ct) =>
        (await sql.QueryAsync($"select {StackColumns} from stacks where name = $1", ReadStack, ct, name)).FirstOrDefault();

    /// <summary>The names of the kept stacks.</summary>
    public async ValueTask<List<string>> NamesAsync(SqlTx tx, CancellationToken ct) => await tx.QueryAsync("select name from stacks", r => r.GetString(0), ct);

    /// <summary>The stacks that have a current version, by name (what the update check looks at).</summary>
    public async ValueTask<List<StackRow>> WithCurrentVersionAsync(SqlTx tx, CancellationToken ct) =>
        await tx.QueryAsync($"select {StackColumns} from stacks where current_version is not null order by name", ReadStack, ct);

    public async ValueTask<StackRow?> FindAsync(SqlTx tx, string name, CancellationToken ct) =>
        (await tx.QueryAsync($"select {StackColumns} from stacks where name = $1", ReadStack, ct, name)).FirstOrDefault();

    public async ValueTask<StackVersion?> VersionAsync(SqlScope sql, Guid stackId, int version, CancellationToken ct) =>
        (await sql.QueryAsync($"select {VersionColumns} from stack_versions where stack_id = $1 and version = $2", ReadVersion, ct, stackId, version)).FirstOrDefault();

    public async ValueTask<StackVersion?> VersionAsync(SqlTx tx, Guid stackId, int version, CancellationToken ct) =>
        (await tx.QueryAsync($"select {VersionColumns} from stack_versions where stack_id = $1 and version = $2", ReadVersion, ct, stackId, version)).FirstOrDefault();

    /// <summary>A stack with every version of it (or, with <paramref name="only"/>, that one and the one that runs), newest first, in ONE trip (the settings are opened: the callers carry them over or leave them out, never show them). A stack without a version has no row here: ask <see cref="FindAsync(SqlScope, string, CancellationToken)"/>.</summary>
    public async ValueTask<(StackRow? Stack, List<StackVersion> Versions)> WithVersionsAsync(SqlScope sql, string name, CancellationToken ct, int? only = null)
    {
        const int o = 9;
        var cols = string.Join(", ", StackColumns.Split(", ").Select(c => "s." + c)) + ", " + string.Join(", ", VersionColumns.Split(", ").Select(c => c.EndsWith("::text") ? "v." + c : "v." + c));
        var rows = await sql.QueryAsync($"select {cols} from stacks s join stack_versions v on v.stack_id = s.id where s.name = $1 and ($2::int is null or v.version = $2 or v.version = s.current_version) order by v.version desc", r => (ReadStack(r, 0), ReadVersion(r, o)), ct, name, (object?)only ?? DBNull.Value);
        return (rows.FirstOrDefault().Item1, [.. rows.Select(x => x.Item2)]);
    }

    /// <summary>Every version of a stack that has run (<c>ran_at</c>; not one that was only saved, refused or taken back by a guard): the one that runs first, then the newest.</summary>
    public async ValueTask<List<StackVersion>> RanAsync(SqlTx tx, Guid stackId, CancellationToken ct) =>
        await tx.QueryAsync($"select {VersionColumns} from stack_versions where stack_id = $1 and ran_at is not null order by version = (select current_version from stacks where id = $1) desc nulls last, version desc", ReadVersion, ct, stackId);

    /// <summary>
    /// The newest version the installer itself wrote that has run (decision 226): one a reinstall, a take-over into the store or an address move saved (their lines in the history say so, and only the app writes those), else version 1 when the install made it
    /// (not one taken over from what ran). Null: no file of this stack is the installer's.
    /// </summary>
    public async ValueTask<StackVersion?> InstalledAsync(SqlTx tx, Guid stackId, string stack, CancellationToken ct)
    {
        var found = (await tx.QueryAsync("""
            select max(v.version) from stack_versions v
            where v.stack_id = $1 and v.ran_at is not null
              and (v.version = 1 and v.author_kind <> 'adopt'
                or exists (select 1 from history h where h.stack = $2 and h.action in ('app.reinstall', 'app.take_over', 'app.address') and h.target = 'version ' || v.version and h.at >= v.created_at - interval '1 minute'))
            """, r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0), ct, stackId, stack)).FirstOrDefault();
        return found is { } n ? await VersionAsync(tx, stackId, n, ct) : null;
    }

    /// <summary>The newest version below <paramref name="below"/> that has run (it was current once): the one a way back goes to (null when there is none). A version that was saved but never rolled out, or that a guard took back, is no state to go back to.</summary>
    public async ValueTask<int?> PreviousVersionAsync(SqlTx tx, Guid stackId, int below, CancellationToken ct) =>
        (await tx.QueryAsync("select max(version) from stack_versions where stack_id = $1 and version < $2 and ran_at is not null", r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0), ct, stackId, below)).FirstOrDefault();

    /// <summary>The newest version of a stack and whether it has ever run (<c>ran_at</c>); null when the stack has no version. A save that equals it saves nothing.</summary>
    public async ValueTask<(StackVersion Version, bool Ran)?> NewestAsync(SqlTx tx, Guid stackId, CancellationToken ct)
    {
        var newest = (await tx.QueryAsync("select max(version) from stack_versions where stack_id = $1", r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0), ct, stackId)).FirstOrDefault();
        if (newest is not { } n || await VersionAsync(tx, stackId, n, ct) is not { } v) return null;
        var ran = (await tx.QueryAsync("select ran_at is not null from stack_versions where stack_id = $1 and version = $2", r => r.GetBoolean(0), ct, stackId, n)).FirstOrDefault();
        return (v, ran);
    }

    // ---- writes (the transaction of the caller)

    public async ValueTask<Guid> CreateAsync(SqlTx tx, NewStack stack, CancellationToken ct)
    {
        var id = Ids.New();
        await tx.ExecAsync("insert into stacks (id, name, kind, address, database) values ($1, $2, $3, $4, $5)", ct, id, stack.Name, stack.Kind, stack.Address, stack.Database);
        return id;
    }

    /// <summary>The version that runs now, read with the stack's row locked until the transaction ends: a save checks the version it starts from here, in the transaction that adds its version, so two saves cannot both start from the same one.</summary>
    public async ValueTask<int?> CurrentLockedAsync(SqlTx tx, Guid stackId, CancellationToken ct) =>
        (await tx.QueryAsync("select current_version from stacks where id = $1 for update", r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0), ct, stackId)).FirstOrDefault();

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

    /// <summary>The version that runs now; it counts as having run from then on (<c>ran_at</c>, kept from the first time). The version must exist (a foreign key says so).</summary>
    public async ValueTask SetCurrentAsync(SqlTx tx, Guid stackId, int version, CancellationToken ct)
    {
        await tx.ExecAsync("update stacks set current_version = $2 where id = $1", ct, stackId, version);
        await tx.ExecAsync("update stack_versions set ran_at = coalesce(ran_at, now()) where stack_id = $1 and version = $2", ct, stackId, version);
    }

    /// <summary>The kind of a stack (<c>family</c>, <c>foreign</c>, <c>core</c>): the take-over into the store makes a hand-installed stack a family app's, and its way back puts the old kind back (decision 117).</summary>
    public async ValueTask SetKindAsync(SqlTx tx, Guid stackId, string kind, CancellationToken ct) =>
        await tx.ExecAsync("update stacks set kind = $2 where id = $1", ct, stackId, kind);

    /// <summary>The networks the store let this stack own when it installed or took it over (none for any other stack, and for a stack that is not there).</summary>
    public async ValueTask<IReadOnlyList<string>> OwnNetworksAsync(SqlTx tx, string name, CancellationToken ct) =>
        Split((await tx.QueryAsync("select own_networks from stacks where name = $1", r => r.GetString(0), ct, name)).FirstOrDefault());

    public async ValueTask<IReadOnlyList<string>> OwnNetworksAsync(SqlScope sql, string name, CancellationToken ct) =>
        Split((await sql.QueryAsync("select own_networks from stacks where name = $1", r => r.GetString(0), ct, name)).FirstOrDefault());

    /// <summary>Whether the installer gave this stack a database of the shared server (it may then join the shared database's network, decision 153); false for any other stack and for one that is not there.</summary>
    public async ValueTask<bool> SharedDbAsync(SqlTx tx, string name, CancellationToken ct) =>
        (await tx.QueryAsync("select shared_db from stacks where name = $1", r => r.GetBoolean(0), ct, name)).FirstOrDefault();

    /// <summary>The source an installed stack came from (decision 184): null for a stack that did not come from an entry of a source.</summary>
    public async ValueTask<(Guid Id, string Name)?> SourceOfAsync(ISqlRead sql, string name, CancellationToken ct) =>
        (await sql.QueryAsync("select source_id, coalesce(source_name, '') from stacks where name = $1 and source_id is not null", r => (r.GetGuid(0), r.GetString(1)), ct, name)).Select(x => ((Guid, string)?)x).FirstOrDefault();

    /// <summary>The Compose text of the stored current version of each stack that has one, by name (the store reads the version that runs from it).</summary>
    public async ValueTask<Dictionary<string, string>> CurrentComposesAsync(ISqlRead sql, CancellationToken ct) =>
        (await sql.QueryAsync("select s.name, v.compose from stacks s join stack_versions v on v.stack_id = s.id and v.version = s.current_version", r => (r.GetString(0), r.GetString(1)), ct)).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.Ordinal);

    /// <summary>The installed stacks that came from an entry of a source: the app and the source's name.</summary>
    public async ValueTask<Dictionary<string, string>> SourcedAsync(ISqlRead sql, CancellationToken ct) =>
        (await sql.QueryAsync("select name, coalesce(source_name, '') from stacks where source_id is not null", r => (r.GetString(0), r.GetString(1)), ct)).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.Ordinal);

    /// <summary>Written only by the install of an entry of a source (decision 184).</summary>
    public async ValueTask SetSourceAsync(SqlTx tx, Guid stackId, Guid sourceId, string sourceName, CancellationToken ct) =>
        await tx.ExecAsync("update stacks set source_id = $2, source_name = $3 where id = $1", ct, stackId, sourceId, sourceName.Length > 50 ? sourceName[..50] : sourceName);

    /// <summary>Written only by the store's own jobs (install, reinstall), from the catalog entry's <c>database</c>.</summary>
    public async ValueTask SetSharedDbAsync(SqlTx tx, Guid stackId, bool value, CancellationToken ct) =>
        await tx.ExecAsync("update stacks set shared_db = $2 where id = $1", ct, stackId, value);

    private static IReadOnlyList<string> Split(string? text) => string.IsNullOrEmpty(text) ? [] : text.Split(',');

    /// <summary>Written only by the store's own jobs (install, reinstall, take-over and its way back), from the catalog entry's <c>owns_networks</c>.</summary>
    public async ValueTask SetOwnNetworksAsync(SqlTx tx, Guid stackId, IEnumerable<string> names, CancellationToken ct) =>
        await tx.ExecAsync("update stacks set own_networks = $2 where id = $1", ct, stackId, string.Join(',', names));

    /// <summary>The address a stack has (the host name the proxy serves it under); null takes it away.</summary>
    public async ValueTask SetAddressAsync(SqlTx tx, Guid stackId, string? address, CancellationToken ct) =>
        await tx.ExecAsync("update stacks set address = $2 where id = $1", ct, stackId, address);

    /// <summary>How the stack is reached (home or internet); null goes back to the catalog entry's.</summary>
    public async ValueTask SetReachAsync(SqlTx tx, Guid stackId, string? reach, CancellationToken ct) =>
        await tx.ExecAsync("update stacks set reach = $2 where id = $1", ct, stackId, reach);

    /// <summary>Forgets a stack: its row and, by cascade, its versions. History lines stay (they carry the name). Only for a stack that an install made and takes back, or that an uninstall removes (decision 73).</summary>
    public async ValueTask DeleteAsync(SqlTx tx, Guid stackId, CancellationToken ct) =>
        await tx.ExecAsync("delete from stacks where id = $1", ct, stackId);

    /// <summary>The image fingerprints (service to repo digest) a version ran with, written before the version was left.</summary>
    public async ValueTask SetDigestsAsync(SqlTx tx, Guid stackId, int version, IReadOnlyDictionary<string, string> digests, CancellationToken ct) =>
        await tx.ExecAsync("update stack_versions set digests = $3::text::jsonb where stack_id = $1 and version = $2", ct, stackId, version, JsonSerializer.Serialize(digests));
}
