using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Base.Data;
using Base.Web.Settings;
using DockerApp.Backup;
using DockerApp.Databases;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Copies;

/// <summary>A database in a container of the stack itself: its service, the container, its engine (<c>postgres</c>, <c>mariadb</c>, <c>mysql</c>) and the volume that holds its data (not copied as a volume: the dump is its copy).
/// <see cref="DataVolumes"/> are all of them, copied as they are when a way back cannot dump it (decision 222); <see cref="Ready"/> is false for a container that does not run now or restarts.</summary>
public sealed record OwnDb(string Service, string Container, string Engine, string? DataVolume, IReadOnlyList<string>? DataVolumes = null, bool Ready = true);

/// <summary>What a pre-update point of a stack holds (decision 187): its own databases, its database on the shared server (name and the container of the server), the named volumes that hold more than a database's data, and the room it needs.
/// <see cref="Without"/> are the database folders a volume's copy leaves out, <see cref="LeftOut"/> what the point does not hold, with the reason (decision 207).</summary>
public sealed record PointPlan(IReadOnlyList<OwnDb> Databases, string? SharedDatabase, string? SharedContainer, IReadOnlyList<string> Volumes, long Estimate,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Without = null, IReadOnlyList<SkippedItem>? LeftOut = null)
{
    /// <summary>The folders of this volume that are a database's own: not copied, and never removed or written when the volume is put back.</summary>
    public IReadOnlyList<string> Keep(string volume) => Without?.GetValueOrDefault(volume) ?? [];

    public bool Any => Databases.Count > 0 || SharedDatabase is not null || Volumes.Count > 0;
}

/// <summary>Whether a service of the version written to the files may be started by name (the deploy's rule for profiles).</summary>
public delegate Task<bool> ServiceGate(string stack, StackPaths files, string service, CancellationToken ct);

/// <summary>
/// The backup before every update and the way back with the data (decision 187). A point is made as a step of the job: a dump of each database made INSIDE its container (<c>pg_dump -Fc</c>, <c>mariadb-dump --single-transaction</c>, by <c>docker exec</c>,
/// streamed to a 0600 file in the backup folder; the shared server's one by <c>pg_dump</c> of only that database) and the existing copy of each named volume that holds more than a database's data (decision 69), without the database's own folders when it shares the volume (decision 207). The way back stops nothing itself: the caller has stopped the new version;
/// the volumes are made again from their copies, each database is put back (own: only its service of the OLD version is started and the dump restored; shared: only that app's database is dropped and made again, then restored). Nothing in a command is a
/// secret or a text of a person: the container's own environment gives a program its user and password, a name passed its pattern.
/// </summary>
public sealed partial class PointDesk(ComposeCli compose, VolumeCopies copies, CopyStore copyStore, PointStore store, DockerAccess docker, SharedDb shared, DatabaseSnapshot databases, MachineSnapshot machine,
    NpgsqlDataSource db, SettingsStore settings, IConfiguration configuration, TimeProvider time, GuardTiming timing, ILogger<PointDesk> log)
{
    /// <summary>The disk may not pass this share with the point (a person may go on in spite of it, a tool may not).</summary>
    public const int MaxPercent = 90;

    /// <summary>How often the database of the old version is asked whether it is ready before the way back gives up.</summary>
    public const int ReadyTries = 90;

    [GeneratedRegex(@"^db-[a-z0-9_-]{1,140}-[0-9]{8}-[0-9a-f]{8}\.dump\z")] private static partial Regex DumpName();

    /// <summary><c>DOCKER_POINTS=off</c> switches the points off (the tests of other things use it, as <c>DOCKER_DRIFT=off</c>).</summary>
    public bool Enabled => !string.Equals(configuration["DOCKER_POINTS"], "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The running postgres container that serves the shared database, found by the host the connection names, wherever its stack is (decision 224). In this order: the container of exactly that name; a network alias of it on a network this app
    /// itself is on (<paramref name="ownNetworks"/>; null: not known, then on any network); a compose service of that name. The first step with exactly one container wins; a step with two is not guessed from, and neither is anything after it.
    /// </summary>
    public static string? SharedContainer(IEnumerable<ContainerFacts> all, string? host, IReadOnlySet<string>? ownNetworks = null)
    {
        if (string.IsNullOrEmpty(host)) return null;
        var running = all.Where(c => c.Running && EngineOf(c.Image) == "postgres").ToList();
        bool Is(string? name) => string.Equals(name, host, StringComparison.OrdinalIgnoreCase);
        bool Alias(ContainerFacts c) => ownNetworks is null
            ? (c.Aliases ?? []).Contains(host, StringComparer.OrdinalIgnoreCase)
            : c.Networks?.Any(n => ownNetworks.Contains(n.Key) && n.Value.Contains(host, StringComparer.OrdinalIgnoreCase)) == true;
        foreach (var step in new Func<ContainerFacts, bool>[] { c => Is(c.Name), Alias, c => Is(c.Service) })
        {
            var fits = running.Where(step).Select(c => c.Name).Distinct(StringComparer.Ordinal).ToList();
            if (fits.Count > 0) return fits.Count == 1 ? fits[0] : null;
        }
        return null;
    }

    /// <summary>The stacks that have no point: the docker app and the shared database server's own stack (their update goes through the core program later).</summary>
    public static bool Excluded(string stack) => stack is "docker-app" or "db";

    private async Task InTxAsync(Func<SqlTx, ValueTask> work)
    {
        await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
        await work(tx);
        await tx.CommitAsync(CancellationToken.None);
    }

    // ---- what a point holds

    public static string Repository(string? image)
    {
        if (image is null) return "";
        var name = image.Split('@')[0];
        var slash = name.LastIndexOf('/');
        var colon = name.IndexOf(':', slash + 1);
        return (colon >= 0 ? name[(slash + 1)..colon] : name[(slash + 1)..]).ToLowerInvariant();
    }

    /// <summary>The engine of a database image (its last path part is exactly the name), or null.</summary>
    public static string? EngineOf(string? image) => Repository(image) switch { "postgres" => "postgres", "mariadb" => "mariadb", "mysql" => "mysql", _ => null };

    /// <summary>
    /// What a point of this stack would hold, from the containers that run (the services as they run now). <paramref name="sharedDatabase"/> is the stack's database on the shared server (the stack's row), when it has one. For a
    /// <paramref name="wayBack"/> a database container of the stack counts whether it runs or not (decision 222).
    /// </summary>
    public async Task<PointPlan> PlanAsync(string stack, string? sharedDatabase, IReadOnlyList<ContainerFacts> running, CancellationToken ct, VolumeLook? look = null, bool wayBack = false)
    {
        look ??= await LookAtVolumesAsync(await EveryContainerAsync(running, ct), ct, wayBack ? stack : null);
        var own = new List<OwnDb>();
        var dataVolumes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in running.Where(r => (wayBack || r.Running) && r.Service is not null && EngineOf(r.Image) is not null).OrderBy(r => r.Service, StringComparer.Ordinal))
        {
            var mine = look.DataOf(c.Name).ToList();
            dataVolumes.UnionWith(mine);
            own.Add(new OwnDb(c.Service!, c.Name, EngineOf(c.Image)!, mine.FirstOrDefault(), mine, c.Running && c.State == "running"));
        }
        var volumes = new List<string>();
        var without = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var leftOut = new List<SkippedItem>();
        foreach (var volume in running.SelectMany(r => r.VolumeNames ?? []).Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal))
        {
            var use = look.Use(volume);
            if (use.Hold is VolumeHold.Whole or VolumeHold.Rest) volumes.Add(volume);
            if (use.Hold == VolumeHold.Rest) without[volume] = use.Without;
            if (use.Hold == VolumeHold.LeftOut) leftOut.Add(new SkippedItem(volume, use.Reason!));
            leftOut.AddRange((use.Inside ?? []).Select(s => new SkippedItem(volume + "/" + s, VolumeRules.InDatabaseFolder)));
        }
        string? container = null;
        if (sharedDatabase is not null && shared.Source is not null)
        {
            var all = await docker.ContainersAsync(ct);
            container = all.Ok ? SharedContainer(all.Value!, shared.Server()?.Host, docker.OwnNetworks(all.Value!)) : null;
        }
        else sharedDatabase = null;
        var sizes = machine.Current.Storage?.Volumes.ToDictionary(v => v.Name, v => Math.Max(0, v.Size)) ?? [];
        var estimate = volumes.Concat(dataVolumes).Distinct(StringComparer.Ordinal).Sum(v => sizes.GetValueOrDefault(v));
        if (sharedDatabase is not null) estimate += databases.Current.Databases.FirstOrDefault(d => d.Database == sharedDatabase)?.SizeBytes ?? 0;
        return new PointPlan(own, sharedDatabase, container, volumes, estimate, without, leftOut);
    }

    /// <summary>Every container of the machine (those the app does not show too): another container than the stack's may mount its volume.</summary>
    private async Task<IReadOnlyList<ContainerFacts>> EveryContainerAsync(IReadOnlyList<ContainerFacts> known, CancellationToken ct)
    {
        var shown = await docker.ContainersAsync(ct);
        var hidden = await docker.HiddenContainersAsync(ct);
        return [.. known.Concat(shown.Ok ? shown.Value! : []).Concat(hidden.Ok ? hidden.Value! : []).DistinctBy(c => c.FullId)];
    }

    /// <summary>
    /// What Docker says about who mounts the volumes a running database mounts: the target and, from the mounts as they were asked for, the folder of the volume (the engine's list of mounts does not say it). A container that cannot be described makes
    /// those of its volumes unreadable (nothing is guessed); one that is gone meanwhile mounts nothing.
    /// </summary>
    public async Task<VolumeLook> LookAtVolumesAsync(IReadOnlyList<ContainerFacts> all, CancellationToken ct, string? alsoStoppedOf = null)
    {
        // for a way back a stopped database of that stack is one too: its folder is what may have to be copied as it is (decision 222)
        bool Database(ContainerFacts c) => (c.Running || alsoStoppedOf is not null && c.Stack == alsoStoppedOf) && EngineOf(c.Image) is not null;
        var wanted = all.Where(Database).SelectMany(c => c.VolumeNames ?? []).ToHashSet(StringComparer.Ordinal);
        var mounts = new List<VolumeMount>();
        var unreadable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in all.Where(c => c.VolumeNames?.Any(wanted.Contains) == true))
        {
            var facts = await docker.RunningFactsAsync(c.FullId, ct);
            if (!facts.Ok)
            {
                if (facts.Code != "not_found") unreadable.UnionWith(c.VolumeNames!.Where(wanted.Contains));
                continue;
            }
            foreach (var m in facts.Value!.Mounts.Where(m => m.Kind == "volume" && m.Source is not null && wanted.Contains(m.Source)))
                mounts.Add(new VolumeMount(m.Source!, c.Name, m.Target, facts.Value.HostMounts.FirstOrDefault(h => h.Target.TrimEnd('/') == m.Target.TrimEnd('/'))?.Subpath, Database(c)));
        }
        return new VolumeLook(mounts, unreadable);
    }

    /// <summary>
    /// The folders databases keep in volumes NOW, whether their containers run or not (a new version whose database crashes has its folder all the same). A way back looks this up BEFORE it takes the stack down (afterwards no container says it any more) and leaves
    /// those folders alone too, besides the ones the point left out: a version that moved its database to another folder of a shared volume leaves that folder behind, unused.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> DatabaseFoldersAsync(CancellationToken ct)
    {
        var folders = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var c in (await EveryContainerAsync([], ct)).Where(c => EngineOf(c.Image) is not null && c.VolumeNames is { Count: > 0 }))
        {
            var facts = await docker.RunningFactsAsync(c.FullId, ct);
            if (!facts.Ok) continue;                        // what cannot be asked is still guarded by the script's own look for database files
            foreach (var m in facts.Value!.Mounts.Where(m => m.Kind == "volume" && m.Source is not null && VolumeRules.IsDataFolder(m.Target)))
            {
                if (VolumeRules.Folder(facts.Value.HostMounts.FirstOrDefault(h => h.Target.TrimEnd('/') == m.Target.TrimEnd('/'))?.Subpath) is not { } folder) continue;
                if (!folders.TryGetValue(m.Source!, out var list)) folders[m.Source!] = list = [];
                if (!list.Contains(folder, StringComparer.Ordinal)) list.Add(folder);
            }
        }
        return folders.ToDictionary(f => f.Key, f => (IReadOnlyList<string>)f.Value, StringComparer.Ordinal);
    }

    /// <summary>The refusal code of a point that would not fit: no backup folder, or the disk would pass <see cref="MaxPercent"/>. Null when it is fine or there is nothing to back up.</summary>
    public string? SpaceRefusal(PointPlan plan)
    {
        if (!plan.Any) return null;
        var space = copies.Space();
        if (!space.Configured || space.Total <= 0) return "backup_space";
        return 100.0 * (space.Total - space.Free + plan.Estimate) / space.Total > MaxPercent ? "backup_space" : null;
    }

    // ---- the point

    private string DumpPath(string dir, string stack, string part, Guid id) => $"{dir}/db-{stack}-{part}-{time.GetUtcNow().UtcDateTime:yyyyMMdd}-{id.ToString("N")[..8]}.dump";

    /// <summary>
    /// The database user of a postgres command, chosen inside the container: the image's own superuser (<c>POSTGRES_USER</c>) when the local socket lets it in, else <c>postgres</c>.
    /// The commands run as the system user <c>postgres</c> (<see cref="ExecUser"/>), so a server whose local socket trusts only its own system user (peer) lets them in too.
    /// </summary>
    public const string PgUser = "U=\"${POSTGRES_USER:-postgres}\"; psql -X -q -U \"$U\" -d template1 -Atc 'select 1' >/dev/null 2>&1 || U=postgres; ";

    /// <summary>The system user a command of this engine runs as inside its container: <c>postgres</c> for postgres, the image's default otherwise.</summary>
    public static string? ExecUser(string? engine) => engine == "postgres" ? "postgres" : null;

    /// <summary>The last line the program wrote to its error stream, made safe for a job line (printable, at most 200 characters): why a dump or a restore failed.</summary>
    public static string Reason(ComposeResult run) =>
        run.Tail.LastOrDefault(l => !string.IsNullOrWhiteSpace(l)) is { } line ? new string([.. line.Where(ch => ch >= ' ' && ch != '\u007f').Take(200)]) : run.Code;

    public static string[] DumpCommand(string engine) => engine == "postgres"
        ? ["sh", "-c", PgUser + "D=\"${POSTGRES_DB:-${POSTGRES_USER:-postgres}}\"; exec pg_dump -Fc -U \"$U\" -d \"$D\""]
        : ["sh", "-c", "if command -v mariadb-dump >/dev/null 2>&1; then D=mariadb-dump; else D=mysqldump; fi; export MYSQL_PWD=\"${MARIADB_ROOT_PASSWORD:-$MYSQL_ROOT_PASSWORD}\"; DB=\"${MARIADB_DATABASE:-$MYSQL_DATABASE}\"; "
            + "if [ -n \"$DB\" ]; then exec $D --single-transaction --add-drop-database -uroot --databases \"$DB\"; else exec $D --single-transaction --add-drop-database -uroot --all-databases; fi"];

    public static string[] RestoreCommand(string engine) => engine == "postgres"
        // into a FRESH database: the database is dropped (what the new version added goes with it) and made again by `pg_restore --create`, connected to template1. No --single-transaction: --create forbids it.
        // The user and the database come from the container's own environment, never from a line of ours.
        ? ["sh", "-c", PgUser + "D=\"${POSTGRES_DB:-${POSTGRES_USER:-postgres}}\"; dropdb --if-exists --force --maintenance-db=template1 -U \"$U\" \"$D\" && exec pg_restore --create -U \"$U\" -d template1"]
        : ["sh", "-c", "if command -v mariadb >/dev/null 2>&1; then C=mariadb; else C=mysql; fi; export MYSQL_PWD=\"${MARIADB_ROOT_PASSWORD:-$MYSQL_ROOT_PASSWORD}\"; exec $C -uroot"];

    public static string[] ReadyCommand(string engine) => engine == "postgres"
        ? ["sh", "-c", "pg_isready -q"]
        : ["sh", "-c", "if command -v mariadb-admin >/dev/null 2>&1; then A=mariadb-admin; else A=mysqladmin; fi; export MYSQL_PWD=\"${MARIADB_ROOT_PASSWORD:-$MYSQL_ROOT_PASSWORD}\"; exec $A -uroot ping --silent"];

    /// <summary>Only that database of the shared server: the name is an argument (<c>$0</c>), never part of the line.</summary>
    public static string[] SharedDumpCommand(string database) => ["sh", "-c", PgUser + "exec pg_dump -Fc -U \"$U\" -d \"$0\"", database];

    public static string[] SharedRestoreCommand(string database, string role) =>
        ["sh", "-c", PgUser + "exec pg_restore --single-transaction --no-owner --role=\"$1\" -U \"$U\" -d \"$0\"", database, role];

    private static async Task<(long Size, string Sha)> FingerprintAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        return (file.Length, Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct)));
    }

    /// <summary>
    /// Makes the point: every dump and volume copy, then one transaction that holds the rows. A failure removes what was made so far and says a fixed code (<c>backup_failed</c>, <c>no_backup_dir</c>, <c>disk_full</c>). <paramref name="note"/> tells the job what happens.
    /// For a <paramref name="wayBack"/> a database that cannot be dumped is copied as its folder is (decision 222): the stack's containers are stopped, the volumes copied, and the containers that ran are started again; only when that fails too the answer is
    /// <c>cold_copy_failed</c>.
    /// </summary>
    public async Task<(PointRow? Point, string? Code)> TakeAsync(string job, string stack, int before, int after, PointPlan plan, Action<string> note, CancellationToken ct, bool wayBack = false)
    {
        var said = note;
        note = line => { if (line.Contains("\"failed\"", StringComparison.Ordinal)) log.LogWarning("The backup point of {Stack} failed: {Line}", stack, line); said(line); };
        var dir = copies.Dir;
        if (dir is null) return (null, "no_backup_dir");
        var id = Guid.NewGuid();
        var now = time.GetUtcNow();
        var days = CopyRules.KeepDays(await settings.GetInstanceAsync(ct));
        var files = new List<PointFile>();
        var newCopies = new List<NewCopy>();
        var made = new List<string>();
        void Undo()
        {
            foreach (var path in made) { try { File.Delete(path); File.Delete(path + ".sha256"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        }
        try
        {
            var cold = new List<OwnDb>();
            foreach (var d in plan.Databases)
            {
                if (wayBack && !d.Ready) { note("{\"point\": \"not_running\", \"service\": \"" + d.Service + "\"}"); cold.Add(d); continue; }
                var path = DumpPath(dir, stack, d.Service, id);
                var run = await compose.ExecToFileAsync(d.Container, DumpCommand(d.Engine), path, ComposeCli.ExecLimit, ct, ExecUser(d.Engine));
                if (!run.Ok)
                {
                    note("{\"point\": \"failed\", \"step\": \"dump\", \"service\": \"" + d.Service + "\"" + ", \"reason\": " + System.Text.Json.JsonSerializer.Serialize(Reason(run)) + "}");
                    if (wayBack) { cold.Add(d); continue; }
                    Undo(); return (null, "backup_failed");
                }
                made.Add(path);
                var (size, sha) = await FingerprintAsync(path, ct);
                if (size == 0)
                {
                    note("{\"point\": \"failed\", \"step\": \"dump_empty\", \"service\": \"" + d.Service + "\"}");
                    if (wayBack) { cold.Add(d); continue; }
                    Undo(); return (null, "backup_failed");
                }
                files.Add(new PointFile(Guid.NewGuid(), "db_own", d.Service, d.Engine, path, size, sha, null));
            }
            if (plan.SharedDatabase is { } shareddb)
            {
                if (plan.SharedContainer is not { } container) { note("{\"point\": \"failed\", \"step\": \"shared_container\"}"); Undo(); return (null, "backup_failed"); }
                var path = DumpPath(dir, stack, "shared", id);
                var run = await compose.ExecToFileAsync(container, SharedDumpCommand(shareddb), path, ComposeCli.ExecLimit, ct, ExecUser("postgres"));
                if (!run.Ok) { note("{\"point\": \"failed\", \"step\": \"dump\", \"service\": \"shared\"" + ", \"reason\": " + System.Text.Json.JsonSerializer.Serialize(Reason(run)) + "}"); Undo(); return (null, "backup_failed"); }
                made.Add(path);
                var (size, sha) = await FingerprintAsync(path, ct);
                if (size == 0) { note("{\"point\": \"failed\", \"step\": \"dump_empty\", \"service\": \"shared\"}"); Undo(); return (null, "backup_failed"); }
                files.Add(new PointFile(Guid.NewGuid(), "db_shared", shareddb, "postgres", path, size, sha, null));
            }
            // the databases that could not be dumped, as their folders are: a volume file that names its engine is such a raw copy, and it is put back as a whole
            var raw = cold.SelectMany(d => (d.DataVolumes ?? []).Select(v => (Volume: v, d.Engine))).DistinctBy(x => x.Volume).ToList();
            if (cold.Count > 0)
            {
                async Task<string> CopyRawAsync()
                {
                    foreach (var (volume, engine) in raw)
                    {
                        var copyId = Guid.NewGuid();
                        var backup = await copies.BackupAsync(volume, copyId, ct);
                        if (!backup.Ok) return backup.Code;
                        made.Add(backup.Path!);
                        newCopies.Add(new NewCopy(copyId, "volume", volume, backup.Path!, backup.Size, backup.Sha256!, now, now.AddDays(days), backup.StackProject, backup.StackVolume));
                        files.Add(new PointFile(Guid.NewGuid(), "volume", volume, engine, backup.Path, backup.Size, backup.Sha256, copyId));
                        note("{\"point\": \"raw_copy\", \"volume\": " + System.Text.Json.JsonSerializer.Serialize(volume) + "}");
                    }
                    return "ok";
                }
                // a database whose data is in no volume (a folder of the machine) cannot be copied
                var code = cold.Any(d => d.DataVolumes is not { Count: > 0 }) ? "no_volume" : await WhileStoppedAsync(stack, CopyRawAsync, ct);
                if (code != "ok") { note("{\"point\": \"failed\", \"step\": \"raw_copy\", \"reason\": " + System.Text.Json.JsonSerializer.Serialize(code) + "}"); Undo(); return (null, "cold_copy_failed"); }
            }
            foreach (var gap in plan.LeftOut ?? []) note("{\"point\": \"left_out\", \"volume\": " + System.Text.Json.JsonSerializer.Serialize(gap.Item) + ", \"reason\": \"" + gap.Reason + "\"}");
            foreach (var volume in plan.Volumes.Where(v => raw.All(r => r.Volume != v)))
            {
                var copyId = Guid.NewGuid();
                var keep = plan.Keep(volume);
                var backup = await copies.BackupAsync(volume, copyId, ct, keep);
                if (!backup.Ok) { note("{\"point\": \"failed\", \"step\": \"volume\"}"); Undo(); return (null, backup.Code is "no_backup_dir" ? "no_backup_dir" : "backup_failed"); }
                made.Add(backup.Path!);
                newCopies.Add(new NewCopy(copyId, "volume", volume, backup.Path!, backup.Size, backup.Sha256!, now, now.AddDays(days), backup.StackProject, backup.StackVolume, keep.Count > 0));
                files.Add(new PointFile(Guid.NewGuid(), "volume", volume, null, backup.Path, backup.Size, backup.Sha256, copyId, keep.Count == 0 ? null : [.. keep]));
            }
            var row = new PointRow(id, job, stack, before, after, now, now.AddDays(days), null);
            await InTxAsync(async tx =>
            {
                foreach (var c in newCopies) await copyStore.InsertAsync(tx, c, CancellationToken.None);
                await store.InsertAsync(tx, row, files, CancellationToken.None);
            });
            note("{\"point\": \"taken\", \"databases\": " + (plan.Databases.Count + (plan.SharedDatabase is null ? 0 : 1)) + ", \"volumes\": " + plan.Volumes.Count + "}");
            return (row, null);
        }
        catch (Exception e) when (e is not OperationCanceledException && (e is IOException or UnauthorizedAccessException or NpgsqlException or InvalidOperationException))
        {
            log.LogError(e, "A pre-update point of {Stack} could not be made", stack);
            Undo();
            return (null, "backup_failed");
        }
        catch (OperationCanceledException) { Undo(); throw; }
    }

    /// <summary>
    /// Stops the containers of a stack, does <paramref name="work"/> and starts again the ones that ran, whatever the work did (decision 222): a copy of a database's folder is only a copy while nothing writes into it. The code of the work, or why the
    /// containers could not be stopped.
    /// </summary>
    private async Task<string> WhileStoppedAsync(string stack, Func<Task<string>> work, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) return all.Code;
        var ran = all.Value!.Where(c => c.Stack == stack && c.Running).Select(c => c.Name).ToList();
        // the roll-out this is a part of was allowed to change the stack already, a core one too: the stop is the app's own step
        var by = new Asker(true);
        async Task<string> ActAsync(string scope, string verb, string target)
        {
            for (var i = 0; ; i++)
            {
                var done = await docker.ActAsync(scope, verb, target, _ => { }, CancellationToken.None, by);
                if (done.Code != "busy" || i >= ReadyTries) return done.Code;
                await Task.Delay(timing.PlainEvery, time, ct);                  // another action of the app runs: it is short
            }
        }
        try
        {
            if (ran.Count > 0 && await ActAsync("project", "stop", stack) is var code && code != "ok") return code;
            return await work();
        }
        finally
        {
            foreach (var name in ran)
                if (await ActAsync("container", "start", name) is var code && code != "ok") log.LogWarning("A container stopped for a copy was not started again ({Code})", code);
        }
    }

    // ---- the way back

    /// <summary>The point, the newest made for exactly this step (the stack ran <paramref name="before"/>, now it runs <paramref name="after"/>), that can still be used; null when there is none.</summary>
    public async Task<PointRow?> ForStepAsync(string stack, int before, int after, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return await store.ForStepAsync(tx, stack, before, after, ct) is { } p && p.Usable(time.GetUtcNow()) ? p : null;
    }

    public async Task<Point?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return await store.GetAsync(tx, id, ct);
    }

    /// <summary>
    /// Puts the data of a point back (the new version is stopped; <paramref name="old"/> are the files of the version that runs afterwards). Everything is looked at first (the point's time, every file, every fingerprint) and nothing is touched when one is wrong
    /// (<c>point_gone</c>). Then the volumes (a volume that exists is removed and made again from its copy), the shared database (dropped and made again, only the one of this stack, owned by its user, then restored) and each own database (only its service of the old
    /// version is started, asked until ready, and the dump restored). The result is <c>ok</c> or a fixed code (<c>volume_failed</c>, <c>db_failed</c>); on a code the stack must stay stopped.
    /// </summary>
    public async Task<string> PutBackAsync(Point point, string stack, StackPaths old, ServiceGate mayStart, Action<string> note, CancellationToken ct, IReadOnlyDictionary<string, IReadOnlyList<string>>? nowKept = null)
    {
        var now = time.GetUtcNow();
        if (!point.Row.Usable(now)) return "point_gone";
        var dir = copies.Dir;
        if (dir is null) return "point_gone";
        var rows = new Dictionary<Guid, CopyRow>();
        foreach (var f in point.Files)
        {
            if (f.Kind == "volume")
            {
                CopyRow? copy = null;
                if (f.CopyId is { } cid) await InTxAsync(async tx => copy = await copyStore.FindAsync(tx, cid, CancellationToken.None));
                if (copy is null || !copy.Usable(now) || !File.Exists(copy.Path) || copy.Sha256 is null) return "point_gone";
                // the fingerprint of the row decides, and it is checked here BEFORE the live volume is touched (the helper checks it again inside)
                if ((await FingerprintAsync(copy.Path, ct)).Sha != copy.Sha256) { note("{\"data\": \"failed\", \"step\": \"volume_changed\"}"); return "point_gone"; }
                rows[f.Id] = copy;
            }
            else
            {
                if (f.Path is null || Path.GetDirectoryName(f.Path) != dir || !DumpName().IsMatch(Path.GetFileName(f.Path)) || !File.Exists(f.Path) || f.Sha256 is null) return "point_gone";
                if ((await FingerprintAsync(f.Path, ct)).Sha != f.Sha256) return "point_gone";
            }
        }
        foreach (var f in point.Files.Where(f => f.Kind == "volume"))
        {
            // a raw copy of a database's folder is the whole volume: nothing of the present one is kept beside it
            IReadOnlyList<string> keep = f.Engine is not null ? [] : [.. (f.Keep ?? []).Union(nowKept?.GetValueOrDefault(f.Name) ?? [], StringComparer.Ordinal)];
            if (await PutVolumeAsync(f.Name, keep, token => copies.RestoreAsync(rows[f.Id], token), token => copies.MergeCopyAsync(rows[f.Id], keep, token), note, ct) != "ok") return "volume_failed";
        }
        if (point.Files.FirstOrDefault(f => f.Kind == "db_shared") is { } sharedFile && await PutSharedAsync(stack, sharedFile.Name, sharedFile.Path!, note, ct) != "ok") return "db_failed";
        foreach (var f in point.Files.Where(f => f.Kind == "db_own"))
            if (await PutOwnAsync(stack, f.Name, f.Engine ?? "postgres", f.Path!, old, mayStart, note, ct) != "ok") return "db_failed";
        note("{\"data\": \"back\", \"from\": \"" + point.Row.CreatedAt.UtcDateTime.ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\"}");
        return "ok";
    }

    /// <summary>
    /// Replaces a named volume (the pieces of the way back and of the restore from a machine backup, decision 203): a volume that exists is removed, then <paramref name="restore"/> makes it again from the data it holds. <c>ok</c> or <c>volume_failed</c>.
    /// </summary>
    public async Task<string> ReplaceVolumeAsync(string volume, Func<CancellationToken, Task<string>> restore, Action<string> note, CancellationToken ct)
    {
        var exists = await docker.VolumeExistsAsync(volume, ct);
        if (!exists.Ok) { note("{\"data\": \"failed\", \"step\": \"volume\"}"); return "volume_failed"; }
        if (exists.Value)
        {
            var gone = await docker.RemoveVolumeAsync(volume, ct);
            if (!gone.Ok) { note("{\"data\": \"failed\", \"step\": \"volume_remove\"}"); return "volume_failed"; }
        }
        var code = await restore(ct);
        if (code != "ok") { note("{\"data\": \"failed\", \"step\": \"volume_restore\"}"); return "volume_failed"; }
        return "ok";
    }

    /// <summary>
    /// Puts one volume's data back (decision 207). Without <paramref name="keep"/> it is <see cref="ReplaceVolumeAsync"/> with <paramref name="create"/>. With it, a database keeps those folders in the volume: a volume that exists is NEVER removed,
    /// <paramref name="merge"/> puts the archive back beside them; only a volume that does not exist is made new.
    /// </summary>
    public async Task<string> PutVolumeAsync(string volume, IReadOnlyList<string> keep, Func<CancellationToken, Task<string>> create, Func<CancellationToken, Task<string>> merge, Action<string> note, CancellationToken ct)
    {
        if (keep.Count == 0) return await ReplaceVolumeAsync(volume, create, note, ct);
        var exists = await docker.VolumeExistsAsync(volume, ct);
        if (!exists.Ok) { note("{\"data\": \"failed\", \"step\": \"volume\"}"); return "volume_failed"; }
        var code = await (exists.Value ? merge(ct) : create(ct));
        if (code != "ok") { note("{\"data\": \"failed\", \"step\": \"volume_restore\"}"); return "volume_failed"; }
        return "ok";
    }

    /// <summary>Puts a stack's database on the shared server back from a dump file: only that database is dropped and made again (owned by the stack's user), then restored. <c>ok</c> or <c>db_failed</c>.</summary>
    public async Task<string> PutSharedAsync(string stack, string database, string path, Action<string> note, CancellationToken ct)
    {
        if (shared.Source is not { } server || !DbNames.ValidId(stack)) { note("{\"data\": \"failed\", \"step\": \"shared_server\"}"); return "db_failed"; }
        var all = await docker.ContainersAsync(ct);
        var container = all.Ok ? SharedContainer(all.Value!, shared.Server()?.Host, docker.OwnNetworks(all.Value!)) : null;
        if (container is null) { note("{\"data\": \"failed\", \"step\": \"shared_container\"}"); return "db_failed"; }
        var made = await DatabaseAdmin.RecreateAsync(server, stack, database, ct, log);
        if (!made.Ok) { note("{\"data\": \"failed\", \"step\": \"shared_recreate\"}"); return "db_failed"; }
        var run = await compose.ExecFromFileAsync(container, SharedRestoreCommand(database, DbNames.Role(stack)), path, ComposeCli.ExecLimit, ct, ExecUser("postgres"));
        if (!run.Ok) { note("{\"data\": \"failed\", \"step\": \"shared_restore\"" + ", \"reason\": " + System.Text.Json.JsonSerializer.Serialize(Reason(run)) + "}"); return "db_failed"; }
        return "ok";
    }

    /// <summary>
    /// Puts a database in a container of the stack's own back from a dump file: only its service of <paramref name="files"/> (the version that runs afterwards) is started, asked until ready, and the dump restored into a fresh database. <c>ok</c> or <c>db_failed</c>.
    /// </summary>
    public async Task<string> PutOwnAsync(string stack, string service, string engine, string path, StackPaths files, ServiceGate mayStart, Action<string> note, CancellationToken ct)
    {
        // a service that hides behind a profile in a version the rules refuse is not started by name; its dump is kept and the stack stays stopped
        if (!await mayStart(stack, files, service, ct)) { note("{\"data\": \"failed\", \"step\": \"db_start\"}"); return "db_failed"; }
        var up = await compose.UpServicesAsync(stack, files.Compose, files.Env, [service], ct);
        if (!up.Ok) { note("{\"data\": \"failed\", \"step\": \"db_start\"}"); return "db_failed"; }
        var container = await ContainerOfServiceAsync(stack, service, ct);
        if (container is null) { note("{\"data\": \"failed\", \"step\": \"db_container\"}"); return "db_failed"; }
        var ready = false;
        for (var i = 0; i < ReadyTries && !ready; i++)
        {
            ready = (await compose.ExecAsync(container, ReadyCommand(engine), TimeSpan.FromSeconds(30), ct, ExecUser(engine))).Ok;
            if (!ready) await Task.Delay(timing.Every, time, ct);
        }
        if (!ready) { note("{\"data\": \"failed\", \"step\": \"db_ready\"}"); return "db_failed"; }
        var run = await compose.ExecFromFileAsync(container, RestoreCommand(engine), path, ComposeCli.ExecLimit, ct, ExecUser(engine));
        if (!run.Ok) { note("{\"data\": \"failed\", \"step\": \"db_restore\"" + ", \"reason\": " + System.Text.Json.JsonSerializer.Serialize(Reason(run)) + "}"); return "db_failed"; }
        return "ok";
    }

    private async Task<string?> ContainerOfServiceAsync(string stack, string service, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        return all.Ok ? all.Value!.FirstOrDefault(c => c.Stack == stack && c.Service == service && c.Running)?.Name : null;
    }

    // ---- the end of a point

    /// <summary>Removes the dump files of the points whose time is over and marks them (the volume copies of a point are in <c>copies</c> and go with those, <see cref="StorageDesk.RemoveExpiredAsync"/>). Returns how many points were removed.</summary>
    public async Task<int> RemoveExpiredAsync(CancellationToken ct)
    {
        var removed = 0;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            var now = time.GetUtcNow();
            var dir = copies.Dir;
            foreach (var row in await store.ExpiredAsync(tx, now, ct))
            {
                var ok = true;
                foreach (var f in await store.FilesAsync(tx, row.Id, ct))
                {
                    if (f.Kind == "volume" || f.Path is null) continue;
                    if (dir is null || Path.GetDirectoryName(f.Path) != dir || !DumpName().IsMatch(Path.GetFileName(f.Path))) continue;
                    try { File.Delete(f.Path); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ok = false; }
                }
                if (!ok) continue;
                await store.MarkRemovedAsync(tx, row.Id, now, ct);
                removed++;
            }
            await tx.CommitAsync(ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            log.LogError(e, "The points whose time is over could not be removed");
        }
        return removed;
    }
}
