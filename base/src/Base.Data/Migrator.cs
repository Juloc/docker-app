using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;

namespace Base.Data;

/// <summary>One numbered SQL script. <see cref="Id"/> is "set/NNN_name" and never changes once the script is released.</summary>
public sealed record Migration(string Id, string Sql)
{
    /// <summary>SHA-256 of the script, independent of the line endings of the checkout.</summary>
    public string Checksum => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sql.ReplaceLineEndings("\n"))));
}

/// <summary>
/// The scripts of one owner (the accounts of the base, the settings of the base, the app itself), in the order of their numbers.
/// A set is read from the resources of a library: files named <c>NNN_name.sql</c> embedded as <c>migrations/&lt;set&gt;/NNN_name.sql</c>.
/// </summary>
public sealed partial record MigrationSet(string Name, IReadOnlyList<Migration> Scripts)
{
    [GeneratedRegex("^[0-9]{3}_[a-z0-9_]+$")]
    private static partial Regex FileName();

    public static MigrationSet FromAssembly(Assembly assembly, string name)
    {
        var prefix = $"migrations/{name}/";
        var scripts = new List<Migration>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.Replace('\\', '/').StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            var file = resource.Replace('\\', '/')[prefix.Length..];
            if (!file.EndsWith(".sql", StringComparison.Ordinal) || !FileName().IsMatch(file[..^4]))
                throw new InvalidOperationException($"Migration '{resource}' is not named NNN_name.sql (lower case, digits, underscore).");
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            scripts.Add(new Migration($"{name}/{file[..^4]}", reader.ReadToEnd()));
        }
        return From(name, scripts);
    }

    /// <summary>Checks the numbers: each one once per set. Two scripts with the same number would run in an order nobody chose.</summary>
    public static MigrationSet From(string name, IReadOnlyList<Migration> scripts)
    {
        var twice = scripts.GroupBy(s => s.Id[(name.Length + 1)..][..3]).FirstOrDefault(g => g.Count() > 1);
        if (twice is not null) throw new InvalidOperationException($"Migration number {twice.Key} exists twice in the set '{name}'.");
        return new MigrationSet(name, [.. scripts.OrderBy(s => s.Id, StringComparer.Ordinal)]);
    }
}

/// <summary>
/// Applies the numbered SQL scripts at start, set after set in the order given, each script in its own transaction and exactly once (DATA-02).
/// A script that was applied is never edited: its checksum is stored, and a different one stops the start. Changes come as a new script.
/// An advisory lock keeps two instances from migrating at the same time.
/// </summary>
public sealed partial class Migrator
{
    private const long LockKey = 0x42415345_4D494752; // "BASEMIGR"

    /// <summary>The default name of the table that remembers the applied scripts.</summary>
    public const string DefaultTable = "schema_migrations";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,62}\\z")]
    private static partial Regex Identifier();

    private readonly NpgsqlDataSource db;
    private readonly IEnumerable<MigrationSet> sets;
    private readonly string table;
    private readonly string? schema;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task>? beforeMigrations;

    /// <param name="table">
    /// The table that remembers the applied scripts. An app that already owns a table named <c>schema_migrations</c> with other columns picks another name.
    /// The name goes into SQL text, so only a plain identifier passes: a letter or underscore, then letters, digits and underscores, at most 63 characters.
    /// </param>
    /// <param name="schema">
    /// The own schema of the app (<c>BaseAppOptions.Schema</c>), or null for the default one. The data source must have it as its Search Path (<see cref="Database.Create"/> does that);
    /// before the first script the migrator creates it when it does not exist, under the advisory lock, so the history table and every table of the scripts land in it.
    /// </param>
    /// <param name="beforeMigrations">
    /// A step of the app that runs right before the first pending script (<c>BaseAppOptions.BeforeMigrations</c>, for example a backup): it gets the ids of the scripts that are pending, in the order they will run. Called ONCE per <see cref="RunAsync"/>, under the advisory lock,
    /// only when at least one script is pending (never when the database is up to date), after the history of the applied scripts was read and a changed script was refused. An exception stops the run before any script is applied. Only <see cref="RunAsync"/> (the normal start)
    /// calls it; the restore variants (<see cref="RunUpToAsync"/>, <see cref="RunRemainingAsync"/>) do not, because a restore is itself the app's step to put data back and runs in the caller's transaction, where an outside step cannot see what is not committed.
    /// </param>
    public Migrator(NpgsqlDataSource db, IEnumerable<MigrationSet> sets, string table = DefaultTable, string? schema = null, Func<IReadOnlyList<string>, CancellationToken, Task>? beforeMigrations = null)
    {
        if (schema is not null) Database.CheckSchema(schema);
        if (!Identifier().IsMatch(table)) throw new ArgumentException($"The migration table '{table}' is not a plain identifier (letters, digits, underscore; not starting with a digit; at most 63 characters).", nameof(table));
        this.db = db;
        this.sets = sets;
        this.table = table;
        this.schema = schema;
        this.beforeMigrations = beforeMigrations;
    }

    /// <summary>Applies every script that is not applied yet, each in its own transaction, under the advisory lock. The normal start.</summary>
    public async Task<IReadOnlyList<string>> RunAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecAsync(null, "select pg_advisory_lock($1)", ct, LockKey);
        try
        {
            return await ApplyAsync(conn, null, _ => true, beforeMigrations, ct);
        }
        finally
        {
            await conn.ExecAsync(null, "select pg_advisory_unlock($1)", CancellationToken.None, LockKey);
        }
    }

    /// <summary>
    /// First half of a restore from a dump of an older version: applies only the scripts the dump had applied (<paramref name="dumpIds"/>,
    /// the ids of its migrations table), so its rows can be copied into the schema they were written under. Runs inside the caller's
    /// connection and transaction, which holds the same advisory lock as <see cref="RunAsync"/> until it ends. Nothing is committed here.
    /// <paramref name="dump"/> is the dump's migrations table: id to checksum. An id this base does not know (a dump of a newer version), or a
    /// checksum that differs from this base's script (a dump made under an edited script), is refused before anything runs. The target must be
    /// empty or hold only scripts of the dump: a target that already holds a later script (the caller did not drop the schema in this
    /// transaction first) is refused, because the old rows would land in the newest schema and the data steps would never run on them.
    /// The caller does not copy the dump's migrations table; this migrator records the scripts itself.
    /// </summary>
    public async Task<IReadOnlyList<string>> RunUpToAsync(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyDictionary<string, string> dump, CancellationToken ct = default)
    {
        var scripts = sets.SelectMany(s => s.Scripts).ToDictionary(m => m.Id, m => m.Checksum, StringComparer.Ordinal);
        var unknown = dump.Keys.Where(id => !scripts.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
            throw new InvalidOperationException($"The dump was made by a newer version: it names migrations this version does not know ({string.Join(", ", unknown)}).");
        var changed = dump.Where(d => !string.Equals(scripts[d.Key], d.Value, StringComparison.Ordinal)).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
        if (changed.Count > 0)
            throw new InvalidOperationException($"The dump was made under migrations whose text differs from this version's ({string.Join(", ", changed)}).");
        await LockAsync(conn, tx, ct);
        bool present;
        await using (var probe = conn.Cmd(tx, "select to_regclass($1) is not null", table)) present = (bool)(await probe.ExecuteScalarAsync(ct))!;
        if (present)
        {
            var later = new List<string>();
            await using (var cmd = conn.Cmd(tx, $"select id from {table}"))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) if (!dump.ContainsKey(r.GetString(0))) later.Add(r.GetString(0));
            if (later.Count > 0)
                throw new InvalidOperationException($"The target already holds migrations the dump does not ({string.Join(", ", later.Order(StringComparer.Ordinal))}): drop the schema in this transaction before the restore.");
        }
        return await ApplyAsync(conn, tx, m => dump.ContainsKey(m.Id), null, ct);
    }

    /// <summary>
    /// Second half of a restore: applies every script that is still missing, after the dump's rows were copied, so the data steps of the
    /// newer scripts run on the restored rows. Inside the caller's connection and transaction, like <see cref="RunUpToAsync"/>.
    /// </summary>
    public async Task<IReadOnlyList<string>> RunRemainingAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct = default)
    {
        await LockAsync(conn, tx, ct);
        return await ApplyAsync(conn, tx, _ => true, null, ct);
    }

    /// <summary>The transaction-level form of the lock <see cref="RunAsync"/> takes: it also keeps a normal start out, and ends with the transaction.</summary>
    private static Task LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct) =>
        conn.ExecAsync(tx, "select pg_advisory_xact_lock($1)", ct, LockKey);

    /// <summary>
    /// Creates the own schema when it is missing. It asks first and creates only when needed: <c>create schema if not exists</c> wants the right to create in the database even for a schema that is there,
    /// and an app whose user was only given that schema must still start. The identifier is the name checked at the constructor, quoted.
    /// </summary>
    private async Task EnsureSchemaAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, CancellationToken ct)
    {
        if (schema is null) return;
        bool exists;
        await using (var probe = conn.Cmd(tx, "select exists (select 1 from pg_namespace where nspname = $1)", schema)) exists = (bool)(await probe.ExecuteScalarAsync(ct))!;
        if (!exists) await conn.ExecAsync(tx, $"create schema if not exists \"{schema}\"", ct);
    }

    /// <summary>Applies the wanted scripts that are missing. With no outer transaction each script gets its own; with one, they all run in it and the caller commits.</summary>
    private async Task<List<string>> ApplyAsync(NpgsqlConnection conn, NpgsqlTransaction? outer, Func<Migration, bool> wanted, Func<IReadOnlyList<string>, CancellationToken, Task>? before, CancellationToken ct)
    {
        var applied = new List<string>();
        await EnsureSchemaAsync(conn, outer, ct);
        await conn.ExecAsync(outer, $"create table if not exists {table} (id text primary key, checksum text not null, applied_at timestamptz not null default now())", ct);
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var cmd = conn.Cmd(outer, $"select id, checksum from {table}"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) known[r.GetString(0)] = r.GetString(1);

        var todo = new List<Migration>();
        foreach (var script in sets.SelectMany(s => s.Scripts).Where(wanted))
        {
            if (known.TryGetValue(script.Id, out var checksum))
            {
                if (checksum != script.Checksum)
                    throw new InvalidOperationException($"Migration '{script.Id}' was changed after it was applied. Applied scripts are never edited; add a new numbered script instead.");
                continue;
            }
            todo.Add(script);
        }
        if (todo.Count > 0 && before is not null)
        {
            // the app's own step (a backup); a throw stops here with nothing applied. It is wrapped so the start's retry (which waits for an unreachable database) never runs the step again: a step that failed on the network fails the start
            try { await before([.. todo.Select(m => m.Id)], ct); }
            catch (Exception e) when (e is not OperationCanceledException) { throw new InvalidOperationException("BeforeMigrations failed: " + e.Message, e); }
        }

        foreach (var script in todo)
        {
            await using var own = outer is null ? await conn.BeginTransactionAsync(ct) : null;
            var tx = outer ?? own!;
            await using (var run = new NpgsqlCommand(script.Sql, conn, tx)) await run.ExecuteNonQueryAsync(ct);
            await conn.ExecAsync(tx, $"insert into {table} (id, checksum) values ($1, $2)", ct, script.Id, script.Checksum);
            if (own is not null) await own.CommitAsync(ct);
            applied.Add(script.Id);
        }
        return applied;
    }
}
