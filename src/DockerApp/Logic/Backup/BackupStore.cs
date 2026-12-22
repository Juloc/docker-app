using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Npgsql;

namespace DockerApp.Backup;

/// <summary>One run (one set) as the table keeps it.</summary>
public sealed record RunRow(Guid Id, string SetName, string Kind, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string State, string? Step, string? Error, long SizeBytes, int Files, int TargetsOk, int TargetsBad, long? JobRun, IReadOnlyList<SkippedItem>? Skipped = null, IReadOnlyList<string>? Changed = null, string? Contents = null);

/// <summary>One test restore.</summary>
public sealed record TestRow(Guid Id, DateTimeOffset RunAt, string SetName, string? Stack, string State, string Detail);

/// <summary>
/// The tables of the machine backup (decision 188, migration 020): targets, runs, tests and two small facts. Plain SQL over the data source (a worker has no request); the rows are the machine's, the permission of the service is the owner check (DATA-03).
/// The export of the stacks opens the sealed settings of each version (the env, with its secrets in clear: the whole set is encrypted) and exists only to be written into an encrypted file.
/// </summary>
public sealed class BackupStore(NpgsqlDataSource db, SecretBox secrets)
{
    private const string RunColumns = "id, set_name, kind, started_at, finished_at, state, step, error, size_bytes, files, targets_ok, targets_bad, job_run, skipped, changed, contents";

    private static RunRow ReadRun(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4), r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetInt64(8), r.GetInt32(9), r.GetInt32(10), r.GetInt32(11), r.IsDBNull(12) ? null : r.GetInt64(12),
        r.IsDBNull(13) ? null : Parse<SkippedItem>(r.GetString(13)), r.IsDBNull(14) ? null : Parse<string>(r.GetString(14)), r.IsDBNull(15) ? null : r.GetString(15));

    private static List<T>? Parse<T>(string json)
    {
        try { return JsonSerializer.Deserialize<List<T>>(json, JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
    }

    // ---- targets

    public async Task<List<TargetRow>> TargetsAsync(bool onlyEnabled, CancellationToken ct) =>
        await db.QueryAsync("select id, kind, name, path, enabled, host, port, user_name, host_key, source, last_code, seen_host_key, last_free, key_mode, key_there from backup_targets where enabled or not $1 order by created_at, name",
            r => new TargetRow(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetInt32(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? null : r.GetString(11), r.IsDBNull(12) ? null : r.GetInt64(12), r.GetString(13), r.GetBoolean(14)), ct, onlyEnabled);

    /// <summary>The NAS row, or null when there is none yet (the password is sealed under its id before a new row is written).</summary>
    public async Task<TargetRow?> NasTargetAsync(CancellationToken ct) => (await TargetsAsync(false, ct)).FirstOrDefault(t => t.IsNas);

    /// <summary>Removes the NAS row (the sets on the NAS stay there); true when there was one. The sealed password goes with it, in the caller's next step.</summary>
    public async Task<Guid?> DeleteNasTargetAsync(CancellationToken ct) =>
        (await db.QueryAsync("delete from backup_targets where source = 'nas' returning id", r => (Guid?)r.GetGuid(0), ct)).FirstOrDefault();

    /// <summary>The stacks this machine keeps with a version that runs, each with the database it has on the shared server (or null): what a restore can put data back into.</summary>
    public async Task<IReadOnlyDictionary<string, string?>> KeptAsync(CancellationToken ct) =>
        (await db.QueryAsync("select name, database from stacks where current_version is not null", r => (Name: r.GetString(0), Db: r.IsDBNull(1) ? null : r.GetString(1)), ct)).ToDictionary(x => x.Name, x => x.Db, StringComparer.Ordinal);

    /// <summary>Writes the NAS row from what the door said (decision 188, addendum 3): updates the one that is there (a rotation, a new host key pinned on purpose), else makes it. The kind is sftp; <c>enabled</c> and the name of an existing row stay as they are.</summary>
    public async Task UpsertNasTargetAsync(Guid id, string host, int port, string user, string path, string hostKey, CancellationToken ct)
    {
        if (await db.ExecAsync("update backup_targets set host = $2, port = $3, user_name = $4, path = $5, host_key = $6, last_code = null, seen_host_key = null where id = $1 and source = 'nas'", ct, id, host, port, user, path, hostKey) > 0) return;
        await db.ExecAsync("insert into backup_targets (id, kind, name, path, host, port, user_name, host_key, source, key_mode) values ($1, 'sftp', 'NAS', $5, $2, $3, $4, $6, 'nas', 'beside')", ct, id, host, port, user, path, hostKey);   // the one index allows one nas row
    }

    /// <summary>The key the NAS app named when it was not the pinned one (null clears it): the page shows it beside the pinned one.</summary>
    public async Task SetSeenKeyAsync(Guid id, string? key, CancellationToken ct) =>
        await db.ExecAsync("update backup_targets set seen_host_key = $2 where id = $1", ct, id, key);

    /// <summary>The free room a run saw on a target (bytes), or null.</summary>
    public async Task SetTargetFreeAsync(Guid id, long? free, CancellationToken ct) =>
        await db.ExecAsync("update backup_targets set last_free = $2 where id = $1", ct, id, free);

    /// <summary>What the last run ended a target with: a fixed code, or null when it went well.</summary>
    public async Task SetTargetCodeAsync(Guid id, string? code, CancellationToken ct) =>
        await db.ExecAsync("update backup_targets set last_code = $2 where id = $1", ct, id, code);

    /// <summary>The first target is the machine's own folder below the backup folder, made at the first look (the NAS and the cloud copy are the next slice's kinds).</summary>
    public async Task EnsureDefaultTargetAsync(string? backupDir, CancellationToken ct)
    {
        if (backupDir is null || (await db.ScalarAsync<long>("select count(*) from backup_targets", ct)) > 0) return;
        var path = Path.Combine(backupDir, "machine");
        BackupRules.PrivateDirectory(path);
        await db.ExecAsync("insert into backup_targets (id, kind, name, path, key_mode) select $1, 'folder', 'machine', $2, 'beside' where not exists (select 1 from backup_targets)", ct, Ids.New(), path);
    }

    // ---- runs

    public async Task InsertRunAsync(Guid id, string set, string kind, DateTimeOffset now, long? job, CancellationToken ct) =>
        await db.ExecAsync("insert into backup_runs (id, set_name, kind, started_at, state, job_run) values ($1, $2, $3, $4, 'running', $5)", ct, id, set, kind, now, job);

    public async Task EndRunAsync(Guid id, DateTimeOffset now, string state, string? step, string? error, long size, int files, int targetsOk, int targetsBad, IReadOnlyList<SkippedItem> skipped, IReadOnlyList<string> changed, CancellationToken ct, string? contents = null) =>
        await db.ExecAsync("update backup_runs set finished_at = $2, state = $3, step = $4, error = $5, size_bytes = $6, files = $7, targets_ok = $8, targets_bad = $9, skipped = $10, changed = $11, contents = $12 where id = $1", ct, id, now, state, step, error, size, files, targetsOk, targetsBad,
            skipped.Count == 0 ? null : JsonSerializer.Serialize(skipped, JsonSerializerOptions.Web), changed.Count == 0 ? null : JsonSerializer.Serialize(changed, JsonSerializerOptions.Web), contents);

    /// <summary>A run that was running when the app stopped did not end.</summary>
    public async Task<int> SettleRunsAsync(DateTimeOffset now, CancellationToken ct) =>
        await db.ExecAsync("update backup_runs set state = 'failed', error = 'interrupted', finished_at = $1 where state = 'running'", ct, now);

    /// <summary>One run by its set's name, or null.</summary>
    public async Task<RunRow?> RunOfSetAsync(string set, CancellationToken ct) =>
        (await db.QueryAsync($"select {RunColumns} from backup_runs where set_name = $1 order by started_at desc limit 1", ReadRun, ct, set)).FirstOrDefault();

    public async Task<List<RunRow>> RunsAsync(int count, CancellationToken ct) =>
        await db.QueryAsync($"select {RunColumns} from backup_runs order by started_at desc limit $1", ReadRun, ct, count);

    public async Task<RunRow?> LastGoodAsync(CancellationToken ct) =>
        (await db.QueryAsync($"select {RunColumns} from backup_runs where state = 'ok' order by started_at desc limit 1", ReadRun, ct)).FirstOrDefault();

    /// <summary>A run of the given kind that started at or after <paramref name="since"/> and ENDED OK (the daily one is not made twice for one due moment; a failed one does not count, it is tried again).</summary>
    public async Task<bool> AnyGoodSinceAsync(string kind, DateTimeOffset since, CancellationToken ct) =>
        await db.ScalarAsync<long>("select count(*) from backup_runs where kind = $1 and started_at >= $2 and state = 'ok'", ct, kind, since) > 0;

    /// <summary>When the newest run of the given kind started at or after <paramref name="since"/>, whatever its state (a run that is going counts too); null when there is none.</summary>
    public async Task<DateTimeOffset?> LastStartSinceAsync(string kind, DateTimeOffset since, CancellationToken ct) =>
        (await db.QueryAsync("select max(started_at) from backup_runs where kind = $1 and started_at >= $2", r => r.IsDBNull(0) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(0), ct, kind, since)).FirstOrDefault();

    /// <summary>The error code of the newest run of the given kind that started at or after <paramref name="since"/> (null when it has none, is still going or ended ok).</summary>
    public async Task<string?> LastErrorSinceAsync(string kind, DateTimeOffset since, CancellationToken ct) =>
        (await db.QueryAsync("select error from backup_runs where kind = $1 and started_at >= $2 order by started_at desc limit 1", r => r.IsDBNull(0) ? null : r.GetString(0), ct, kind, since)).FirstOrDefault();

    // ---- tests

    public async Task InsertTestAsync(TestRow t, CancellationToken ct) =>
        await db.ExecAsync("insert into backup_tests (id, run_at, set_name, stack, state, detail) values ($1, $2, $3, $4, $5, $6)", ct, t.Id, t.RunAt, t.SetName, t.Stack, t.State, t.Detail.Length > 400 ? t.Detail[..400] : t.Detail);

    public async Task<List<TestRow>> TestsAsync(int count, CancellationToken ct) =>
        await db.QueryAsync("select id, run_at, set_name, stack, state, detail from backup_tests order by run_at desc limit $1", r => new TestRow(r.GetGuid(0), r.GetFieldValue<DateTimeOffset>(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4), r.GetString(5)), ct, count);

    // ---- state

    public async Task<string?> StateAsync(string key, CancellationToken ct) => (await db.QueryAsync("select value from backup_state where key = $1", r => r.GetString(0), ct, key)).FirstOrDefault();

    public async Task SetStateAsync(string key, string value, CancellationToken ct) =>
        await db.ExecAsync("insert into backup_state (key, value) values ($1, $2) on conflict (key) do update set value = excluded.value", ct, key, value);

    // ---- where a target's key lies (decision 210)

    public async Task<bool> SetKeyModeAsync(Guid id, string mode, CancellationToken ct) => await db.ExecAsync("update backup_targets set key_mode = $2 where id = $1", ct, id, mode) > 0;

    public async Task SetKeyThereAsync(Guid id, bool there, CancellationToken ct) => await db.ExecAsync("update backup_targets set key_there = $2 where id = $1", ct, id, there);

    // ---- the gaps that were told (decision 207)

    public async Task<HashSet<(string Stack, string Item, string Reason)>> ToldGapsAsync(CancellationToken ct) =>
        [.. await db.QueryAsync("select stack, item, reason from backup_told_gaps", r => (r.GetString(0), r.GetString(1), r.GetString(2)), ct)];

    public async Task TellGapAsync(string stack, string item, string reason, CancellationToken ct) =>
        await db.ExecAsync("insert into backup_told_gaps (stack, item, reason) values ($1, $2, $3) on conflict do nothing", ct, stack, item, reason);

    public async Task ForgetGapAsync(string stack, string item, string reason, CancellationToken ct) =>
        await db.ExecAsync("delete from backup_told_gaps where stack = $1 and item = $2 and reason = $3", ct, stack, item, reason);

    // ---- the stacks

    public async Task<IReadOnlyList<string>> StackNamesAsync(CancellationToken ct) => await db.QueryAsync("select name from stacks order by name", r => r.GetString(0), ct);

    private sealed record VersionOut(int Version, string Compose, string Env, string Note, string AuthorKind, DateTimeOffset CreatedAt);
    private sealed record StackOut(string Name, string Kind, string? Address, string? Database, int? CurrentVersion, IReadOnlyList<VersionOut> Versions);

    /// <summary>Every stack the app keeps with every version of it (the compose text and the env text in CLEAR), as the JSON that goes into one encrypted file. A sealed env that cannot be opened (the secret key changed) is an error: a backup that silently lacks it would be a lie.</summary>
    public async Task<byte[]> ExportStacksAsync(CancellationToken ct)
    {
        var stacks = await db.QueryAsync("select id, name, kind, address, database, current_version from stacks order by name",
            r => (Id: r.GetGuid(0), Name: r.GetString(1), Kind: r.GetString(2), Address: r.IsDBNull(3) ? null : r.GetString(3), Database: r.IsDBNull(4) ? null : r.GetString(4), Current: r.IsDBNull(5) ? (int?)null : r.GetInt32(5)), ct);
        var all = new List<StackOut>();
        foreach (var s in stacks)
        {
            var versions = await db.QueryAsync("select id, version, compose, env, note, author_kind, created_at from stack_versions where stack_id = $1 order by version",
                r => (Id: r.GetGuid(0), Version: r.GetInt32(1), Compose: r.GetString(2), Env: r.IsDBNull(3) ? null : r.GetFieldValue<byte[]>(3), Note: r.GetString(4), Author: r.GetString(5), At: r.GetFieldValue<DateTimeOffset>(6)), ct, s.Id);
            all.Add(new StackOut(s.Name, s.Kind, s.Address, s.Database, s.Current,
                [.. versions.Select(v => new VersionOut(v.Version, v.Compose, v.Env is null ? "" : secrets.Decrypt(v.Env, v.Id) ?? throw new InvalidOperationException("A sealed env cannot be opened."), v.Note, v.Author, v.At))]));
        }
        return JsonSerializer.SerializeToUtf8Bytes(new { stacks = all }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
    }
}
