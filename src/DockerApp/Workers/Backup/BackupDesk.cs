using System.Reflection;
using System.Runtime.ExceptionServices;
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
/// the whole shared database server (every database and the roles) once, every named volume that holds more than a database's data as an archive (without the database's own folders when it shares the volume, decision 207), every stored stack with all its versions as one JSON file, and a manifest.
/// Every piece is a STREAM from its source (the output of the dump's <c>docker exec</c>, the output of a throw-away helper container that mounts the volume read only, or a small buffer in memory): it passes a wrapper that counts and hashes the plain bytes,
/// is encrypted with the base's <see cref="EncryptedStream"/> under the machine's backup key and goes through one bounded pipe per target straight to the targets (the NAS). No plain and no encrypted copy of a piece is ever written on this machine, and no folder on this machine
/// gets a set (<see cref="OpenTargetsAsync"/> leaves the folder rows out); a folder's older sets are removed after a good run only when the NAS holds them with their manifest (<see cref="LocalLeftoversAsync"/>).
/// The manifest is written last, so a set without it is incomplete and is removed at the next run. Retention (<see cref="BackupRetention"/>) runs on every target after a good set only. One run at a time. The steps are shown by the base's JobRuns.
/// </summary>
public sealed partial class BackupDesk(DockerAccess docker, ComposeCli compose, VolumeCopies copies, PointDesk points, SharedDb shared, ImportFiles imports, BackupKeys keys, NasTargets nas, BackupTestDesk tests, BackupStore store, BackupTemp temps, JobRuns runs, HubMessages messages, EventMessages texts,
    NpgsqlDataSource db, JobHistory history, MachineJobLock exclusive, TimeProvider time, IHostApplicationLifetime lifetime, IConfiguration configuration, ILogger<BackupDesk> log)
{
    public const string TempFolder = ".machine-tmp", JobKind = "machine-backup";

    public static readonly JobStepDef[] Steps = [new("dumps", 3), new("volumes", 6), new("stacks", 1), new("write", 1), new("retention", 1)];

    /// <summary>Makes the target of an own row (not the NAS); a test replaces it, as it does for <see cref="NasTargets.Make"/>, to have a second remote target without a server.</summary>
    public Func<TargetRow, string?, IMachineTarget> MakeTarget { get; set; } = MachineTargets.Open;

    /// <summary>The made-up disk of the demo (<c>DOCKER_DEMO_DISK</c>, dev/demo.sh only): the one folder that takes a set, see <see cref="BackupRules.FolderTakesSet"/>.</summary>
    public string? DemoDisk => configuration["DOCKER_DEMO_DISK"];

    /// <summary>How long a target may take no step with the bytes it was given (it is away from its stream, busy with a write, and no byte moved) before it is dropped as <c>target_stalled</c>. A test sets it short.</summary>
    public TimeSpan StallLimit { get; set; } = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan DeleteLimit = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _one = new(1, 1);
    private Task? _running;
    private volatile TaskCompletionSource _written = Done();

    private static TaskCompletionSource Done() { var t = new TaskCompletionSource(); t.SetResult(); return t; }

    /// <summary>The name of the set the last start makes.</summary>
    public string? LastSet { get; private set; }

    /// <summary>A run is going now.</summary>
    public bool Busy => _one.CurrentCount == 0;

    /// <summary>Ends when the run that was started last has its row and its job (or ended before it had them): from then on the page shows that run, not the one before it.</summary>
    public Task Written => _written.Task;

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

    private sealed class Ctx(string set, string kind, DateTimeOffset now, byte[] key, List<TargetRun> targets)
    {
        public string Set { get; } = set;
        public string Kind { get; } = kind;
        public DateTimeOffset Now { get; } = now;
        public byte[] Key { get; } = key;
        public List<TargetRun> Targets { get; } = targets;
        public List<ManifestFile> Files { get; } = [];
        public List<SkippedItem> Skipped { get; } = [];

        /// <summary>The stack of each entry of <see cref="Skipped"/> that names a volume, for the notice of a new gap.</summary>
        public Dictionary<SkippedItem, string> Gaps { get; } = [];

        /// <summary>Names a volume the set does not hold, once, with the stack it belongs to.</summary>
        public void LeaveOut(string item, string reason, string stack)
        {
            var entry = new SkippedItem(item, reason);
            if (Gaps.TryAdd(entry, stack)) Skipped.Add(entry);
        }
        public List<string> Changed { get; } = [];

        /// <summary>The database folders a volume's archive leaves out, by volume.</summary>
        public Dictionary<string, IReadOnlyList<string>> Without { get; } = new(StringComparer.Ordinal);

        /// <summary>The folders that can be made again, by volume (decision 210).</summary>
        public Dictionary<string, IReadOnlyList<string>> Again { get; } = new(StringComparer.Ordinal);

        /// <summary>The manifest is written on at least one target: the set is good, whatever comes after (a stop, a fault in the retention).</summary>
        public bool Complete => Targets.Any(t => t.HasManifest && !t.Failed);
        public long Bytes { get; set; }
        public int Number { get; set; }
        public long Job { get; set; }
        public string Step { get; set; } = "dumps";
    }

    // ---- starting

    /// <summary>Starts a run that goes on by itself (a person's button, a tool, the clock). False and <c>busy</c> when another run is going. <paramref name="kind"/> is <c>daily</c> or <c>manual</c>. <paramref name="thenTest"/>: after a good set the weekly test restore runs, while the run still holds the NAS and the job lock. <paramref name="confirmedBy"/> names the person whose click or approval this is: the NAS app then wakes the NAS by day too.</summary>
    public bool TryStart(string kind, Actor actor, out Task<RunOutcome> task, bool thenTest = false, string? confirmedBy = null)
    {
        if (!_one.Wait(0)) { task = Task.FromResult(new RunOutcome("busy")); return false; }
        // one lock for a backup and a restore (decision 203): a backup never starts while a restore runs; the check and the take are one call
        if (!exclusive.TryTake(MachineJobLock.Backup)) { _one.Release(); task = Task.FromResult(new RunOutcome(exclusive.Holder == MachineJobLock.Test ? "test_running" : "restore_running")); return false; }
        var now = time.GetUtcNow();
        LastSet = BackupRules.SetName(now, kind);
        var written = _written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        task = Task.Run(async () =>
        {
            try { return await RunHeldAsync(kind, actor, now, thenTest, confirmedBy, lifetime.ApplicationStopping); }
            finally { written.TrySetResult(); exclusive.Release(MachineJobLock.Backup); _one.Release(); }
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

    private async Task<RunOutcome> RunHeldAsync(string kind, Actor actor, DateTimeOffset now, bool thenTest, string? confirmedBy, CancellationToken ct)
    {
        var targets = new List<TargetRun>();
        try
        {
            var outcome = await RunCoreAsync(kind, actor, now, confirmedBy, targets, ct);
            if (thenTest && outcome.Ok) await TestInRunAsync(targets, ct);
            return outcome;
        }
        finally
        {
            // the NAS is held awake only for this run: every lease is deleted here, after the end of the run (which may still remove a half set), whatever happened (a fault, a stop, a cancel)
            foreach (var t in targets) if (t.Lease is { } lease) await lease.DisposeAsync();
        }
    }

    /// <summary>The weekly test restore of a daily run, under the lease the run still holds. Its own result is stored by the test; whatever goes wrong here never changes how the backup ended.</summary>
    private async Task TestInRunAsync(List<TargetRun> targets, CancellationToken ct)
    {
        try { await tests.RunInBackupAsync(targets.FirstOrDefault(t => t.Lease is not null)?.Lease, ct); }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("The test restore after the backup did not finish: {Kind}", e.GetType().Name); }
    }

    private async Task<RunOutcome> RunCoreAsync(string kind, Actor actor, DateTimeOffset now, string? confirmedBy, List<TargetRun> targets, CancellationToken ct)
    {
        var set = BackupRules.SetName(now, kind);
        var id = Ids.New();
        long job = 0;
        var line = await history.BeginAsync(actor, "backup.run", null, set);
        string step = "dumps", code = "ok";
        var retry = false;
        Ctx? cx = null;
        try
        {
            retry = actor == Scheduled && kind == BackupRules.KindDaily && await store.LastStartSinceAsync(kind, now - BackupRules.CatchUp, CancellationToken.None) is not null;   // the clock tries again only inside the catch-up window of one due moment
            job = await runs.StartAsync(JobKind, "Machine backup " + set, Steps, set, null, CancellationToken.None);
            await store.InsertRunAsync(id, set, kind, now, job, CancellationToken.None);
            _written.TrySetResult();
            var dir = copies.Dir ?? throw new StepFailed("dumps", "no_backup_dir");
            await store.EnsureDefaultTargetAsync(dir, ct);
            temps.Sweep();                                               // what a kill or a crash of an earlier version's run left (plain files) goes first; this run writes none
            var key = await keys.BackupKeyAsync(ct) ?? throw new StepFailed("dumps", "key");
            await runs.StepAsync(job, "dumps", "running", ct);
            cx = new Ctx(set, kind, now, key, targets) { Job = job };
            await OpenTargetsAsync(cx, retry, confirmedBy, ct);
            await DumpsAndVolumesAsync(cx, ct);
            step = cx.Step = "stacks";
            await runs.StepAsync(job, "stacks", "running", ct);
            await AddBytesAsync(cx, BackupRules.Stacks, null, "stacks", null, await store.ExportStacksAsync(ct), ct);
            await FoldersAsync(cx, ct);
            await runs.StepAsync(job, "stacks", "done", ct);
            step = cx.Step = "write";
            await runs.StepAsync(job, "write", "running", ct);
            await FinishSetAsync(cx, ct);                                // from here on cx.Complete: the set is good
            await runs.StepAsync(job, "write", "done", ct);
            step = cx.Step = "retention";
            await runs.StepAsync(job, "retention", "running", CancellationToken.None);
            await RetentionAsync(cx, ct);
            await LocalLeftoversAsync(cx, ct);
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
            if (cx is not null) CryptographicOperations.ZeroMemory(cx.Key);
        }
        var outcome = await EndAsync(id, set, kind, job, step, code, cx, targets);
        await history.EndAsync(line, outcome.Ok ? "ok" : "failed");
        return outcome;
    }

    private async Task<RunOutcome> EndAsync(Guid id, string set, string kind, long job, string step, string code, Ctx? cx, List<TargetRun> targets)
    {
        var ok = code == "ok";
        // no half set stays on any target: after a failed run every set without its manifest goes; after a good run the half set of a target that was dropped goes once more (the first try, when it was dropped, may not have worked); a set with its manifest is good there and stays
        foreach (var t in targets.Where(t => t.Set is not null && !t.HasManifest && (!ok || t.Failed))) await TryDeleteSetAsync(set, t);
        foreach (var t in targets)          // a target that stalled may hang on its close too: a minute at most, then the run ends without it
        {
            try { await t.Target.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromMinutes(1)); }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("A target could not be closed: {Kind}", e.GetType().Name); }
        }
        try
        {
            foreach (var t in targets.Where(t => t.NasRow is not null))        // what the page says of the NAS: the code this run ended it with, or nothing
                await store.SetTargetCodeAsync(t.NasRow!.Value, t.Failed ? t.Code ?? "failed" : null, CancellationToken.None);
            if (job != 0 && !ok) await runs.StepAsync(job, step, "failed", CancellationToken.None);
            var newGaps = ok && cx is not null ? await NewGapsAsync(cx) : [];          // before this run's row is good: compared with the last good set
            await store.EndRunAsync(id, time.GetUtcNow(), ok ? "ok" : "failed", ok ? null : step, ok ? null : code, cx?.Bytes ?? 0, cx?.Files.Count ?? 0, targets.Count(t => !t.Failed), targets.Count(t => t.Failed), cx?.Skipped ?? [], cx?.Changed ?? [], CancellationToken.None, ok && cx is not null ? RestoreRules.ContentsOf(cx.Files) : null);
            if (job != 0) await runs.EndAsync(job, ok ? "ok" : "mb_" + code, CancellationToken.None);          // after the row: a page that follows the job reads itself again at this end, and must then find how the run ended
            if (!ok && code != "cancelled")
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                await messages.QueueAsync(tx, texts.BackupFailed(set), CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
            else if (ok && targets.Any(t => t.Failed))              // the set is good, but a target did not take it: ONE notice that names it (a failed run has its own notice)
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                await messages.QueueAsync(tx, texts.BackupTargetFailed(targets.Where(t => t.Failed).Select(t => (t.Target.Name, t.Code ?? "failed"))), CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
            if (newGaps.Count > 0)
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                await messages.QueueAsync(tx, texts.BackupGap(newGaps), CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogError(e, "The end of a machine backup could not be written"); }
        return new RunOutcome(code, set, job == 0 ? null : job, ok ? null : step);
    }

    /// <summary>
    /// The gaps of this set in a kept or core stack that are new (decision 207): not in the last good set and not told before. Every gap of the set counts as told from here on; a told one is forgotten when its volume is in a set again, so it is told anew when
    /// it breaks again (a night in which its stack stood still changes nothing).
    /// </summary>
    private async Task<IReadOnlyList<(string Stack, string Item)>> NewGapsAsync(Ctx cx)
    {
        var mine = await store.StackNamesAsync(CancellationToken.None);
        var before = (await store.LastGoodAsync(CancellationToken.None))?.Skipped ?? [];
        var told = await store.ToldGapsAsync(CancellationToken.None);
        var held = cx.Files.Where(f => f.Kind == BackupRules.Volume).Select(f => f.Part).ToHashSet(StringComparer.Ordinal);
        foreach (var t in told.Where(t => (t.Stack.Length == 0 || held.Contains(t.Item.Split('/')[0])) && !cx.Gaps.ContainsKey(new SkippedItem(t.Item, t.Reason))))
            await store.ForgetGapAsync(t.Stack, t.Item, t.Reason, CancellationToken.None);
        var now = cx.Gaps.Where(g => VolumeRules.IsGap(g.Key.Reason) && (g.Value.Length == 0 || mine.Contains(g.Value) || Core.Names.Contains(g.Value))).Select(g => (Stack: g.Value, g.Key.Item, g.Key.Reason)).ToList();
        var fresh = now.Where(g => !told.Contains(g) && !before.Contains(new SkippedItem(g.Item, g.Reason))).Select(g => (g.Stack, g.Item)).Order().ToList();
        foreach (var g in now) await store.TellGapAsync(g.Stack, g.Item, g.Reason, CancellationToken.None);
        return fresh;
    }

    // ---- targets

    /// <summary>Opens the remote targets of the run (the NAS, an own SFTP row). A folder on this machine takes no set (the owner's decision): its rows are left out here, so a run with only folders fails with <c>no_target</c>.</summary>
    private async Task OpenTargetsAsync(Ctx cx, bool retry, string? confirmedBy, CancellationToken ct)
    {
        foreach (var row in await store.TargetsAsync(true, ct))
        {
            TargetRun run;
            if (row.Kind == "folder" && !BackupRules.FolderTakesSet(row, DemoDisk)) { log.LogInformation("A folder on this machine takes no set and is left out of the run"); continue; }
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
                    var opened = await nas.OpenAsync(row, ct, confirmedBy, cx.Kind == BackupRules.KindDaily ? NasUse.Night : NasUse.Backup);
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
                run = new TargetRun(MakeTarget(row, await keys.TargetPasswordAsync(row, ct)));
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
            if (!run.Failed) await ApplyKeyAsync(row, run.Target, cx.Key, ct);
        }
        if (cx.Targets.All(t => t.Failed)) throw new StepFailed("dumps", cx.Targets.Count == 0 ? "no_target" : "target_failed");
    }

    /// <summary>The key file beside the sets, written or removed as the target's choice says (decision 210). A fault here never fails the target: the set itself does not need the file, and the next run tries again.</summary>
    private async Task ApplyKeyAsync(TargetRow row, IMachineTarget target, byte[] key, CancellationToken ct)
    {
        if (!row.KeyBesideSets && !row.KeyThere) return;
        try
        {
            var there = await KeyBeside.ApplyAsync(target, row.KeyBesideSets, key, ct);
            if (there != row.KeyThere) await store.SetKeyThereAsync(row.Id, there, CancellationToken.None);
        }
        catch (BackupTargetException e) { log.LogWarning("The key file beside the sets could not be brought up to date: {Code}", e.Code); }
    }

    /// <summary>A target that fails is dropped from this set (its half is removed at the end of the run); the set goes on while one is left.</summary>
    private void Drop(TargetRun t, string code)
    {
        t.Failed = true;
        t.Code = code;
        log.LogWarning("A target could not take a file: {Code}", code);
    }

    /// <summary>Removes the half set of a target, best effort and not longer than a minute (a target that stalled may not answer this either).</summary>
    private async Task TryDeleteSetAsync(string set, TargetRun t)
    {
        try
        {
            var delete = t.Target.DeleteSetAsync(set, CancellationToken.None);
            if (await Task.WhenAny(delete, Task.Delay(DeleteLimit)) == delete) await delete;
            else _ = delete.ContinueWith(d => _ = d.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
        catch (Exception d) when (d is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("The half set of a target could not be removed: {Kind}", d.GetType().Name); }
    }

    /// <summary>
    /// Puts one file on one target from <paramref name="open"/>: the target reads the stream to its end. A nas target stops writing when its lease has ended under the job. Any fault of the target drops it and removes its half set: a fixed code of its own
    /// (<see cref="BackupTargetException"/>), <c>target_stalled</c> when it was away from its stream for <see cref="StallLimit"/> without a byte moving, or <c>write_failed</c> for any other error. Only a stop of the run goes on. <paramref name="aborted"/> says the
    /// stream broke on the source's side, and then the target is not to blame.
    /// </summary>
    private async Task PutOneAsync(Ctx cx, TargetRun t, string name, Func<Stream> open, Func<bool>? aborted, CancellationToken ct)
    {
        string? code = null;
        try
        {
            await using var stream = new WatchedReadStream(open());
            using var guard = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Lease?.Lost ?? CancellationToken.None);
            using var finished = new CancellationTokenSource();
            var stalled = new TaskCompletionSource();
            var interval = TimeSpan.FromMilliseconds(Math.Clamp(StallLimit.TotalMilliseconds / 4, 10, 5000));
            _ = Task.Run(async () =>
            {
                try { while (true) { await Task.Delay(interval, finished.Token); if (stream.WorkIdle > StallLimit) { stalled.TrySetResult(); return; } } }
                catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
            }, CancellationToken.None);
            var put = t.Set!.PutAsync(name, stream, guard.Token);
            try
            {
                if (await Task.WhenAny(put, stalled.Task) != put)
                {
                    guard.Cancel();                                       // the target may not even look at this: its put is let go and its fault, if any, is not looked at
                    _ = put.ContinueWith(d => _ = d.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    throw new BackupTargetException("target_stalled", "The target took no step for too long.");
                }
                await put;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && t.Lease is { LostCode: { } lost }) { throw NasDoor.Fail(lost); }
            finally { finished.Cancel(); }
            if (name == BackupRules.ManifestFileName) t.HasManifest = true;
        }
        catch (Exception e) when (aborted?.Invoke() != true && e is not (OutOfMemoryException or StackOverflowException) && !(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            code = e is BackupTargetException b ? b.Code : "write_failed";
        }
        if (code is null) return;
        Drop(t, code);
        await TryDeleteSetAsync(cx.Set, t);
    }

    /// <summary>Puts a small file that is in memory (the wrapped key, the encrypted manifest) on every target that is still good, one after the other.</summary>
    private async Task PutBytesAsync(Ctx cx, string name, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        foreach (var t in cx.Targets.Where(t => !t.Failed).ToList())
            await PutOneAsync(cx, t, name, () => new MemoryStream(content.ToArray(), false), null, ct);
        if (cx.Targets.All(t => t.Failed)) throw new StepFailed(cx.Step, "write_failed");
    }

    // ---- one piece: plain stream (counted and hashed), encrypt, one pipe per target, straight to the targets

    /// <summary>What a piece was: the bytes and the SHA-256 of its PLAIN content, and the bytes of the encrypted file.</summary>
    private sealed record Piece(long Size, string Sha, long Encrypted);

    /// <summary>
    /// Streams <paramref name="source"/> to every target that is still good as the encrypted file <paramref name="name"/>: the plain bytes pass <see cref="HashingReadStream"/> (size and fingerprint), <see cref="EncryptedStream"/> writes into a <see cref="FanOutStream"/>
    /// over one bounded pipe per target, and each target's put reads its pipe. Nothing is written to a disk here. A target that fails (also in the middle of the file) is dropped, the others go on; when none is left the run fails with <c>write_failed</c>.
    /// A fault of the source ends every put and goes on as it is; the sets are removed at the end of the run.
    /// </summary>
    private async Task<Piece> StreamFileAsync(Ctx cx, string name, Stream source, CancellationToken ct)
    {
        var live = cx.Targets.Where(t => !t.Failed).ToList();
        if (live.Count == 0) throw new StepFailed(cx.Step, "write_failed");
        var sinks = live.Select(_ => new StreamSink()).ToList();
        for (var i = 0; i < live.Count; i++)
        {
            var (target, sink) = (live[i], sinks[i]);
            sink.Put = Task.Run(async () =>
            {
                try { await PutOneAsync(cx, target, name, () => sink.Pipe.Reader.AsStream(leaveOpen: true), () => sink.Aborted, ct); }
                catch when (sink.Aborted) { }                                  // the stream broke on the source's side: that fault is the one that goes on
                finally
                {
                    sink.Dead = true;
                    sink.Pipe.Writer.CancelPendingFlush();                       // a write that waits for this target's room is let go
                    try { await sink.Pipe.Reader.CompleteAsync(); } catch (InvalidOperationException) { }       // a put that was let go may still hold a read
                }
            }, CancellationToken.None);
        }
        var plain = new HashingReadStream(source);
        var fan = new FanOutStream(sinks);
        Exception? fault = null;
        try
        {
            await EncryptedStream.EncryptAsync(plain, fan, cx.Key, ct);
            foreach (var sink in sinks) await sink.Pipe.Writer.CompleteAsync();
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { fault = e; }
        if (fault is not null)
        {
            foreach (var sink in sinks) { sink.Aborted = true; await sink.Pipe.Writer.CompleteAsync(fault); }
        }
        Exception? putFault = null;
        try { await Task.WhenAll(sinks.Select(s => s.Put)); }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { putFault = e; }
        try
        {
            if (fault is NoTargetLeft || fault is null && cx.Targets.All(t => t.Failed)) throw new StepFailed(cx.Step, "write_failed");
            if (fault is not null) ExceptionDispatchInfo.Capture(fault).Throw();
            if (putFault is not null) ExceptionDispatchInfo.Capture(putFault).Throw();
            return new Piece(plain.Size, plain.Sha256(), fan.Written);
        }
        finally { plain.Dispose(); }
    }

    /// <summary>The piece is on the targets: it is named in the manifest. An empty piece that may not be empty fails (the targets hold it until the run ends and removes the set).</summary>
    private void Register(Ctx cx, string name, string kind, string? stack, string part, string? engine, Piece piece, bool mayBeEmpty, bool changed = false, IReadOnlyList<string>? without = null, IReadOnlyList<string>? again = null)
    {
        if (piece.Size == 0 && !mayBeEmpty) throw new StepFailed(cx.Step, "empty");
        cx.Bytes += piece.Encrypted;
        cx.Files.Add(new ManifestFile(name, kind, stack, part, piece.Size, piece.Sha, engine, changed, without, again));
    }

    /// <summary>A small piece that is in memory (the stacks file): the same way, from a memory stream.</summary>
    private async Task AddBytesAsync(Ctx cx, string kind, string? stack, string part, string? engine, byte[] content, CancellationToken ct)
    {
        var name = BackupRules.FileName(++cx.Number, kind, stack, part);
        Register(cx, name, kind, stack, part, engine, await StreamFileAsync(cx, name, new MemoryStream(content, false), ct), false);
    }

    // ---- the dumps and the volumes

    private async Task DumpToAsync(Ctx cx, string container, IReadOnlyList<string> command, string kind, string? stack, string part, string? engine, CancellationToken ct)
    {
        var name = BackupRules.FileName(++cx.Number, kind, stack, part);
        Piece? piece = null;
        var run = await compose.ExecToStreamAsync(container, command, async (stream, token) => piece = await StreamFileAsync(cx, name, stream, token), ComposeCli.ExecLimit, ct, PointDesk.ExecUser(engine));
        // the exit code is known only after the stream has ended: a dump that failed leaves its file on the targets until the end of the run removes the whole set
        if (!run.Ok || piece is null) { log.LogWarning("A dump of the machine backup failed ({Stack}, {Part}): {Reason}", stack, part, PointDesk.Reason(run)); throw new StepFailed(cx.Step, "dump_failed"); }
        Register(cx, name, kind, stack, part, engine, piece, false);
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

    private async Task DumpsAndVolumesAsync(Ctx cx, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) throw new StepFailed("dumps", "docker");
        var storage = await docker.StorageAsync(ct);
        if (!storage.Ok) throw new StepFailed("dumps", "docker");
        var sharedContainer = SharedContainer(all.Value!, shared.Server()?.Host);
        var hidden = await docker.HiddenContainersAsync(ct);                       // the app does not show a container made by hand; the backup still looks at it
        if (!hidden.Ok) throw new StepFailed("dumps", "docker");
        var everything = all.Value!.Concat(hidden.Value!).DistinctBy(c => c.FullId).ToList();
        var look = await points.LookAtVolumesAsync(everything, ct, volumeLabels: storage.Value!.Volumes.ToDictionary(v => v.Name, v => v.Skip));                // which part of a volume is a database's own (decision 207) or can be made again (210)
        var projects = new List<Project>();
        var claimed = new HashSet<string>(StringComparer.Ordinal);                // volumes a project holds, and the data volumes of databases
        foreach (var group in all.Value!.Where(c => c.Stack is not null).GroupBy(c => c.Stack!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var plan = await points.PlanAsync(group.Key, null, [.. group], ct, look);
            var volumes = group.SelectMany(c => c.VolumeNames ?? []).Concat(storage.Value!.Volumes.Where(v => v.Stack == group.Key).Select(v => v.Name)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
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
        var plain = everything.Where(c => c.Stack is null && c.Running).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var looseDbs = new List<OwnDb>();
        foreach (var c in everything.Where(c => c.Running).OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var facts = await docker.RunningFactsAsync(c.FullId, ct);
            var isPlain = c.Stack is null;
            if (facts.Ok)
                foreach (var m in facts.Value!.Mounts)
                    // a folder that is in the set as an import root's archive is not left out
                    if (m.Kind == "bind" && !(m.Source ?? "").EndsWith(".sock", StringComparison.Ordinal) && !ImportFiles.Covers(imports.Roots, m.Source)) cx.Skipped.Add(new SkippedItem(c.Name + ":" + m.Target, "bind_mount"));
            if (isPlain && PointDesk.EngineOf(c.Image) is { } engine && c.Name != sharedContainer)
                looseDbs.Add(new OwnDb(c.Name, c.Name, engine, look.DataOf(c.Name).FirstOrDefault()));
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
        // what each volume is (decision 207): a database's data alone is in its dump; what a database shares is archived without the database's folders, or named
        for (var i = 0; i < projects.Count; i++)
        {
            var p = projects[i];
            var archived = new List<string>();
            foreach (var volume in p.Volumes)
            {
                var use = look.Use(volume);
                if (use.Hold == VolumeHold.LeftOut) cx.LeaveOut(volume, use.Reason!, p.Name);
                if (use.Hold is not (VolumeHold.Whole or VolumeHold.Rest)) continue;
                if (use.Hold == VolumeHold.Rest) cx.Without[volume] = use.Without;
                if (use.Skip is { } again)
                {
                    cx.Again[volume] = again;
                    foreach (var folder in again) cx.LeaveOut(volume + "/" + folder, VolumeRules.MadeAgain, p.Name);
                }
                foreach (var inside in use.Inside ?? []) cx.LeaveOut(volume + "/" + inside, VolumeRules.InDatabaseFolder, p.Name);
                archived.Add(volume);
            }
            projects[i] = p with { Volumes = archived };
        }
        // a stack with no running container is not backed up (decision 188, addendum): its data does not change while it is stopped, and big stopped stacks (models that can be fetched again) would fill the disk; named, never silent
        var stopped = projects.Where(p => p.Name != BackupRules.LooseStack && !p.Containers.Any(c => c.Running) && p.Volumes.Count > 0).ToList();
        foreach (var p in stopped) foreach (var v in p.Volumes) cx.Skipped.Add(new SkippedItem(v, "stack_stopped"));
        projects = [.. projects.Select(p => stopped.Contains(p) ? p with { Volumes = [] } : p).OrderBy(p => p.Name, StringComparer.Ordinal)];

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
                // the archive is streamed from the helper container to the targets, never written here. tar's exit 1 ("a file changed as we read it") is a warning of that volume: the piece is kept and marked; any other failure fails the set
                var name = BackupRules.FileName(++cx.Number, BackupRules.Volume, p.Name, volume);
                Piece? piece = null;
                var without = cx.Without.GetValueOrDefault(volume);
                var again = cx.Again.GetValueOrDefault(volume);
                var made = await copies.StreamAsync(compose, volume, async (stream, token) => piece = await StreamFileAsync(cx, name, stream, token), ct, [.. (without ?? []).Concat(again ?? [])]);
                var changed = made.Code == "failed" && made.ExitCode == 1;
                if (!(made.Ok || changed) || piece is null) throw new StepFailed("volumes", "volume_failed");
                if (changed) { cx.Changed.Add(volume); log.LogWarning("A volume changed while it was read; its archive is kept and marked"); }
                Register(cx, name, BackupRules.Volume, p.Name, volume, null, piece, true, changed, without, again);
                await runs.ProgressAsync(cx.Job, "volumes", ++done, total, "volumes", ct);
            }
        CoverageNet(cx, everything, storage.Value!.Volumes, projects, sharedContainer, look);
        await runs.StepAsync(cx.Job, "volumes", "done", ct);
    }

    /// <summary>
    /// The net under the rules (decision 207): Docker's own list of volumes against what the set holds and names. Every volume of a stack (its Compose label, or a container of the stack mounts it) and every named volume nobody owns is in the set, is the data of a
    /// database that was dumped, or is named. One that is none of these is named <c>not_covered</c>, so a mistake of a rule shows itself instead of leaving data out in silence.
    /// </summary>
    private void CoverageNet(Ctx cx, IReadOnlyList<ContainerFacts> everything, IReadOnlyList<VolumeSummary> volumes, IReadOnlyList<Project> projects, string? sharedContainer, VolumeLook look)
    {
        var held = cx.Files.Where(f => f.Kind == BackupRules.Volume).Select(f => f.Part).ToHashSet(StringComparer.Ordinal);
        var dumped = projects.SelectMany(p => p.Plan.Databases).Select(d => d.Container).Append(sharedContainer).OfType<string>().SelectMany(look.DataOf).ToHashSet(StringComparer.Ordinal);
        var named = cx.Skipped.Select(s => s.Item).ToHashSet(StringComparer.Ordinal);
        foreach (var v in volumes)
        {
            var mounting = everything.FirstOrDefault(c => c.Stack is not null && c.VolumeNames?.Contains(v.Name) == true)?.Stack;
            var stack = mounting ?? (AnonymousVolume().IsMatch(v.Name) ? null : v.Stack ?? BackupRules.LooseStack);      // an anonymous volume nothing of a stack mounts is a left-over
            if (stack is null || held.Contains(v.Name) || named.Contains(v.Name) || look.Use(v.Name).Hold == VolumeHold.Database && dumped.Contains(v.Name)) continue;
            log.LogWarning("A volume is in no part of the set and is named as not covered");
            cx.LeaveOut(v.Name, VolumeRules.NotCovered, stack);
        }
    }

    /// <summary>The import roots the app is given (decision 210): the compose and environment files of stacks kept in folders of the machine, one archive each, encrypted like every other file.</summary>
    private async Task FoldersAsync(Ctx cx, CancellationToken ct)
    {
        foreach (var root in imports.Roots)
        {
            if (imports.Archive(root, ct) is not { } made) { cx.LeaveOut(root.Host, ImportFiles.Missing, ""); continue; }
            await AddBytesAsync(cx, BackupRules.Folders, null, root.Host, null, made.TarGz, ct);
            foreach (var left in made.Left) cx.LeaveOut(left.Item, left.Reason, "");
        }
    }

    /// <summary>The whole shared server, once for the set: the roles (<c>pg_dumpall --globals-only</c>) and each database as a custom-format dump. The names of the databases are asked of the server itself (read in memory) and passed as an argument, never in a line.</summary>
    private async Task DumpSharedServerAsync(Ctx cx, string container, CancellationToken ct)
    {
        var names = new List<string>();
        var asked = await compose.ExecToStreamAsync(container, ["sh", "-c", PointDesk.PgUser + "exec psql -X -U \"$U\" -d postgres -Atc \"select datname from pg_database where not datistemplate and datallowconn order by 1\""], async (stream, token) =>
        {
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(token) is { } line)
                if (line.Trim() is { Length: > 0 and <= 63 } name) names.Add(name);
        }, TimeSpan.FromMinutes(2), ct, PointDesk.ExecUser("postgres"));
        if (!asked.Ok) { log.LogWarning("The shared server did not list its databases: {Reason}", PointDesk.Reason(asked)); throw new StepFailed("dumps", "dump_failed"); }
        await DumpToAsync(cx, container, ["sh", "-c", PointDesk.PgUser + "exec pg_dumpall --globals-only -U \"$U\""], BackupRules.DbGlobals, "db", "globals", "postgres", ct);
        foreach (var name in names) await DumpToAsync(cx, container, PointDesk.SharedDumpCommand(name), BackupRules.DbShared, "db", name, "postgres", ct);
    }

    // ---- the end of the set

    private async Task FinishSetAsync(Ctx cx, CancellationToken ct)
    {
        if (await keys.WrappedFileAsync(ct) is { } wrapped)       // without a recovery key the set has none (the page says what that means)
            await PutBytesAsync(cx, BackupRules.KeyFileName, wrapped, ct);
        var manifest = BackupRules.WriteManifest(new Manifest(cx.Set, cx.Now, AppVersion(), cx.Kind, cx.Files, cx.Skipped.Count == 0 ? null : cx.Skipped));
        using var encrypted = new MemoryStream();                  // the manifest is small: encrypted in memory, never in a file
        await EncryptedStream.EncryptAsync(new MemoryStream(manifest, false), encrypted, cx.Key, ct);
        await PutBytesAsync(cx, BackupRules.ManifestFileName, encrypted.ToArray(), ct);   // the last file: from here on the set is complete
    }

    /// <summary>Only after a good set, on every target that took it: the sets <see cref="BackupRetention"/> does not keep are removed. A stop or a fault here (of any kind) never makes the good set a bad one.</summary>
    private async Task RetentionAsync(Ctx cx, CancellationToken ct)
    {
        foreach (var t in cx.Targets.Where(t => !t.Failed))
        {
            try
            {
                var sets = (await t.Target.ListSetsAsync(ct)).Select(BackupRules.AsRetentionSet).ToList();
                foreach (var name in BackupRetention.ToDelete(sets, time.GetUtcNow()).ToList()) await t.Target.DeleteSetAsync(name, ct);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("The retention of a target could not be done (the set stays good): {Kind}", e.GetType().Name); }       // a stop or any fault: the set is good, only the old ones stay
        }
    }

    /// <summary>The NAS holds the set with its manifest and every file of the local set (by name) with the same size: nothing of the local set is lost when it goes.</summary>
    private static async Task<bool> NasHoldsAsync(IMachineTarget nasTarget, IMachineTarget local, string name, CancellationToken ct)
    {
        var there = (await (await nasTarget.SetAsync(name, false, ct)).ListAsync(ct)).ToDictionary(f => f.Name, f => f.Bytes, StringComparer.Ordinal);
        if (!there.ContainsKey(BackupRules.ManifestFileName)) return false;
        return (await (await local.SetAsync(name, false, ct)).ListAsync(ct)).All(f => there.TryGetValue(f.Name, out var size) && size == f.Bytes);
    }

    /// <summary>
    /// After a good run: a set that an earlier version left in an enabled folder on this machine is removed, but only when the NAS target of THIS run holds a set of the same name with its manifest (<see cref="BackupRules.ManifestFileName"/>) and every file of the local set with the same size. A local set the NAS does not hold stays,
    /// and nothing is removed when the NAS did not take part in this run. Only the number is logged, never a name or a path. A fault here never makes the good set a bad one.
    /// </summary>
    private async Task LocalLeftoversAsync(Ctx cx, CancellationToken ct)
    {
        if (cx.Targets.FirstOrDefault(t => t.NasRow is not null && !t.Failed) is not { } holder) return;
        var removed = 0;
        try
        {
            var held = new HashSet<string>(await holder.Target.ListSetsAsync(ct), StringComparer.Ordinal);
            foreach (var row in (await store.TargetsAsync(true, ct)).Where(r => r.Kind == "folder" && !BackupRules.FolderTakesSet(r, DemoDisk)))
            {
                try
                {
                    await using var local = MachineTargets.Open(row);
                    foreach (var name in await local.ListSetsAsync(ct))
                    {
                        if (!held.Contains(name) || !await NasHoldsAsync(holder.Target, local, name, ct)) continue;
                        await local.DeleteSetAsync(name, ct);
                        removed++;
                    }
                }
                catch (BackupTargetException e) { log.LogWarning("A folder on this machine could not be cleaned of old sets: {Code}", e.Code); }
            }
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("The old sets of the folders on this machine could not be cleaned (the set stays good): {Kind}", e.GetType().Name); }
        if (removed > 0) log.LogInformation("{Count} old sets in folders on this machine were removed, the NAS holds them", removed);
    }
}
