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
public sealed class BackupDesk(DockerAccess docker, ComposeCli compose, VolumeCopies copies, PointDesk points, SharedDb shared, BackupKeys keys, BackupStore store, JobRuns runs, HubMessages messages, EventMessages texts,
    NpgsqlDataSource db, JobHistory history, TimeProvider time, IHostApplicationLifetime lifetime, ILogger<BackupDesk> log)
{
    public const string TempFolder = ".machine-tmp", JobKind = "machine-backup";

    public static readonly JobStepDef[] Steps = [new("dumps", 3), new("volumes", 6), new("stacks", 1), new("write", 1), new("retention", 1)];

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
        public long Bytes { get; set; }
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
        var set = BackupRules.SetName(now, kind);
        var id = Ids.New();
        long job = 0;
        var line = await history.BeginAsync(actor, "backup.run", null, set);
        string step = "dumps", code = "ok";
        Ctx? cx = null;
        var targets = new List<TargetRun>();
        string? temp = null;
        try
        {
            job = await runs.StartAsync(JobKind, "Machine backup " + set, Steps, set, null, CancellationToken.None);
            await store.InsertRunAsync(id, set, kind, now, job, CancellationToken.None);
            var dir = copies.Dir ?? throw new StepFailed("dumps", "no_backup_dir");
            await store.EnsureDefaultTargetAsync(dir, ct);
            temp = Path.Combine(dir, TempFolder, id.ToString("N"));
            BackupRules.PrivateDirectory(temp);
            var key = await keys.BackupKeyAsync(ct) ?? throw new StepFailed("dumps", "key");
            await runs.StepAsync(job, "dumps", "running", ct);
            cx = new Ctx(set, kind, now, temp, key, targets) { Job = job };
            await OpenTargetsAsync(cx, ct);
            await DumpsAndVolumesAsync(cx, ct);
            step = cx.Step = "stacks";
            await runs.StepAsync(job, "stacks", "running", ct);
            await WriteFileAsync(cx, BackupRules.Stacks, null, "stacks", null, await store.ExportStacksAsync(ct), ct);
            await runs.StepAsync(job, "stacks", "done", ct);
            step = cx.Step = "write";
            await runs.StepAsync(job, "write", "running", ct);
            await FinishSetAsync(cx, ct);
            await runs.StepAsync(job, "write", "done", ct);
            step = cx.Step = "retention";
            await runs.StepAsync(job, "retention", "running", ct);
            await RetentionAsync(cx, ct);
            await runs.StepAsync(job, "retention", "done", ct);
        }
        catch (Exception e) when (e is StepFailed or OperationCanceledException or IOException or UnauthorizedAccessException or BackupException or BackupTargetException or NpgsqlException or InvalidOperationException)
        {
            code = e switch { StepFailed f => f.Code, OperationCanceledException => "cancelled", BackupTargetException t => "target_" + t.Code, BackupException b => b.Code, _ => "failed" };
            if (e is StepFailed sf) step = sf.Step;
            else if (cx is not null) step = cx.Step;
            log.LogWarning("The machine backup {Set} failed at {Step} ({Code}): {Kind}", set, step, code, e.GetType().Name);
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
            foreach (var t in targets.Where(t => t.Set is not null))       // no half set stays on any target
            {
                try { await t.Target.DeleteSetAsync(set, CancellationToken.None); }
                catch (Exception e) when (e is BackupTargetException or IOException) { log.LogWarning("A set that failed could not be removed from a target"); }
            }
        foreach (var t in targets) await t.Target.DisposeAsync();
        try
        {
            if (job != 0 && !ok) await runs.StepAsync(job, step, "failed", CancellationToken.None);
            if (job != 0) await runs.EndAsync(job, ok ? "ok" : "mb_" + code, CancellationToken.None);
            await store.EndRunAsync(id, time.GetUtcNow(), ok ? "ok" : "failed", ok ? null : step, ok ? null : code, cx?.Bytes ?? 0, cx?.Files.Count ?? 0, targets.Count(t => !t.Failed), targets.Count(t => t.Failed), CancellationToken.None);
            if (!ok && code != "cancelled")
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                await messages.QueueAsync(tx, texts.BackupFailed(set), CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogError(e, "The end of a machine backup could not be written"); }
        return new RunOutcome(code, set, job == 0 ? null : job, ok ? null : step);
    }

    // ---- targets

    private async Task OpenTargetsAsync(Ctx cx, CancellationToken ct)
    {
        foreach (var row in await store.TargetsAsync(true, ct))
        {
            var run = new TargetRun(MachineTargets.Open(row));
            cx.Targets.Add(run);
            try
            {
                await run.Target.OpenAsync(ct);
                // a set without a manifest is incomplete (an earlier run stopped): it goes before a new one starts
                foreach (var name in await run.Target.ListSetsAsync(ct))
                {
                    var files = await run.Target.SetAsync(name, false, ct);
                    if (await files.ReadAsync(BackupRules.ManifestFileName, ct) is null) await run.Target.DeleteSetAsync(name, ct);
                }
                run.Set = await run.Target.SetAsync(cx.Set, true, ct);
            }
            catch (BackupTargetException e) { run.Failed = true; log.LogWarning("A target is not usable: {Code}", e.Code); }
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
                await t.Set!.PutAsync(name, stream, ct);
            }
            catch (BackupTargetException e)
            {
                t.Failed = true;
                log.LogWarning("A target could not take a file: {Code}", e.Code);
                try { await t.Target.DeleteSetAsync(cx.Set, CancellationToken.None); } catch (Exception d) when (d is BackupTargetException or IOException) { }
            }
        }
        if (cx.Targets.All(t => t.Failed)) throw new StepFailed(cx.Step, "write_failed");
    }

    // ---- one file: sha of the plain content, encrypt, put on every target, plain and encrypted removed at once

    private async Task AddFileAsync(Ctx cx, string kind, string? stack, string part, string? engine, string plainPath, bool mayBeEmpty, CancellationToken ct)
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
            await using (var plain = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var output = CreatePrivate(enc))
                await EncryptedStream.EncryptAsync(plain, output, cx.Key, ct);
            TryDelete(plainPath);
            var name = BackupRules.FileName(++cx.Number, kind, stack, part);
            await PutAsync(cx, name, () => new FileStream(enc, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true), ct);
            cx.Bytes += new FileInfo(enc).Length;
            cx.Files.Add(new ManifestFile(name, kind, stack, part, size, sha, engine));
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
        var run = await compose.ExecToFileAsync(container, command, path, ComposeCli.ExecLimit, ct);
        if (!run.Ok) { TryDelete(path); throw new StepFailed(cx.Step, "dump_failed"); }
        await AddFileAsync(cx, kind, stack, part, engine, path, false, ct);
    }

    /// <summary>
    /// The container of the shared database server: never found by a stack name (on the real machine it is the service <c>db</c> of another stack). The host of the shared connection is matched against the container's name and its Compose service; exactly one running
    /// postgres container must match, else null (then no server is dumped and nothing is guessed). The coordinator's <c>PointDesk.SharedContainer</c> also matches network aliases; the two are made one at the merge.
    /// </summary>
    public static string? SharedContainer(IEnumerable<ContainerFacts> all, string? host)
    {
        if (string.IsNullOrEmpty(host)) return null;
        var found = all.Where(c => c.Running && PointDesk.EngineOf(c.Image) == "postgres" && (string.Equals(c.Name, host, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Service, host, StringComparison.OrdinalIgnoreCase))).ToList();
        return found.Count == 1 ? found[0].Name : null;
    }

    private sealed record Project(string Name, IReadOnlyList<ContainerFacts> Containers, PointPlan Plan, IReadOnlyList<string> Volumes);

    private async Task DumpsAndVolumesAsync(Ctx cx, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) throw new StepFailed("dumps", "docker");
        var storage = await docker.StorageAsync(ct);
        if (!storage.Ok) throw new StepFailed("dumps", "docker");
        var sharedContainer = SharedContainer(all.Value!, shared.Server()?.Host);
        var projects = new List<Project>();
        foreach (var group in all.Value!.Where(c => c.Stack is not null).GroupBy(c => c.Stack!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var plan = await points.PlanAsync(group.Key, null, [.. group], ct);
            var dataVolumes = plan.Databases.Select(d => d.DataVolume).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var volumes = plan.Volumes.Concat(storage.Value!.Volumes.Where(v => v.Stack == group.Key).Select(v => v.Name)).Where(v => !dataVolumes.Contains(v)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            projects.Add(new Project(group.Key, [.. group], plan, volumes));
        }
        // the volumes of kept stacks that have no container now (a stopped project is not listed above only when it was never made): the label of the volume says whose it is
        var known = projects.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var stack in await store.StackNamesAsync(ct))
            if (!known.Contains(stack))
                projects.Add(new Project(stack, [], new PointPlan([], null, null, [], 0), [.. storage.Value!.Volumes.Where(v => v.Stack == stack).Select(v => v.Name).Order(StringComparer.Ordinal)]));
        projects = [.. projects.OrderBy(p => p.Name, StringComparer.Ordinal)];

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
                var made = await copies.BackupAsync(volume, Guid.NewGuid(), ct, TempFolder + "/" + Path.GetFileName(cx.Temp));
                if (!made.Ok || made.Path is null) throw new StepFailed("volumes", "volume_failed");
                TryDelete(made.Path + ".sha256");
                await AddFileAsync(cx, BackupRules.Volume, p.Name, volume, null, made.Path, true, ct);
                await runs.ProgressAsync(cx.Job, "volumes", ++done, total, "volumes", ct);
            }
        await runs.StepAsync(cx.Job, "volumes", "done", ct);
    }

    /// <summary>The whole shared server, once for the set: the roles (<c>pg_dumpall --globals-only</c>) and each database as a custom-format dump. The names of the databases are asked of the server itself and passed as an argument, never in a line.</summary>
    private async Task DumpSharedServerAsync(Ctx cx, string container, CancellationToken ct)
    {
        var list = Path.Combine(cx.Temp, "databases.txt");
        var asked = await compose.ExecToFileAsync(container, ["sh", "-c", "exec psql -U \"${POSTGRES_USER:-postgres}\" -d postgres -Atc \"select datname from pg_database where not datistemplate and datallowconn order by 1\""], list, TimeSpan.FromMinutes(2), ct);
        if (!asked.Ok) { TryDelete(list); throw new StepFailed("dumps", "dump_failed"); }
        var names = (await File.ReadAllLinesAsync(list, ct)).Select(l => l.Trim()).Where(l => l.Length is > 0 and <= 63).ToList();
        TryDelete(list);
        await DumpToAsync(cx, container, ["sh", "-c", "exec pg_dumpall --globals-only -U \"${POSTGRES_USER:-postgres}\""], BackupRules.DbGlobals, "db", "globals", "postgres", ct);
        foreach (var name in names) await DumpToAsync(cx, container, PointDesk.SharedDumpCommand(name), BackupRules.DbShared, "db", name, "postgres", ct);
    }

    // ---- the end of the set

    private async Task FinishSetAsync(Ctx cx, CancellationToken ct)
    {
        if (await keys.WrappedFileAsync(ct) is { } wrapped)       // without a recovery key the set has none (the page says what that means)
            await PutAsync(cx, BackupRules.KeyFileName, () => new MemoryStream(wrapped), ct);
        var manifest = BackupRules.WriteManifest(new Manifest(cx.Set, cx.Now, AppVersion(), cx.Kind, cx.Files));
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

    /// <summary>Only after a good set, on every target that took it: the sets <see cref="BackupRetention"/> does not keep are removed. A fault here never makes the good set a bad one.</summary>
    private async Task RetentionAsync(Ctx cx, CancellationToken ct)
    {
        foreach (var t in cx.Targets.Where(t => !t.Failed))
        {
            try
            {
                var sets = (await t.Target.ListSetsAsync(ct)).Select(BackupRules.AsRetentionSet).ToList();
                foreach (var name in BackupRetention.ToDelete(sets, time.GetUtcNow())) await t.Target.DeleteSetAsync(name, ct);
            }
            catch (Exception e) when (e is BackupTargetException or IOException) { log.LogWarning("The retention of a target could not be done: {Kind}", e.GetType().Name); }
        }
    }
}
