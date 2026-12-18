using System.Reflection;
using System.Security.Cryptography;
using Base.Core;
using Base.Data;
using Base.Ui;
using Base.Web;
using Base.Web.Backup;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Events;
using DockerApp.Machine;
using DockerApp.History;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Backup;

/// <summary>What a start or a run gave: <c>ok</c>, <c>busy</c> (another run is going), or the fixed code of the failure; the set's name and the run's job (for the page).</summary>
public sealed record RunOutcome(string Code, string? Set = null, long? Job = null, string? Step = null)
{
    public bool Ok => Code == "ok";
}

/// <summary>
/// The backup of the whole machine (decision 188). One run makes one SET: for every stack (the ones the app keeps and every running Compose project it sees) the dumps of its databases made inside their containers (as PointDesk makes them, decision 187),
/// the whole shared database server (every database and the roles) once, every named volume that is no database's data as an archive (the volume copy of decision 69, into a private folder), every stored stack with all its versions as one JSON file, and
/// a manifest. Every file is encrypted with the base's <see cref="EncryptedStream"/> under the machine's backup key BEFORE it reaches a target; a plain file lives in the private temp folder only until it is encrypted and is deleted at once, also on failure.
/// The manifest is written last, so a set without it is incomplete and is removed at the next run. Retention (<see cref="BackupRetention"/>) runs on every target after a good set only. One run at a time. The steps are shown by the base's JobRuns.
/// </summary>
public sealed partial class BackupDesk(DockerAccess docker, ComposeCli compose, VolumeCopies copies, PointDesk points, SharedDb shared, BackupKeys keys, NasTargets nas, BackupStore store, BackupTemp temps, JobRuns runs, HubMessages messages, EventMessages texts,
    NpgsqlDataSource db, JobHistory history, TimeProvider time, IHostApplicationLifetime lifetime, ILogger<BackupDesk> log, IConfiguration configuration)
{
    public const string TempFolder = ".machine-tmp", JobKind = "machine-backup";

    public static readonly JobStepDef[] Steps = [new("dumps", 3), new("volumes", 6), new("stacks", 1), new("write", 1), new("retention", 1)];

    /// <summary>The fullest the disk of the backup folder may be after a step of the backup (percent); <c>DOCKER_BACKUP_MAX_PERCENT</c> may set it lower or higher (1 to 95).</summary>
    public int MaxPercent => int.TryParse(configuration["DOCKER_BACKUP_MAX_PERCENT"], out var p) && p is >= 1 and <= 95 ? p : 85;

    /// <summary>How many sets a folder on this machine keeps at most (<c>DOCKER_BACKUP_KEEP</c>, 1 to 30, default 3): the disk of the machine is not a place for a month of full sets.</summary>
    public int KeepLocal => int.TryParse(configuration["DOCKER_BACKUP_KEEP"], out var k) && k is >= 1 and <= 30 ? k : 3;

    /// <summary>Whether <paramref name="extra"/> more bytes on the disk of the backup folder leave it at or below <see cref="MaxPercent"/>.</summary>
    public static bool Fits(BackupSpace space, long extra, int maxPercent) => space.Total > 0 && 100.0 * (space.Total - space.Free + Math.Max(0, extra)) / space.Total <= maxPercent;

    private bool Fits(long extra) => Fits(copies.Space(), extra, MaxPercent);

    /// <summary>
    /// What a new set is expected to need on the disk. With an earlier run that ended ok: its size (the encrypted bytes it really took) times 1.25, plus the biggest plain piece (the plain file of one step beside its encrypted one).
    /// Without one: the plain sizes of all pieces plus the biggest piece (the plain size overstates a dump; it is only the first guess).
    /// </summary>
    public static long EstimateBytes(long? lastGoodBytes, IReadOnlyList<long> pieces)
    {
        var biggest = pieces.Count == 0 ? 0 : pieces.Max();
        return lastGoodBytes is > 0 ? (long)Math.Ceiling(lastGoodBytes.Value * 1.25) + biggest : pieces.Sum() + biggest;
    }

    private readonly SemaphoreSlim _one = new(1, 1);
    private Task? _running;

    /// <summary>The name of the set the last start makes.</summary>
    public string? LastSet { get; private set; }

    /// <summary>A run is going now.</summary>
    public bool Busy => _one.CurrentCount == 0;

    /// <summary>The task of the run that was started last (the tests wait for it).</summary>
    public Task Idle => _running ?? Task.CompletedTask;

    private sealed class StepFailed(string step, string code) : Exception(code)
    {
        public string Step { get; } = step;
        public string Code { get; } = code;
    }

    private sealed class TargetRun(IMachineTarget target)
    {
        public IMachineTarget Target { get; } = target;
        public IBackupTarget? Set { get; set; }
        public bool Failed { get; set; }

        /// <summary>A nas row: its id (for the last code), the lease the NAS is held awake under and the fixed code it failed with.</summary>
        public Guid? NasRow { get; init; }
        public NasSession? Lease { get; set; }
        public string? Code { get; set; }

        /// <summary>The manifest is on this target: its set is good there and is never deleted by the end of the run.</summary>
        public bool HasManifest { get; set; }
    }

    private sealed class Ctx(string set, string kind, DateTimeOffset now, string temp, byte[] key, List<TargetRun> targets)
    {
        public string Set { get; } = set;
        public string Kind { get; } = kind;
        public DateTimeOffset Now { get; } = now;
        public string Temp { get; } = temp;
        public byte[] Key { get; } = key;
        public List<TargetRun> Targets { get; } = targets;
        public List<ManifestFile> Files { get; } = [];
        public List<SkippedItem> Skipped { get; } = [];
        public List<string> Changed { get; } = [];

        /// <summary>The manifest is written on at least one target: the set is good, whatever comes after (a stop, a fault in the retention).</summary>
        public bool Complete => Targets.Any(t => t.HasManifest && !t.Failed);
        public long Bytes { get; set; }

        /// <summary>What the set was estimated to need on the disk before it began (the plain sizes).</summary>
        public long Estimate { get; set; }
        public int Number { get; set; }
        public long Job { get; set; }
        public string Step { get; set; } = "dumps";
    }

    // ---- starting

    /// <summary>Starts a run that goes on by itself (a person's button, a tool, the clock). False and <c>busy</c> when another run is going. <paramref name="kind"/> is <c>daily</c> or <c>manual</c>.</summary>
    public bool TryStart(string kind, Actor actor, out Task<RunOutcome> task)
    {
        if (!_one.Wait(0)) { task = Task.FromResult(new RunOutcome("busy")); return false; }
        var now = time.GetUtcNow();
        LastSet = BackupRules.SetName(now, kind);
        task = Task.Run(async () =>
        {
            try { return await RunHeldAsync(kind, actor, now, lifetime.ApplicationStopping); }
            finally { _one.Release(); }
        });
        _running = task;
        return true;
    }

    /// <summary>Makes one backup set and waits for it.</summary>
    public Task<RunOutcome> RunAsync(string kind, Actor? actor = null) => TryStart(kind, actor ?? Scheduled, out var task) ? task : task;

    /// <summary>The actor of the daily set: the clock.</summary>
    public static readonly Actor Scheduled = new("schedule", "schedule backup", null);

    // ---- the run

    private static string AppVersion() => (typeof(BackupDesk).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0").Split('+')[0];

    private static FileStream CreatePrivate(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous, BufferSize = 81920 };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    private async Task<RunOutcome> RunHeldAsync(string kind, Actor actor, DateTimeOffset now, CancellationToken ct)
    {
        var targets = new List<TargetRun>();
        try { return await RunCoreAsync(kind, actor, now, targets, ct); }
        finally
        {
            // the NAS is held awake only for this run: every lease is deleted here, after the end of the run (which may still remove a half set), whatever happened (a fault, a stop, a cancel)
            foreach (var t in targets) if (t.Lease is { } lease) await lease.DisposeAsync();
        }
    }

    private async Task<RunOutcome> RunCoreAsync(string kind, Actor actor, DateTimeOffset now, List<TargetRun> targets, CancellationToken ct)
    {
        var set = BackupRules.SetName(now, kind);
        var id = Ids.New();
        long job = 0;
        var line = await history.BeginAsync(actor, "backup.run", null, set);
        string step = "dumps", code = "ok";
        var retry = false;
        Ctx? cx = null;
        string? temp = null;
        var tempName = id.ToString("N");
        using var lease = temps.Begin(tempName);                         // this folder is work in progress: the sweep leaves it alone
        try
        {
            retry = actor == Scheduled && kind == BackupRules.KindDaily && await store.LastStartSinceAsync(kind, now - BackupRules.CatchUp, CancellationToken.None) is not null;   // the clock tries again only inside the catch-up window of one due moment
            job = await runs.StartAsync(JobKind, "Machine backup " + set, Steps, set, null, CancellationToken.None);
            await store.InsertRunAsync(id, set, kind, now, job, CancellationToken.None);
            var dir = copies.Dir ?? throw new StepFailed("dumps", "no_backup_dir");
            await store.EnsureDefaultTargetAsync(dir, ct);
            temps.Sweep();                                               // what a kill or a crash of an earlier run left (plain files) goes first
            temp = Path.Combine(dir, TempFolder, tempName);
            BackupRules.PrivateDirectory(temp);
            var key = await keys.BackupKeyAsync(ct) ?? throw new StepFailed("dumps", "key");
            await runs.StepAsync(job, "dumps", "running", ct);
            cx = new Ctx(set, kind, now, temp, key, targets) { Job = job };
            await OpenTargetsAsync(cx, retry, ct);
            await DumpsAndVolumesAsync(cx, ct);
            step = cx.Step = "stacks";
            await runs.StepAsync(job, "stacks", "running", ct);
            await WriteFileAsync(cx, BackupRules.Stacks, null, "stacks", null, await store.ExportStacksAsync(ct), ct);
            await runs.StepAsync(job, "stacks", "done", ct);
            step = cx.Step = "write";
            await runs.StepAsync(job, "write", "running", ct);
            await FinishSetAsync(cx, ct);                                // from here on cx.Complete: the set is good
            await runs.StepAsync(job, "write", "done", ct);
            step = cx.Step = "retention";
            await runs.StepAsync(job, "retention", "running", CancellationToken.None);
            await RetentionAsync(cx, ct);
            await runs.StepAsync(job, "retention", "done", CancellationToken.None);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            // every other fault ends the run as failed with its step (the row never stays "running"); but once the manifest is on a target the set is good and a later fault or a stop does not undo it
            if (cx?.Complete == true) log.LogWarning("The machine backup {Set} is complete; a later fault did not change that: {Kind}", set, e.GetType().Name);
            else
            {
                code = e switch { StepFailed f => f.Code, OperationCanceledException => "cancelled", BackupTargetException t => "target_" + t.Code, BackupException b => b.Code, _ => "failed" };
                if (e is StepFailed sf) step = sf.Step;
                else if (cx is not null) step = cx.Step;
                log.LogWarning("The machine backup {Set} failed at {Step} ({Code}): {Kind}", set, step, code, e.GetType().Name);
            }
        }
        finally
        {
            if (temp is not null) { try { Directory.Delete(temp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("The temporary folder of a backup could not be removed"); } }
            if (cx is not null) CryptographicOperations.ZeroMemory(cx.Key);
        }
        var outcome = await EndAsync(id, set, kind, job, step, code, cx, targets);
        await history.EndAsync(line, outcome.Ok ? "ok" : "failed");
        return outcome;
    }

    private async Task<RunOutcome> EndAsync(Guid id, string set, string kind, long job, string step, string code, Ctx? cx, List<TargetRun> targets)
    {
        var ok = code == "ok";
        if (!ok)
            foreach (var t in targets.Where(t => t.Set is not null && !t.HasManifest))       // no half set stays on any target; a set with its manifest is good there and stays
            {
                try { await t.Target.DeleteSetAsync(set, CancellationToken.None); }
                catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("A set that failed could not be removed from a target: {Kind}", e.GetType().Name); }
            }
        foreach (var t in targets) await t.Target.DisposeAsync();
        try
        {
            foreach (var t in targets.Where(t => t.NasRow is not null))        // what the page says of the NAS: the code this run ended it with, or nothing
                await store.SetTargetCodeAsync(t.NasRow!.Value, t.Failed ? t.Code ?? "failed" : null, CancellationToken.None);
            if (job != 0 && !ok) await runs.StepAsync(job, step, "failed", CancellationToken.None);
            if (job != 0) await runs.EndAsync(job, ok ? "ok" : "mb_" + code, CancellationToken.None);
            await store.EndRunAsync(id, time.GetUtcNow(), ok ? "ok" : "failed", ok ? null : step, ok ? null : code, cx?.Bytes ?? 0, cx?.Files.Count ?? 0, targets.Count(t => !t.Failed), targets.Count(t => t.Failed), cx?.Skipped ?? [], cx?.Changed ?? [], CancellationToken.None);
            if (!ok && code != "cancelled")
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                await messages.QueueAsync(tx, code == "backup_space" ? texts.BackupNoRoom(set) : texts.BackupFailed(set), CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
            else if (ok && targets.Any(t => t.Failed))              // the set is good, but a target did not take it: ONE notice that names it (a failed run has its own notice)
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                await messages.QueueAsync(tx, texts.BackupTargetFailed(targets.Where(t => t.Failed).Select(t => (t.Target.Name, t.Code ?? "failed"))), CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogError(e, "The end of a machine backup could not be written"); }
        return new RunOutcome(code, set, job == 0 ? null : job, ok ? null : step);
    }

    // ---- targets

    private async Task OpenTargetsAsync(Ctx cx, bool retry, CancellationToken ct)
    {
        foreach (var row in await store.TargetsAsync(true, ct))
        {
            TargetRun run;
            if (row.IsNas)
            {
                // a retry does not ask a NAS that refused the earlier try for a reason an hour does not change: the target fails with that code, the NAS stays asleep
                if (BackupRules.SkipNas(retry, row.LastCode))
                {
                    cx.Targets.Add(new TargetRun(new UnavailableTarget(row.Name, row.LastCode!)) { NasRow = row.Id, Failed = true, Code = row.LastCode });
                    log.LogInformation("The NAS target is not asked again after {Code}", row.LastCode);
                    continue;
                }
                // the NAS sleeps: wake it with a lease first (the lease stays until the run has ended); a NAS that cannot be woken fails this target only
                try
                {
                    var opened = await nas.OpenAsync(row, ct);
                    run = new TargetRun(opened.Target) { NasRow = row.Id, Lease = opened.Lease };
                    try { await store.SetTargetFreeAsync(row.Id, await opened.Target.FreeBytesAsync(ct), CancellationToken.None); }   // for the page, which never wakes the NAS
                    catch (BackupTargetException) { }
                }
                catch (BackupTargetException e)
                {
                    run = new TargetRun(new UnavailableTarget(row.Name, e.Code)) { NasRow = row.Id, Failed = true, Code = e.Code };
                    log.LogWarning("The NAS target is not usable: {Code}", e.Code);
                }
                cx.Targets.Add(run);
                if (run.Failed) continue;
            }
            else
            {
                run = new TargetRun(MachineTargets.Open(row, await keys.TargetPasswordAsync(row, ct)));
                cx.Targets.Add(run);
            }
            try
            {
                if (!row.IsNas) await run.Target.OpenAsync(ct);
                // a set without a manifest is incomplete (an earlier run stopped): it goes before a new one starts
                foreach (var name in await run.Target.ListSetsAsync(ct))
                {
                    var files = await run.Target.SetAsync(name, false, ct);
                    if (await files.ReadAsync(BackupRules.ManifestFileName, ct) is null) await run.Target.DeleteSetAsync(name, ct);
                }
                run.Set = await run.Target.SetAsync(cx.Set, true, ct);
            }
            catch (BackupTargetException e) { run.Failed = true; run.Code = e.Code; log.LogWarning("A target is not usable: {Code}", e.Code); }
        }
        if (cx.Targets.All(t => t.Failed)) throw new StepFailed("dumps", cx.Targets.Count == 0 ? "no_target" : "target_failed");
    }

    /// <summary>Puts one file on every target that is still good; a target that fails is dropped from this set (its half is removed at the end), the set goes on while one is left.</summary>
    private async Task PutAsync(Ctx cx, string name, Func<Stream> open, CancellationToken ct)
    {
        foreach (var t in cx.Targets.Where(t => !t.Failed))
        {
            try
            {
                await using var stream = open();
                // a nas target stops writing when its lease has ended under the job
                using var guard = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Lease?.Lost ?? CancellationToken.None);
                try { await t.Set!.PutAsync(name, stream, guard.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && t.Lease is { LostCode: { } lost }) { throw NasDoor.Fail(lost); }
                if (name == BackupRules.ManifestFileName) t.HasManifest = true;
            }
            catch (BackupTargetException e)
            {
                t.Failed = true;
                t.Code = e.Code;
                log.LogWarning("A target could not take a file: {Code}", e.Code);
                try { await t.Target.DeleteSetAsync(cx.Set, CancellationToken.None); } catch (Exception d) when (d is BackupTargetException or IOException) { }
            }
        }
        if (cx.Targets.All(t => t.Failed)) throw new StepFailed(cx.Step, "write_failed");
    }

    // ---- one file: sha of the plain content, encrypt, put on every target, plain and encrypted removed at once

    private async Task AddFileAsync(Ctx cx, string kind, string? stack, string part, string? engine, string plainPath, bool mayBeEmpty, CancellationToken ct, bool changed = false)
    {
        var enc = plainPath + ".enc";
        try
        {
            long size; string sha;
            await using (var plain = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            {
                size = plain.Length;
                sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(plain, ct));
            }
            if (size == 0 && !mayBeEmpty) throw new StepFailed(cx.Step, "empty");
            await MakeRoomAsync(cx, 2 * size, cx.Step, ct);                                       // the encrypted file and its copy on the target must fit; older sets make way first
            await using (var plain = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var output = CreatePrivate(enc))
                await EncryptedStream.EncryptAsync(plain, output, cx.Key, ct);
            TryDelete(plainPath);
            var name = BackupRules.FileName(++cx.Number, kind, stack, part);
            await PutAsync(cx, name, () => new FileStream(enc, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true), ct);
            cx.Bytes += new FileInfo(enc).Length;
            cx.Files.Add(new ManifestFile(name, kind, stack, part, size, sha, engine, changed));
        }
        finally { TryDelete(plainPath); TryDelete(enc); }
    }

    private async Task WriteFileAsync(Ctx cx, string kind, string? stack, string part, string? engine, byte[] content, CancellationToken ct)
    {
        var path = Path.Combine(cx.Temp, "w" + (cx.Number + 1).ToString("D3") + ".plain");
        await using (var f = CreatePrivate(path)) await f.WriteAsync(content, ct);
        await AddFileAsync(cx, kind, stack, part, engine, path, false, ct);
    }

    // ---- the dumps and the volumes

    private async Task DumpToAsync(Ctx cx, string container, IReadOnlyList<string> command, string kind, string? stack, string part, string? engine, CancellationToken ct)
    {
        var path = Path.Combine(cx.Temp, "d" + (cx.Number + 1).ToString("D3") + ".plain");
        var run = await compose.ExecToFileAsync(container, command, path, ComposeCli.ExecLimit, ct, PointDesk.ExecUser(engine));
        if (!run.Ok) { TryDelete(path); log.LogWarning("A dump of the machine backup failed ({Stack}, {Part}): {Reason}", stack, part, PointDesk.Reason(run)); throw new StepFailed(cx.Step, "dump_failed"); }
        await AddFileAsync(cx, kind, stack, part, engine, path, false, ct);
    }

    /// <summary>The container of the shared database server: the one rule of <see cref="PointDesk.SharedContainer"/> (name, service or network alias of the connection's host; never a stack name).</summary>
    public static string? SharedContainer(IEnumerable<ContainerFacts> all, string? host) => PointDesk.SharedContainer(all, host);

    private sealed record Project(string Name, IReadOnlyList<ContainerFacts> Containers, PointPlan Plan, IReadOnlyList<string> Volumes);

    [System.Text.RegularExpressions.GeneratedRegex("^[0-9a-f]{64}$")] private static partial System.Text.RegularExpressions.Regex AnonymousVolume();

    /// <summary>Images of databases this app cannot dump (no engine of its own): their volumes are archived as they are and the container is named as not dumped.</summary>
    private static readonly HashSet<string> OtherEngines = new(StringComparer.Ordinal)
    {
        "mongo", "mongodb", "redis", "valkey", "keydb", "dragonfly", "cassandra", "couchdb", "influxdb", "clickhouse", "clickhouse-server", "neo4j", "rethinkdb", "timescaledb", "percona", "mssql",
    };

    private static bool IsDataPath(string target) => target.StartsWith("/var/lib/postgresql", StringComparison.Ordinal) || target.StartsWith("/var/lib/mysql", StringComparison.Ordinal);

    private async Task DumpsAndVolumesAsync(Ctx cx, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) throw new StepFailed("dumps", "docker");
        var storage = await docker.StorageAsync(ct);
        if (!storage.Ok) throw new StepFailed("dumps", "docker");
        var sharedContainer = SharedContainer(all.Value!, shared.Server()?.Host);
        var projects = new List<Project>();
        var claimed = new HashSet<string>(StringComparer.Ordinal);                // volumes a project holds, and the data volumes of databases (their dump is their backup)
        foreach (var group in all.Value!.Where(c => c.Stack is not null).GroupBy(c => c.Stack!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var plan = await points.PlanAsync(group.Key, null, [.. group], ct);
            var dataVolumes = plan.Databases.Select(d => d.DataVolume).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var volumes = plan.Volumes.Concat(storage.Value!.Volumes.Where(v => v.Stack == group.Key).Select(v => v.Name)).Where(v => !dataVolumes.Contains(v)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            claimed.UnionWith(dataVolumes);
            claimed.UnionWith(volumes);
            projects.Add(new Project(group.Key, [.. group], plan, volumes));
        }
        // the volumes of kept stacks that have no container now (a stopped project is not listed above only when it was never made): the label of the volume says whose it is
        var known = projects.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var stack in await store.StackNamesAsync(ct))
            if (!known.Contains(stack))
            {
                var volumes = storage.Value!.Volumes.Where(v => v.Stack == stack).Select(v => v.Name).Order(StringComparer.Ordinal).ToList();
                claimed.UnionWith(volumes);
                known.Add(stack);
                projects.Add(new Project(stack, [], new PointPlan([], null, null, [], 0), volumes));
            }

        // what has no Compose project: a plain database container (dumped the same way), the named volumes nobody owns (archived), and what cannot be backed up (named in the set)
        var hidden = await docker.HiddenContainersAsync(ct);                       // the app does not show a container made by hand; the backup still looks at it
        if (!hidden.Ok) throw new StepFailed("dumps", "docker");
        var everything = all.Value!.Concat(hidden.Value!).DistinctBy(c => c.FullId).ToList();
        var plain = everything.Where(c => c.Stack is null && c.Running).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var looseDbs = new List<OwnDb>();
        foreach (var c in everything.Where(c => c.Running).OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var facts = await docker.RunningFactsAsync(c.FullId, ct);
            var isPlain = c.Stack is null;
            string? dataVolume = null;
            if (facts.Ok)
            {
                foreach (var m in facts.Value!.Mounts)
                {
                    if (m.Kind == "bind" && !(m.Source ?? "").EndsWith(".sock", StringComparison.Ordinal)) cx.Skipped.Add(new SkippedItem(c.Name + ":" + m.Target, "bind_mount"));
                    if (isPlain && PointDesk.EngineOf(c.Image) is not null && m.Kind == "volume" && m.Source is not null && IsDataPath(m.Target)) dataVolume ??= m.Source;
                }
            }
            if (isPlain && PointDesk.EngineOf(c.Image) is { } engine && c.Name != sharedContainer)
            {
                looseDbs.Add(new OwnDb(c.Name, c.Name, engine, dataVolume));
                if (dataVolume is not null) claimed.Add(dataVolume);
            }
            else if (PointDesk.EngineOf(c.Image) is null && OtherEngines.Contains(PointDesk.Repository(c.Image))) cx.Skipped.Add(new SkippedItem(c.Name, "no_dump_engine"));
        }
        var looseVolumes = plain.SelectMany(c => c.VolumeNames ?? []).Concat(storage.Value!.Volumes.Where(v => v.Stack is null).Select(v => v.Name))
            .Where(v => !claimed.Contains(v) && !AnonymousVolume().IsMatch(v)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        claimed.UnionWith(looseVolumes);
        if (looseDbs.Count > 0 || looseVolumes.Count > 0) projects.Add(new Project(BackupRules.LooseStack, plain, new PointPlan(looseDbs, null, null, looseVolumes, 0), looseVolumes));
        // a volume that carries a project label of a project that is not known at all (its stack was removed): kept under that name, nothing is dropped silently
        foreach (var group in storage.Value!.Volumes.Where(v => v.Stack is not null && !claimed.Contains(v.Name) && !AnonymousVolume().IsMatch(v.Name)).GroupBy(v => v.Stack!))
        {
            var volumes = group.Select(v => v.Name).Order(StringComparer.Ordinal).ToList();
            claimed.UnionWith(volumes);
            projects.Add(new Project(group.Key, [], new PointPlan([], null, null, [], 0), volumes));
        }
        // a stack with no running container is not backed up (decision 188, addendum): its data does not change while it is stopped, and big stopped stacks (models that can be fetched again) would fill the disk; named, never silent
        var stopped = projects.Where(p => p.Name != BackupRules.LooseStack && !p.Containers.Any(c => c.Running) && p.Volumes.Count > 0).ToList();
        foreach (var p in stopped) foreach (var v in p.Volumes) cx.Skipped.Add(new SkippedItem(v, "stack_stopped"));
        projects = [.. projects.Select(p => stopped.Contains(p) ? p with { Volumes = [] } : p).OrderBy(p => p.Name, StringComparer.Ordinal)];

        // room first: the plain size of what is copied (dumps are smaller than their data), and the biggest piece twice for the plain and the encrypted file of one step
        var sizes = storage.Value!.Volumes.GroupBy(v => v.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Math.Max(0, g.First().Size), StringComparer.Ordinal);
        var pieces = projects.SelectMany(p => p.Volumes.Concat(p.Plan.Databases.Select(d => d.DataVolume).OfType<string>())).Distinct(StringComparer.Ordinal).Select(v => sizes.GetValueOrDefault(v)).ToList();
        cx.Estimate = EstimateBytes((await store.LastGoodAsync(ct))?.SizeBytes, pieces);
        await MakeRoomAsync(cx, cx.Estimate, "dumps", ct);

        var dumps = projects.Sum(p => p.Plan.Databases.Count(d => !(d.Container == sharedContainer))) + (sharedContainer is null ? 0 : 1);
        var done = 0;
        foreach (var p in projects)
            foreach (var d in p.Plan.Databases.Where(d => d.Container != sharedContainer))
            {
                await DumpToAsync(cx, d.Container, PointDesk.DumpCommand(d.Engine), BackupRules.DbOwn, p.Name, d.Service, d.Engine, ct);
                await runs.ProgressAsync(cx.Job, "dumps", ++done, dumps + 1, "databases", ct);
            }
        if (sharedContainer is not null) await DumpSharedServerAsync(cx, sharedContainer, ct);
        await runs.StepAsync(cx.Job, "dumps", "done", ct);

        cx.Step = "volumes";
        await runs.StepAsync(cx.Job, "volumes", "running", ct);
        var total = projects.Sum(p => p.Volumes.Count);
        done = 0;
        foreach (var p in projects)
            foreach (var volume in p.Volumes)
            {
                // tar's exit 1 ("a file changed as we read it") is a warning of that volume: the archive is kept and marked; any other failure fails the set
                await MakeRoomAsync(cx, 2 * sizes.GetValueOrDefault(volume), "volumes", ct);                          // the archive and its encrypted copy must fit; older sets make way first
                var made = await copies.BackupAsync(volume, Guid.NewGuid(), ct, TempFolder + "/" + Path.GetFileName(cx.Temp), tolerateChange: true);
                if (!made.Ok || made.Path is null) throw new StepFailed("volumes", "volume_failed");
                TryDelete(made.Path + ".sha256");
                if (made.Changed) { cx.Changed.Add(volume); log.LogWarning("A volume changed while it was read; its archive is kept and marked"); }
                await AddFileAsync(cx, BackupRules.Volume, p.Name, volume, null, made.Path, true, ct, made.Changed);
                await runs.ProgressAsync(cx.Job, "volumes", ++done, total, "volumes", ct);
            }
        await runs.StepAsync(cx.Job, "volumes", "done", ct);
    }

    /// <summary>The whole shared server, once for the set: the roles (<c>pg_dumpall --globals-only</c>) and each database as a custom-format dump. The names of the databases are asked of the server itself and passed as an argument, never in a line.</summary>
    private async Task DumpSharedServerAsync(Ctx cx, string container, CancellationToken ct)
    {
        var list = Path.Combine(cx.Temp, "databases.txt");
        var asked = await compose.ExecToFileAsync(container, ["sh", "-c", PointDesk.PgUser + "exec psql -X -U \"$U\" -d postgres -Atc \"select datname from pg_database where not datistemplate and datallowconn order by 1\""], list, TimeSpan.FromMinutes(2), ct, PointDesk.ExecUser("postgres"));
        if (!asked.Ok) { TryDelete(list); log.LogWarning("The shared server did not list its databases: {Reason}", PointDesk.Reason(asked)); throw new StepFailed("dumps", "dump_failed"); }
        var names = (await File.ReadAllLinesAsync(list, ct)).Select(l => l.Trim()).Where(l => l.Length is > 0 and <= 63).ToList();
        TryDelete(list);
        await DumpToAsync(cx, container, ["sh", "-c", PointDesk.PgUser + "exec pg_dumpall --globals-only -U \"$U\""], BackupRules.DbGlobals, "db", "globals", "postgres", ct);
        foreach (var name in names) await DumpToAsync(cx, container, PointDesk.SharedDumpCommand(name), BackupRules.DbShared, "db", name, "postgres", ct);
    }

    // ---- the end of the set

    private async Task FinishSetAsync(Ctx cx, CancellationToken ct)
    {
        if (await keys.WrappedFileAsync(ct) is { } wrapped)       // without a recovery key the set has none (the page says what that means)
            await PutAsync(cx, BackupRules.KeyFileName, () => new MemoryStream(wrapped), ct);
        var manifest = BackupRules.WriteManifest(new Manifest(cx.Set, cx.Now, AppVersion(), cx.Kind, cx.Files, cx.Skipped.Count == 0 ? null : cx.Skipped));
        var plain = Path.Combine(cx.Temp, "manifest.plain");
        await using (var f = CreatePrivate(plain)) await f.WriteAsync(manifest, ct);
        var enc = plain + ".enc";
        try
        {
            await using (var input = new FileStream(plain, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var output = CreatePrivate(enc))
                await EncryptedStream.EncryptAsync(input, output, cx.Key, ct);
            TryDelete(plain);
            await PutAsync(cx, BackupRules.ManifestFileName, () => new FileStream(enc, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true), ct);   // the last file: from here on the set is complete
        }
        finally { TryDelete(plain); TryDelete(enc); }
    }

    /// <summary>
    /// Before the first dump, and before each file that does not fit: when the estimate does not fit under <see cref="MaxPercent"/>, the oldest sets in a folder on this machine are removed first, but never the newest one
    /// (a fresh set that then fails must not leave nothing). When it still does not fit, the run is refused with <c>backup_space</c> and the owner gets a notice.
    /// </summary>
    private async Task MakeRoomAsync(Ctx cx, long estimate, string step, CancellationToken ct)
    {
        if (Fits(estimate)) return;
        foreach (var t in cx.Targets.Where(t => !t.Failed && t.Target is FolderMachineTarget))
        {
            var older = BackupRules.OldestFirst(await t.Target.ListSetsAsync(ct)).Where(s => s != cx.Set).ToList();
            foreach (var name in older.Take(Math.Max(0, older.Count - 1)))
            {
                if (Fits(estimate)) break;
                await t.Target.DeleteSetAsync(name, ct);
                log.LogInformation("An older set was removed to make room for the new one");
            }
        }
        if (!Fits(estimate)) throw new StepFailed(step, "backup_space");
    }

    /// <summary>Only after a good set, on every target that took it: the sets <see cref="BackupRetention"/> does not keep are removed. A stop or a fault here (of any kind) never makes the good set a bad one.</summary>
    private async Task RetentionAsync(Ctx cx, CancellationToken ct)
    {
        foreach (var t in cx.Targets.Where(t => !t.Failed))
        {
            try
            {
                var sets = (await t.Target.ListSetsAsync(ct)).Select(BackupRules.AsRetentionSet).ToList();
                var drop = BackupRetention.ToDelete(sets, time.GetUtcNow()).ToHashSet(StringComparer.Ordinal);
                if (t.Target is FolderMachineTarget)                    // a folder on this machine keeps at most KeepLocal sets, the newest
                    drop.UnionWith(BackupRules.OldestFirst(sets.Select(s => s.Name)).Reverse().Skip(KeepLocal));
                foreach (var name in drop) await t.Target.DeleteSetAsync(name, ct);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("The retention of a target could not be done (the set stays good): {Kind}", e.GetType().Name); }       // a stop or any fault: the set is good, only the old ones stay
        }
    }
}
