using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Data;
using Base.Ui;
using Base.Web;
using Base.Web.Backup;
using DockerApp.Copies;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Events;
using DockerApp.History;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Backup;

/// <summary>What a start of a restore answers: the job to follow, the set, the scope (a stack's name or <c>all</c>), the stacks that are put back (in this order) and the stacks of the set that are not restored here (core, or not kept on this machine).</summary>
public sealed record RestoreStarted(long Job, string Set, string Scope, IReadOnlyList<string> Stacks, IReadOnlyList<string> NotHere);

/// <summary>
/// Puts one app, or every non-core app, back from a set of the machine backup on the RUNNING machine (decision 203). One job with five steps: (a) <c>open</c>: the set is opened (the NAS woken for a person's click), its manifest read and every file of the stack looked for;
/// (b) <c>point</c>: a point of the stack as it is now (<see cref="PointDesk.TakeAsync"/>, the way back); (c) <c>beside</c>: the stack's files are decrypted into a private temp folder (0600, removed whatever happens), each checked against the manifest's SHA-256, each dump restored in a
/// throw-away helper and each volume archive listed (the checks of the test restore, <see cref="BackupTestDesk.CheckAsync"/>), nothing of the live data touched (decision 330 part A: made beside, then swapped); (d) <c>swap</c>: the stack is stopped and its volumes and databases are put back
/// from those files (the pieces of <see cref="PointDesk.PutBackAsync"/>); (e) <c>start</c>: the stack is started and waited for until its containers are good. A failure in d or e puts the point of (b) back, starts the stack again and ends the job as failed: the old state is the way out.
/// A whole-machine restore does this for each stack one after another, each with a point of its own, and stops at the first failure. A core or protected stack, the docker app, a stack this machine does not keep and what had no Compose project are listed as not restored here.
/// The point lives as long as every point does (7 days by default): the done page's "back to the old state" puts it back (<see cref="StartWayBackAsync"/>). The machine's own backup key opens its sets; the recovery key is never asked here. One restore at a time, and never while a backup runs.
/// </summary>
public sealed partial class RestoreDesk(DockerAccess docker, ComposeCli compose, VolumeCopies copies, PointDesk points, PointStore pointStore, BackupTestDesk tests, MachineJobLock exclusive, BackupKeys keys, NasTargets nas, BackupStore store,
    BackupTemp temps, DeployDesk deploy, DriftDesk drift, JobRuns runs, JobHistory history, HubMessages messages, EventMessages texts, NpgsqlDataSource db, IHostApplicationLifetime lifetime, ILogger<RestoreDesk> log)
{
    public static readonly JobStepDef[] Steps = [new(RestoreRules.StepOpen, 1), new(RestoreRules.StepPoint, 3), new(RestoreRules.StepBeside, 4), new(RestoreRules.StepSwap, 4), new(RestoreRules.StepStart, 3)];
    public static readonly JobStepDef[] BackSteps = [new(RestoreRules.StepSwap, 4), new(RestoreRules.StepStart, 3)];

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9._-]{0,127}\z")] private static partial Regex PlainName();

    private readonly SemaphoreSlim _one = new(1, 1);
    private Task? _running;

    /// <summary>A restore (or a way back) is going now.</summary>
    public bool Busy => _one.CurrentCount == 0;

    /// <summary>The task of the job that was started last (the tests wait for it).</summary>
    public Task Idle => _running ?? Task.CompletedTask;

    /// <summary>A refusal or a failure with a fixed code (the job's outcome is <c>rs_&lt;code&gt;</c>, the page has a text for it).</summary>
    private sealed class Stop(string code) : Exception(code)
    {
        public string Code { get; } = code;
        public string? Stack { get; init; }

        /// <summary>The old state was put back (or nothing was changed): false means the stack may be stopped or half done.</summary>
        public bool Back { get; init; } = true;
    }

    /// <summary>A set that is open: its target (the NAS and its lease when it came from there), its files, its manifest and the machine's key.</summary>
    private sealed class OpenedSet(ReadTarget target, IBackupTarget files, Manifest manifest, byte[] key) : IAsyncDisposable
    {
        public IBackupTarget Files { get; } = files;
        public Manifest Manifest { get; } = manifest;
        public byte[] Key { get; } = key;

        public async ValueTask DisposeAsync()
        {
            CryptographicOperations.ZeroMemory(Key);
            await target.DisposeAsync();
        }
    }

    // ---- reads

    /// <summary>The apps of a set from what its run kept (nothing is opened, no NAS is woken); null when the run is not known or kept no list (a run made before decision 203).</summary>
    public async Task<IReadOnlyList<RestoreApp>?> AppsAsync(string set, CancellationToken ct)
    {
        if (BackupRules.ParseSet(set) is null || await store.RunOfSetAsync(set, ct) is not { State: "ok" } run || RestoreRules.ReadContents(run.Contents) is not { } contents) return null;
        return RestoreRules.Apps(contents, await store.KeptAsync(ct), name => deploy.IsCore(name));
    }

    /// <summary>For a set whose run kept no list: the apps of this machine that could be tried (kept, not core). Nothing is opened here; the restore opens the set and ends without a change when the app is not in it.</summary>
    public async Task<IReadOnlyList<string>> KeptChoicesAsync(CancellationToken ct)
    {
        var names = new List<string>();
        foreach (var name in (await store.KeptAsync(ct)).Keys.Order(StringComparer.Ordinal))
        {
            if (deploy.IsCore(name) || RestoreRules.Refusal(name, false, true) is not null) continue;
            var (row, current) = await deploy.CurrentAsync(name, ct);
            if (row is not null && current is not null && !deploy.IsCore(name, row.Kind)) names.Add(name);
        }
        return names;
    }

    /// <summary>The usable points of a restore job (one per stack it changed), oldest first: what "back to the old state" would put back.</summary>
    public async Task<IReadOnlyList<PointRow>> PointsOfAsync(long job, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var now = DateTimeOffset.UtcNow;
        return [.. (await pointStore.OfJobPrefixAsync(tx, RestoreRules.PointPrefix(job), ct)).Where(p => p.Usable(now))];
    }

    // ---- start

    /// <summary>
    /// Starts the restore of one stack (<paramref name="scope"/> is its name) or of every restorable stack of the set (<c>all</c>) and answers at once with the job. What can be refused without opening the set is refused here (a core stack, a stack the machine does not keep or that does not run,
    /// a backup that runs, another restore); the rest ends the job as failed with its code. <paramref name="confirmedBy"/> names the person whose click this is (the NAS app wakes by day for that).
    /// </summary>
    public async Task<Result<RestoreStarted>> StartAsync(Actor actor, string set, string scope, string? confirmedBy, CancellationToken ct)
    {
        if (BackupRules.ParseSet(set) is null) return Error.Invalid("set", "That is not the name of a set.");
        var all = scope == "all";
        if (!all)
        {
            if (!StackNames.IsValid(scope)) return Error.Invalid("stack", "That is not a stack name.");
            if (deploy.IsCore(scope) || RestoreRules.Refusal(scope, false, true) is not null) return Error.Conflict("core_stack", "This stack is not put back here: it is a core or protected stack.");
            var (row, current) = await deploy.CurrentAsync(scope, ct);
            if (row is null || current is null) return Error.Conflict("not_kept", "This machine keeps no such stack, so there is nothing to put the data back into.");
            if (deploy.IsCore(scope, row.Kind)) return Error.Conflict("core_stack", "This stack is not put back here: it is a core or protected stack.");
            var (rows, ok) = await deploy.LookAsync(scope, ct);
            if (!ok || !rows.Any(r => r.Running)) return Error.Conflict("not_running", "The stack does not run, so there is no state of today to keep as the way back.");
        }
        if (Take() is { } busy) return busy;
        try
        {
            var job = await runs.StartAsync(RestoreRules.JobKind, "Restore " + scope + " from " + set, Steps, set + " " + scope, null, CancellationToken.None);
            var task = Task.Run(async () =>
            {
                try { await RunAsync(job, actor, set, scope, confirmedBy, lifetime.ApplicationStopping); }
                finally { Give(); }
            }, CancellationToken.None);
            _running = task;
            return new RestoreStarted(job, set, scope, all ? [] : [scope], []);
        }
        catch
        {
            Give();
            throw;
        }
    }

    /// <summary>Takes the one lock of a restore and of a backup (<see cref="MachineJobLock"/>): <c>restore_busy</c> while another restore runs, <c>backup_busy</c> while a backup or a test restore runs. The check and the take are one call.</summary>
    private Error? Take()
    {
        if (!_one.Wait(0, CancellationToken.None)) return Error.Conflict("restore_busy", "A restore is running already.");
        if (exclusive.TryTake(MachineJobLock.Restore)) return null;
        _one.Release();
        return Error.Conflict("backup_busy", "A backup or a test restore is running.");
    }

    private void Give()
    {
        exclusive.Release(MachineJobLock.Restore);
        _one.Release();
    }

    /// <summary>Starts the way back of a finished restore: every stack the job changed is stopped, its point put back and the stack started again, newest stack first.</summary>
    public async Task<Result<RestoreStarted>> StartWayBackAsync(Actor actor, long restoreJob, CancellationToken ct)
    {
        if (await runs.FindAsync(restoreJob, ct) is not { Kind: RestoreRules.JobKind } found || found.State == "running") return Error.NotFound();
        var usable = await PointsOfAsync(restoreJob, ct);
        if (usable.Count == 0) return Error.Conflict("no_old_state", "The old state is not kept any more.");
        if (Take() is { } busy) return busy;
        try
        {
            var job = await runs.StartAsync(RestoreRules.JobKind, "Back to the old state of restore " + restoreJob.ToString(CultureInfo.InvariantCulture), BackSteps, "back " + restoreJob.ToString(CultureInfo.InvariantCulture), null, CancellationToken.None);
            var stacks = usable.Select(p => p.Stack).Reverse().ToList();
            _running = Task.Run(async () =>
            {
                try { await BackAsync(job, actor, restoreJob, usable, lifetime.ApplicationStopping); }
                finally { Give(); }
            }, CancellationToken.None);
            return new RestoreStarted(job, "", "back", stacks, []);
        }
        catch
        {
            Give();
            throw;
        }
    }

    /// <summary>
    /// For the start of the app, BEFORE the runs left <c>running</c> are ended as interrupted (decision 203): a restore or a way back that was killed may have left its stack stopped (its point exists), so the same hub notice as <c>rs_not_back</c> is queued for each stack it
    /// named (the one stack of the job, and every stack that has a point of it). Returns how many notices were queued.
    /// </summary>
    public async Task<int> NoticeInterruptedAsync(CancellationToken ct)
    {
        var queued = 0;
        var left = await db.QueryAsync("select id, coalesce(subject, '') from job_runs where kind = $1 and state = 'running' order by id", r => (Id: r.GetInt64(0), Subject: r.GetString(1)), ct, RestoreRules.JobKind);
        foreach (var (id, subject) in left)
        {
            var parts = subject.Split(' ');
            var of = parts[0] == "back" && parts.Length > 1 && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var restored) ? restored : id;
            var stacks = new HashSet<string>(StringComparer.Ordinal);
            if (parts[0] != "back" && parts.Length > 1 && parts[1] != "all" && StackNames.IsValid(parts[1])) stacks.Add(parts[1]);
            await using (var tx = await SqlTx.BeginAsync(db, ct))
                foreach (var p in await pointStore.OfJobPrefixAsync(tx, RestoreRules.PointPrefix(of), ct)) stacks.Add(p.Stack);
            foreach (var stack in stacks.Order(StringComparer.Ordinal)) { await QueueNotBackAsync(stack); queued++; }
        }
        return queued;
    }

    // ---- the restore job

    private async Task RunAsync(long job, Actor actor, string set, string scope, string? confirmedBy, CancellationToken ct)
    {
        var line = await history.BeginAsync(actor, "backup.restore", scope == "all" ? null : scope, set);
        var outcome = "ok";
        string? failedStack = null;
        OpenedSet? opened = null;
        try
        {
            temps.Sweep();                                                  // what a kill or a crash left (plain files) goes first
            await runs.StepAsync(job, RestoreRules.StepOpen, "running", ct);
            opened = await OpenSetAsync(set, confirmedBy, ct);
            var work = await ChooseAsync(opened.Manifest, scope, ct);
            foreach (var w in work) await CheckPresentAsync(opened, w.Files, ct);        // (a) every file of the stack is on the target, by a plain name
            foreach (var w in work) await TakeRunningHeldAsync(actor, w.Stack, ct);      // (decision 213) refused here, before any stack is stopped
            await runs.StepAsync(job, RestoreRules.StepOpen, "done", ct);
            for (var i = 0; i < work.Count; i++)
                await RestoreStackAsync(job, actor, opened, work[i], i + 1, work.Count, ct);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            var stop = e as Stop;
            var code = e switch
            {
                Stop s => s.Code,
                OperationCanceledException => "cancelled",
                BackupTargetException => "target_failed",
                BackupException => "corrupt",
                NpgsqlException => "failed",
                _ => "failed",
            };
            if (stop is null) log.LogWarning("A restore from {Set} failed: {Kind}", set, e.GetType().Name);
            failedStack = stop?.Stack;
            outcome = "rs_" + (stop is { Back: false } ? "not_back" : code);
            if (stop is { Back: false, Stack: { } stuck }) await QueueNotBackAsync(stuck);
            var current = (await runs.ReadViewAsync(job, CancellationToken.None))?.View.Current;
            if (current is not null) await runs.StepAsync(job, current.Key, "failed", CancellationToken.None);
        }
        finally
        {
            if (opened is not null) await opened.DisposeAsync();
        }
        await history.EndAsync(line, outcome == "ok" ? "ok" : "failed:" + outcome[3..] + (failedStack is null ? "" : " " + failedStack));
        await runs.EndAsync(job, outcome, CancellationToken.None);
    }

    private sealed record Work(string Stack, IReadOnlyList<ManifestFile> Files);

    /// <summary>The stacks to put back and their files, in order: the one named, or every restorable stack of the set (core, protected and not kept ones are left out and listed by the page and the tool). A stack with no file in the set is <c>not_in_set</c>.</summary>
    private async Task<List<Work>> ChooseAsync(Manifest manifest, string scope, CancellationToken ct)
    {
        var kept = await store.KeptAsync(ct);
        var contents = manifest.Files.Where(f => f.Kind != BackupRules.Stacks).Select(f => new ContentEntry(f.Kind, f.Stack, f.Part, f.Size, f.Engine)).ToList();
        var apps = RestoreRules.Apps(contents, kept, name => deploy.IsCore(name));
        var names = scope == "all" ? apps.Where(a => a.Can).Select(a => a.Stack).ToList() : [scope];
        if (names.Count == 0) throw new Stop("nothing");
        var work = new List<Work>();
        foreach (var name in names)
        {
            var files = RestoreRules.FilesOf(manifest, name, kept.GetValueOrDefault(name));
            if (files.Count == 0) throw new Stop("not_in_set") { Stack = name };
            work.Add(new Work(name, files));
        }
        return work;
    }

    /// <summary>(a) Every file the restore will read has a plain name and is on the target; a volume is named like the stack's own (its Compose project, or its name starts with the stack's), so a manifest can never point a restore at another app's volume.</summary>
    private async Task CheckPresentAsync(OpenedSet opened, IReadOnlyList<ManifestFile> files, CancellationToken ct)
    {
        foreach (var f in files)
        {
            if (!FolderTarget.IsSafeName(f.File) || f.File.Length < 5 || !PlainName().IsMatch(f.Part) || f.Stack is null) throw new Stop("name") { Stack = f.Stack };
            try
            {
                await using var stream = await opened.Files.OpenReadAsync(f.File, ct) ?? throw new Stop("missing") { Stack = f.Stack };
            }
            catch (BackupTargetException) { throw new Stop("target_failed") { Stack = f.Stack }; }
            if (f.Kind == BackupRules.Volume && !await VolumeBelongsAsync(f.Stack, f.Part, ct)) throw new Stop("volume_foreign") { Stack = f.Stack };
        }
    }

    /// <summary>A volume of the set belongs to the stack when Docker says the volume is the stack's (its Compose project), or when it does not exist now and its name starts with the stack's and an underscore (Compose's own naming).</summary>
    private async Task<bool> VolumeBelongsAsync(string stack, string volume, CancellationToken ct)
    {
        var facts = await docker.InspectVolumeAsync(volume, ct);
        if (facts.Ok) return facts.Value!.Stack == stack;
        return facts.Code == "not_found" && volume.StartsWith(stack + "_", StringComparison.Ordinal);
    }

    /// <summary>The newest place that holds the set with its manifest: the machine's own targets first, the NAS last (woken only when nothing else has the set).</summary>
    private async Task<OpenedSet> OpenSetAsync(string set, string? confirmedBy, CancellationToken ct)
    {
        var key = await keys.BackupKeyAsync(ct) ?? throw new Stop("key");
        var incomplete = false;
        string? last = null;
        try
        {
            foreach (var row in (await store.TargetsAsync(true, ct)).OrderBy(r => r.IsNas))
            {
                ReadTarget? open = null;
                var keep = false;
                try
                {
                    open = await nas.OpenReadAsync(row, ct, confirmedBy, use: NasUse.Restore);
                    var target = open.Target;
                    if (!(await target.ListSetsAsync(ct)).Contains(set, StringComparer.Ordinal)) continue;
                    var files = await target.SetAsync(set, false, ct);
                    if (await files.ReadAsync(BackupRules.ManifestFileName, ct) is not { } encrypted) { incomplete = true; continue; }
                    using var plain = new MemoryStream();
                    await EncryptedStream.DecryptAsync(new MemoryStream(encrypted), plain, key, ct);
                    var manifest = BackupRules.ReadManifest(plain.ToArray()) ?? throw new Stop("manifest");
                    if (manifest.Set != set) throw new Stop("manifest");
                    keep = true;
                    return new OpenedSet(open, files, manifest, key);
                }
                catch (BackupTargetException e) { last = e.Code; log.LogWarning("A target could not be used to open a set: {Code}", e.Code); }
                catch (BackupException) { throw new Stop("corrupt"); }
                finally
                {
                    if (!keep && open is not null) await open.DisposeAsync();
                }
            }
        }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
        CryptographicOperations.ZeroMemory(key);
        throw new Stop(incomplete ? "no_manifest" : last is not null ? "target_failed" : "no_set");
    }

    /// <summary>Marks a step of the job. For several stacks a step runs from the first to the last stack and shows how many are through (the bar never goes back).</summary>
    private async Task MarkAsync(long job, string step, string state, int number, int count, CancellationToken ct)
    {
        if (count <= 1 || state == "failed") { await runs.StepAsync(job, step, state, ct); return; }
        if (state == "running") { if (number == 1) await runs.StepAsync(job, step, "running", ct); return; }
        await runs.ProgressAsync(job, step, number, count, "apps", ct);
        if (number == count) await runs.StepAsync(job, step, "done", ct);
    }

    /// <summary>
    /// Takes what runs as the stored current version, as a roll-out does (decision 185; 213 here): the files a restore starts and stops a stack with are written from that version, and an older one would start an older program on newer data. A running state that
    /// cannot be read or taken over refuses (<c>running_unreadable</c>), before anything stops.
    /// </summary>
    private async Task TakeRunningAsync(Actor actor, string stack, CancellationToken ct)
    {
        if ((await drift.CheckAsync(actor, stack, ct)).Code == "unreadable") throw new Stop("running_unreadable") { Stack = stack };
    }

    /// <summary>The same under the stack's deploy lock.</summary>
    private async Task TakeRunningHeldAsync(Actor actor, string stack, CancellationToken ct)
    {
        if (deploy.Hold(stack) is not null) throw new Stop("deploy_busy") { Stack = stack };
        try { await TakeRunningAsync(actor, stack, ct); }
        finally { deploy.ReleaseHold(stack); }
    }

    private async Task RestoreStackAsync(long job, Actor actor, OpenedSet opened, Work w, int number, int count, CancellationToken ct)
    {
        var stack = w.Stack;
        if (deploy.Hold(stack) is not null) throw new Stop("deploy_busy") { Stack = stack };
        var tempName = "restore-" + job.ToString(CultureInfo.InvariantCulture) + "-" + number.ToString(CultureInfo.InvariantCulture);
        string? temp = null;
        PointRow? point = null;
        StackPaths? paths = null;
        var changed = false;                                                // from the stop on the live data may differ from the point
        try
        {
            using var lease = temps.Begin(tempName);                        // this folder is work in progress: the sweep leaves it alone
            await TakeRunningAsync(actor, stack, ct);                       // once more under this stack's lock: the others took their time
            var (row, current) = await deploy.CurrentAsync(stack, ct);
            if (row is null || current is null || deploy.IsCore(stack, row.Kind)) throw new Stop("not_kept") { Stack = stack };
            var (rows, looked) = await deploy.LookAsync(stack, ct);
            if (!looked) throw new Stop("docker") { Stack = stack };
            if (!rows.Any(r => r.Running)) throw new Stop("not_running") { Stack = stack };
            if (await deploy.CutsNetworkAsync(stack, current, rows, ct)) throw new Stop("network_lost") { Stack = stack };       // (decision 231)
            if (await deploy.MissingSideFileAsync(stack, current.Compose, current.Env, ct) is not null) throw new Stop("side_file_missing") { Stack = stack };      // (decision 246)
            if (w.Files.Where(f => f.Kind == BackupRules.DbOwn).Any(f => !rows.Any(r => r.Service == f.Part && r.Running))) throw new Stop("db_missing") { Stack = stack };

            // (b) the way back: the stack as it is now
            await MarkAsync(job, RestoreRules.StepPoint, "running", number, count, ct);
            var plan = await points.PlanAsync(stack, row.Database, rows, ct);
            // every file that replaces data must be covered by the point, or the way back could not give that data back: refused before the stop
            var existing = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in w.Files.Where(f => f.Kind == BackupRules.Volume))
                if ((await docker.VolumeExistsAsync(f.Part, ct)) is { Ok: true, Value: true }) existing.Add(f.Part);
            if (RestoreRules.Uncovered(w.Files, plan, existing).Count > 0) throw new Stop("point_incomplete") { Stack = stack };
            if (points.SpaceRefusal(plan) is not null || NoRoom(plan.Estimate + w.Files.Sum(f => f.Size))) throw new Stop("no_space") { Stack = stack };
            if (plan.Any)
            {
                var (taken, why) = await points.TakeAsync(RestoreRules.PointJob(job, stack), stack, current.Version, current.Version, plan, Note(stack), ct);
                point = taken ?? throw new Stop(why is "no_backup_dir" or "disk_full" ? "no_space" : "point_failed") { Stack = stack };
            }
            await MarkAsync(job, RestoreRules.StepPoint, "done", number, count, ct);

            // (c) beside the live data: decrypted into a private folder (0600), each file checked against the manifest, each dump restored in a throw-away helper, each archive listed
            await MarkAsync(job, RestoreRules.StepBeside, "running", number, count, ct);
            temp = Path.Combine(temps.Root ?? throw new Stop("no_backup_dir") { Stack = stack }, tempName);
            BackupRules.PrivateDirectory(temp);
            var plain = await DecryptAndCheckAsync(opened, w, temp, ct);
            await MarkAsync(job, RestoreRules.StepBeside, "done", number, count, ct);

            // (d) stop the stack and put the data back from those files
            await MarkAsync(job, RestoreRules.StepSwap, "running", number, count, ct);
            paths = deploy.WriteFiles(stack, current);
            changed = true;
            if (!(await compose.DownAsync(stack, paths.Compose, paths.Env, null, ct)).Ok) throw new Stop("swap_failed") { Stack = stack };
            await PutFilesAsync(stack, w, plain, paths, plan, ct);
            await MarkAsync(job, RestoreRules.StepSwap, "done", number, count, ct);

            // (e) start it and wait until it is good
            await MarkAsync(job, RestoreRules.StepStart, "running", number, count, ct);
            if (!(await compose.UpAsync(stack, paths.Compose, paths.Env, false, null, ct)).Ok) throw new Stop("start_failed") { Stack = stack };
            if (!await deploy.GoodWithinAsync(stack, ct)) throw new Stop("not_running") { Stack = stack };
            await MarkAsync(job, RestoreRules.StepStart, "done", number, count, ct);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            var why = e as Stop ?? new Stop(e switch { OperationCanceledException => "cancelled", BackupTargetException => "target_failed", _ => "failed" }) { Stack = stack };
            if (e is not Stop) log.LogWarning("The restore of {Stack} failed: {Kind}", stack, e.GetType().Name);
            if (!changed) throw why;                                        // the live data was not touched: nothing to put back
            var back = await TakeBackAsync(stack, point, paths!);
            throw new Stop(why.Code) { Stack = stack, Back = back };
        }
        finally
        {
            RemoveTemp(temp);
            deploy.ReleaseHold(stack);
        }
    }

    /// <summary>The notes of the pieces shared with the way back of an update carry the last line of a program's error output (it can quote rows of the decrypted set); here only the fixed words of a note are logged, never that line (<see cref="RestoreRules.SafeNote"/>).</summary>
    private Action<string> Note(string stack) => line => { if (line.Contains("\"failed\"", StringComparison.Ordinal)) log.LogWarning("The restore of {Stack}: {Note}", stack, RestoreRules.SafeNote(line)); };

    /// <summary>The room the point and the plain files need would take the disk past what a point may (the same limit as every point).</summary>
    private bool NoRoom(long bytes)
    {
        var space = copies.Space();
        return !space.Configured || space.Total <= 0 || 100.0 * (space.Total - space.Free + bytes) / space.Total > PointDesk.MaxPercent;
    }

    /// <summary>
    /// (c) Decrypts each file of the stack to <c>&lt;temp&gt;/h&lt;n&gt;/in/&lt;name&gt;.plain</c> and checks it the way the test restore does. Returns the plain files by the manifest's file name. Any fault is a fixed code
    /// (<c>corrupt</c>: the tag or the SHA-256 does not fit; <c>beside_failed</c>: a dump does not restore or an archive cannot be listed).
    /// </summary>
    private async Task<Dictionary<string, string>> DecryptAndCheckAsync(OpenedSet opened, Work w, string temp, CancellationToken ct)
    {
        var plains = new Dictionary<string, string>(StringComparer.Ordinal);
        var number = 0;
        foreach (var f in w.Files)
        {
            var work = Path.Combine(temp, "h" + (++number).ToString(CultureInfo.InvariantCulture));
            try
            {
                await using var stream = await opened.Files.OpenReadAsync(f.File, ct) ?? throw new Stop("missing") { Stack = w.Stack };
                var plain = await BackupTestDesk.DecryptCheckedAsync(f, stream, opened.Key, work, ct);
                await tests.CheckAsync(f, plain, work, true, [], ct);
                try { Directory.Delete(Path.Combine(work, "out"), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                plains[f.File] = plain;
            }
            catch (BackupTestDesk.Failure failure)
            {
                log.LogWarning("A file of the set did not pass the check beside the live data: {Detail}", failure.Message.Split(' ')[0]);
                throw new Stop(failure.Message.StartsWith("corrupt", StringComparison.Ordinal) || failure.Message.StartsWith("sha_mismatch", StringComparison.Ordinal) ? "corrupt" : "beside_failed") { Stack = w.Stack };
            }
            catch (BackupTargetException) { throw new Stop("target_failed") { Stack = w.Stack }; }
        }
        return plains;
    }

    /// <summary>(d) Volumes first, then the shared database, then each database of the stack's own: the same pieces the way back of an update uses (<see cref="PointDesk"/>).</summary>
    private async Task PutFilesAsync(string stack, Work w, IReadOnlyDictionary<string, string> plains, StackPaths paths, PointPlan plan, CancellationToken ct)
    {
        var note = Note(stack);
        foreach (var f in w.Files.Where(f => f.Kind == BackupRules.Volume))
        {
            var plain = plains[f.File];
            var live = await docker.InspectVolumeAsync(f.Part, ct);                       // the Compose labels the live volume has go back on the new one, so Compose takes it as its own
            var labels = new Dictionary<string, string>();
            if (live.Ok && live.Value!.Stack is { } project)
            {
                labels["com.docker.compose.project"] = project;
                if (live.Value.Key is { } key) labels["com.docker.compose.volume"] = key;
            }
            // a database's folders, as they are now and as they were when the set was made, are never removed and never written (decision 207)
            var keep = plan.Keep(f.Part).Union(f.Without ?? [], StringComparer.Ordinal).ToList();
            var (folder, file) = (Path.GetDirectoryName(plain)!, Path.GetFileName(plain));
            if (await points.PutVolumeAsync(f.Part, keep, token => copies.RestoreArchiveAsync(f.Part, labels, folder, file, f.Sha256, token), token => copies.MergeArchiveAsync(f.Part, keep, folder, file, f.Sha256, token), note, ct) != "ok") throw new Stop("swap_failed") { Stack = stack };
        }
        foreach (var f in w.Files.Where(f => f.Kind == BackupRules.DbShared))
            if (await points.PutSharedAsync(stack, f.Part, plains[f.File], note, ct) != "ok") throw new Stop("swap_failed") { Stack = stack };
        foreach (var f in w.Files.Where(f => f.Kind == BackupRules.DbOwn))
            if (await points.PutOwnAsync(stack, f.Part, f.Engine ?? "postgres", plains[f.File], paths, deploy.MayNameAsync, note, ct) != "ok") throw new Stop("swap_failed") { Stack = stack };
    }

    /// <summary>A failure after the stop: the stack is stopped, the point put back and the stack started again. True when the old state runs again; false leaves the stack stopped (the point is kept, the way back is the page's).</summary>
    private async Task<bool> TakeBackAsync(string stack, PointRow? point, StackPaths paths)
    {
        var ct = CancellationToken.None;
        try
        {
            var nowKept = await points.DatabaseFoldersAsync(ct);
            await compose.DownAsync(stack, paths.Compose, paths.Env, null, ct);
            if (point is null) return false;                    // nothing was kept, so nothing can be given back: never "back" to half-replaced data
            {
                var data = await points.GetAsync(point.Id, ct);
                if (data is null || await points.PutBackAsync(data, stack, paths, deploy.MayNameAsync, Note(stack), ct, nowKept) != "ok") return false;
            }
            return (await compose.UpAsync(stack, paths.Compose, paths.Env, false, null, ct)).Ok && await deploy.GoodWithinAsync(stack, ct);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            log.LogError("The old state of {Stack} could not be put back after a failed restore: {Kind}", stack, e.GetType().Name);
            return false;
        }
    }

    /// <summary>Removes the temp folder of a stack (plain files): whatever happened, and quietly when it cannot (the sweep of the next start does it again).</summary>
    private void RemoveTemp(string? temp)
    {
        if (temp is null) return;
        try { Directory.Delete(temp, true); }
        catch (DirectoryNotFoundException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("The folder of a restore could not be removed"); }
    }

    private async Task QueueNotBackAsync(string stack)
    {
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            await messages.QueueAsync(tx, texts.RestoreNotBack(stack), CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogError(e, "The notice of a restore that could not be taken back could not be queued"); }
    }

    // ---- the way back

    private async Task BackAsync(long job, Actor actor, long restoreJob, IReadOnlyList<PointRow> usable, CancellationToken ct)
    {
        var line = await history.BeginAsync(actor, "backup.restore_back", null, restoreJob.ToString(CultureInfo.InvariantCulture));
        var outcome = "ok";
        try
        {
            var done = 0;
            foreach (var p in usable) await TakeRunningHeldAsync(actor, p.Stack, ct);     // every stack first: refused before any of them is stopped
            foreach (var p in usable.Reverse())
            {
                done++;
                if (deploy.Hold(p.Stack) is not null) throw new Stop("deploy_busy") { Stack = p.Stack };
                try
                {
                    await TakeRunningAsync(actor, p.Stack, ct);
                    var (row, current) = await deploy.CurrentAsync(p.Stack, ct);
                    if (row is null || current is null || deploy.IsCore(p.Stack, row.Kind)) throw new Stop("not_kept") { Stack = p.Stack };
                    var data = await points.GetAsync(p.Id, ct);
                    if (data is null) throw new Stop("point_gone") { Stack = p.Stack };
                    var (rows, looked) = await deploy.LookAsync(p.Stack, ct);
                    if (looked && await deploy.CutsNetworkAsync(p.Stack, current, rows, ct)) throw new Stop("network_lost") { Stack = p.Stack };
                    if (await deploy.MissingSideFileAsync(p.Stack, current.Compose, current.Env, ct) is not null) throw new Stop("side_file_missing") { Stack = p.Stack };
                    await MarkAsync(job, RestoreRules.StepSwap, "running", done, usable.Count, ct);
                    var paths = deploy.WriteFiles(p.Stack, current);
                    var nowKept = await points.DatabaseFoldersAsync(ct);
                    if (!(await compose.DownAsync(p.Stack, paths.Compose, paths.Env, null, ct)).Ok) throw new Stop("swap_failed") { Stack = p.Stack, Back = false };
                    if (await points.PutBackAsync(data, p.Stack, paths, deploy.MayNameAsync, Note(p.Stack), ct, nowKept) != "ok") throw new Stop("swap_failed") { Stack = p.Stack, Back = false };
                    await MarkAsync(job, RestoreRules.StepSwap, "done", done, usable.Count, ct);
                    await MarkAsync(job, RestoreRules.StepStart, "running", done, usable.Count, ct);
                    if (!(await compose.UpAsync(p.Stack, paths.Compose, paths.Env, false, null, ct)).Ok || !await deploy.GoodWithinAsync(p.Stack, ct)) throw new Stop("start_failed") { Stack = p.Stack, Back = false };
                    await MarkAsync(job, RestoreRules.StepStart, "done", done, usable.Count, ct);
                }
                finally { deploy.ReleaseHold(p.Stack); }
            }
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            var stop = e as Stop;
            if (stop is null) log.LogWarning("The way back of a restore failed: {Kind}", e.GetType().Name);
            outcome = "rs_" + (stop?.Code ?? (e is OperationCanceledException ? "cancelled" : "failed"));
            if (stop is { Stack: { } stuck, Code: "swap_failed" or "start_failed" }) await QueueNotBackAsync(stuck);
            var current = (await runs.ReadViewAsync(job, CancellationToken.None))?.View.Current;
            if (current is not null) await runs.StepAsync(job, current.Key, "failed", CancellationToken.None);
        }
        await history.EndAsync(line, outcome == "ok" ? "ok" : "failed:" + outcome[3..]);
        await runs.EndAsync(job, outcome, CancellationToken.None);
    }
}
