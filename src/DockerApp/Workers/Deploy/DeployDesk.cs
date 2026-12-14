using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Deploy;

/// <summary>
/// What the deploy tools do (decision 66; the deployer's work, moved into the app): keeps the rules of what a tool may touch, takes a stack's version from the tables, checks its Compose file (<see cref="ComposeCheck"/>), writes its files, runs <c>docker compose</c>
/// (<see cref="ComposeCli"/>) and, for a guarded update or a way back, watches the new version in a task of its own and puts the old one back by itself when it is not good (the deployer's guard mode). The history lines (<see cref="HistoryLog"/>) and the lines of the
/// security history say who, what and how it ended: a stack, a job, a version and image references, never an environment value, a compose file, a log line, a key or a token. Limits: one deploy at a time, a stack's guarded update once in 20 minutes
/// (60 after a way back), 10 deploys and 30 container calls an hour, 20 log reads and 6 stack lists a minute. The jobs of this process are kept in memory; a guard that is running when the app stops is not continued (the app cannot replace itself while
/// it runs: its own stack is the core program's, <c>self_update_by_core_program</c>).
/// </summary>
public sealed partial class DeployDesk(
    ComposeCli compose, StackFiles files, StackStore stacks, ExceptionStore exceptions, HistoryLog history, NpgsqlDataSource db, HealthFile healthFile, HealthProbe probe, GuardTiming timing,
    DockerAccess docker, ImportFiles import, ActionRunner actions, MachineSnapshot machine, AuditStore audit, IHostApplicationLifetime lifetime, TimeProvider time, ILogger<DeployDesk> log, SharedDbNetwork dbNetwork)
{
    public const string StartEvent = "deploy.start", AcceptedEvent = "deploy.accepted", OkEvent = "deploy.ok", FailedEvent = "deploy.failed", RolledBackEvent = "deploy.rolled_back", RollbackFailedEvent = "deploy.rollback_failed";
    public static readonly TimeSpan GuardedGap = TimeSpan.FromMinutes(20), AfterWayBack = TimeSpan.FromMinutes(60);
    public const int DeploysPerHour = 10, ContainerCallsPerHour = 30, LogReadsPerMinute = 20, ListsPerMinute = 6;

    [GeneratedRegex(@"^[0-9a-f]{32}\z")] private static partial Regex JobPattern();
    [GeneratedRegex(@"[^A-Za-z0-9._:/@+-]")] private static partial Regex Unsafe();

    private enum Mode { Plain, Guarded, Rollback }

    /// <summary>The state of a guard's job, written by its task and read by <see cref="Status"/>.</summary>
    private sealed class Job(string stack)
    {
        public string Stack { get; } = stack;
        public volatile string State = "running";
        private readonly List<string> _log = [];

        /// <summary>The guard's task adds, a request thread reads: both under the lock.</summary>
        public void Add(string line) { lock (_log) _log.Add(line); }

        public string[] Lines(int max) { lock (_log) return [.. _log.Take(max)]; }
    }

    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _nextGuarded = new();
    private readonly Limiter _limits = new(time);
    private volatile string? _guard;                      // the job of the guard that is watching now (one at a time)
    private string? _last;

    /// <summary>The names no tool may change: <c>DOCKER_PROTECTED</c> (comma separated; the root-owned stack file of the machine sets it; the same list as the access layer's). Names that are no plain name are left out.</summary>
    public IReadOnlySet<string> Protected => docker.Protected;

    private static Error ComposeFailure(ComposeResult r) =>
        r.Code == "unavailable" ? Error.Conflict("compose_unavailable", "Docker Compose cannot be run.") : Error.Conflict("tool_failed", "A step of the deploy failed.");

    private static string Safe(string? text, int max = 120) => Unsafe().Replace(text ?? "", "") is var s && s.Length > max ? s[..max] : s;

    private static string Detail(string stack, string? job, int? version, IReadOnlyList<ImageChange>? changes, string? result) =>
        stack + (job is null ? "" : " job " + job[..8]) + (version is null ? "" : " v" + version) + (changes is { Count: > 0 } ? ": " + string.Join(", ", changes.Select(c => c.Service + " " + c.Old + " -> " + c.New)) : "") + (result is null ? "" : " = " + result);

    private async Task<bool> NoteAsync(string person, string? address, string ev, string detail)
    {
        try { await audit.AddAsync(person, ev, address, detail, CancellationToken.None); return true; }
        catch (Exception e) { log.LogError(e, "A line of the security history for a deploy could not be written"); return false; }
    }

    /// <summary>One short transaction of this app's own (an execute step holds none of the framework's, SVC-01); what the step tells of is recorded whatever happens to the caller, so it never takes the caller's token.</summary>
    private async Task InTxAsync(Func<SqlTx, ValueTask> work)
    {
        await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
        await work(tx);
        await tx.CommitAsync(CancellationToken.None);
    }

    private IReadOnlyDictionary<string, DeployHealth> Health() => healthFile.Read();

    /// <summary>Whether the guard that watches now (one at a time) watches this stack: nothing may change its files or its containers meanwhile.</summary>
    private bool GuardWatches(string stack) => _guard is { } job && _jobs.TryGetValue(job, out var watching) && watching.Stack == stack;

    /// <summary>The refusal of a deploy while a guard watches: any guarded run waits for it, a plain one only when it is the same stack.</summary>
    private Error? GuardBusy(string stack, bool guarded) =>
        _guard is not null && (guarded || GuardWatches(stack)) ? Error.Conflict("deploy_busy", "A guard is watching a deploy.") : null;

    /// <summary>Whether a health row is set for the stack: then an edit rolls out under the guard.</summary>
    public bool HasHealthRow(string stack) => Health().ContainsKey(stack);

    /// <summary>
    /// What a tool or a click may not touch (before any read of the tables): a name that is no stack name; a protected or core stack unless the owner clicked (<paramref name="byClick"/>); the docker app itself, always (it cannot replace its own container
    /// while it runs: the core program does that); a protected or core stack by a plain update, which must be guarded. <paramref name="kind"/> is the kind in the table, once it is known.
    /// </summary>
    public Error? Refuse(string stack, bool byClick = false, bool guarded = true, string? kind = null)
    {
        if (!StackNames.IsValid(stack)) return Error.Invalid("invalid", "That is not a stack name.");
        var core = Protected.Contains(stack) || Core.Names.Contains(stack) || kind == "core";
        if (core && !byClick) return Error.Conflict("protected", "This stack is protected: no tool changes it.");
        if (stack == ComposeContext.SelfStack) return Error.Conflict("self_update_by_core_program", "The docker app cannot replace itself while it runs.");
        if (core && !guarded) return Error.Conflict("use_guarded", "A core stack is changed only with a guard.");
        return null;
    }

    // ---- reads

    /// <summary>What deploying <paramref name="target"/> would change: the image of each service as the file says, against what runs now. Changes nothing.</summary>
    public async Task<Result<StackPlan>> PlanAsync(StackRow row, StackVersion target, CancellationToken ct)
    {
        var rendered = await RenderAsync(row.Name, target, ct);
        if (rendered.Error is { } e) return e;
        var running = await RunningAsync(row.Name, ct);
        if (running.Error is { } docked) return docked;
        return new StackPlan(target.Version, Differences(rendered.Images!, running.Images!), row.CurrentVersion is not null);
    }

    // ---- updates

    /// <summary>The plain update: deploys a version of the stack (the one that runs, when none is named: "fetch the images again") and waits until the containers run. A stack with a health row takes the guarded update only (<c>use_guarded</c>).</summary>
    public async Task<Result<DeployStarted>> UpdateAsync(Actor actor, string? address, string stack, int? version, bool byClick, CancellationToken ct, bool confirmed = false) =>
        version is null && StackNames.IsValid(stack) && !await IsKeptAsync(stack, ct)
            ? await UpdateUnkeptAsync(actor, address, stack, byClick, confirmed, ct)                    // not kept: in place, or refused (decision 102)
            : await RunAsync(actor, address, stack, "update_stack", Mode.Plain, version, false, byClick, ct);

    /// <summary>
    /// Rolls out a version that an edit or a way back to an old version has just saved (slice 4, decision 72): a stack with a health row takes it under the guard (which puts the running version back when the new one is not good), any other plainly.
    /// An edit of ports or settings changes no image, so the guard does not ask for a changed, fixed image here (<c>edit</c>); a database stack still needs its dump when an image changes.
    /// </summary>
    private async Task<Result<DeployStarted>> RollOutAsync(Actor actor, string? address, string stack, int version, bool dumpTaken, bool byClick, CancellationToken ct) =>
        Health().ContainsKey(stack) ? await RunAsync(actor, address, stack, "save_stack_version", Mode.Guarded, version, dumpTaken, byClick, ct, edit: true)
                                    : await RunAsync(actor, address, stack, "save_stack_version", Mode.Plain, version, false, byClick, ct);

    public async Task<Result<DeployStarted>> GuardedAsync(Actor actor, string? address, string stack, int? version, bool dumpTaken, bool byClick, CancellationToken ct) =>
        await RunAsync(actor, address, stack, "update_stack_guarded", Mode.Guarded, version, dumpTaken, byClick, ct);

    /// <summary>Puts the version before the one that runs back, under a guard (the restore record of the deployer is the previous row of <c>stack_versions</c>).</summary>
    public async Task<Result<DeployStarted>> RollbackAsync(Actor actor, string? address, string stack, bool byClick, CancellationToken ct) =>
        await RunAsync(actor, address, stack, "rollback_stack", Mode.Rollback, null, false, byClick, ct);

    private sealed record Loaded(StackRow Stack, StackVersion Target, StackVersion? Current);

    private async Task<(Loaded? Loaded, Error? Error)> LoadAsync(string stack, Mode mode, int? version, bool byClick, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        if (await stacks.FindAsync(tx, stack, ct) is not { } row) return (null, Error.NotFound());
        if (Refuse(stack, byClick, mode != Mode.Plain, row.Kind) is { } refused) return (null, refused);
        var current = row.CurrentVersion is { } cv ? await stacks.VersionAsync(tx, row.Id, cv, ct) : null;
        if (mode != Mode.Plain && current is null) return (null, Error.Conflict("no_baseline", "This stack has no version that runs yet."));
        int? wanted = mode == Mode.Rollback ? await stacks.PreviousVersionAsync(tx, row.Id, current!.Version, ct) : version ?? row.CurrentVersion;
        if (wanted is null) return (null, mode == Mode.Rollback ? Error.Conflict("no_previous", "This stack has no earlier version.") : Error.Conflict("no_baseline", "This stack has no version that runs yet."));
        return await stacks.VersionAsync(tx, row.Id, wanted.Value, ct) is { } target ? (new Loaded(row, target, current), null) : (null, Error.NotFound());
    }

    /// <summary>The refusal of a file that breaks a rule: the rules by their codes, from the file's own words only after they are made safe.</summary>
    private static Error Unsafe(IEnumerable<Finding> refusals) =>
        Error.Conflict("unsafe_compose", "The compose file of this stack breaks a rule: " + string.Join(", ", refusals.Take(10).Select(f => Safe(f.Where, 63) + ":" + Safe(f.Rule, 40))) + ".");

    /// <summary>Looks at a Compose text without deploying it: the words of the file as written, then the file as Compose renders it, checked by <see cref="ComposeCheck"/> with the stack's exceptions. An error only when the file cannot be rendered at all; refusals are in the result.</summary>
    private async Task<(CheckResult? Check, IReadOnlyDictionary<string, string>? Images, Error? Error)> CheckFileAsync(string stack, string composeText, string env, CancellationToken ct)
    {
        var words = ComposeCheck.Source(composeText);
        using var scratch = files.Scratch(stack, composeText, env);
        var config = await compose.ConfigAsync(stack, scratch.Paths.Compose, ct);
        if (config.Code is "unavailable" or "timeout") return (null, null, ComposeFailure(config));
        if (!config.Ok) return (null, null, Error.Conflict("compose_unreadable", "Docker Compose cannot read the file."));
        IReadOnlyList<StackException> grants; IReadOnlyList<string> own; var netShared = false;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) { grants = await exceptions.GrantsAsync(tx, stack, ct); own = await stacks.OwnNetworksAsync(tx, stack, ct); netShared = await stacks.SharedDbAsync(tx, stack, ct); }
        try
        {
            var check = ComposeCheck.Run(config.Output, ComposeContext.For(stack, Protected, grants, own, netShared ? dbNetwork.Name : null));
            return (new CheckResult([.. words, .. check.Refusals], check.Warnings, check.Allowed), ComposeCheck.Images(config.Output), null);
        }
        catch (System.Text.Json.JsonException) { return (null, null, Error.Conflict("compose_unreadable", "Docker Compose cannot read the file.")); }
    }

    /// <summary>Looks at a version without deploying it. The images of the services come back.</summary>
    private async Task<(IReadOnlyDictionary<string, string>? Images, Error? Error)> RenderAsync(string stack, StackVersion v, CancellationToken ct)
    {
        if (ComposeCheck.Source(v.Compose) is { Count: > 0 } words) return (null, Unsafe(words));
        var (check, images, error) = await CheckFileAsync(stack, v.Compose, v.Env, ct);
        if (error is not null) return (null, error);
        return check!.Ok ? (images, null) : (null, Unsafe(check.Refusals));
    }

    private static IReadOnlyList<ImageChange> Differences(IReadOnlyDictionary<string, string> wanted, IReadOnlyDictionary<string, string> running) =>
        [.. wanted.OrderBy(w => w.Key, StringComparer.Ordinal).Where(w => running.GetValueOrDefault(w.Key) != w.Value).Select(w => new ImageChange(Safe(w.Key, 63), Safe(running.GetValueOrDefault(w.Key)), Safe(w.Value)))];

    /// <summary>The containers of a stack as Docker shows them now.</summary>
    private async Task<(IReadOnlyList<ContainerFacts> Rows, IReadOnlyDictionary<string, string>? Images, Error? Error)> RunningAsync(string stack, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) return ([], null, Error.Conflict("deploy_failed", "Docker cannot be asked now."));
        var rows = all.Value!.Where(c => c.Stack == stack).ToList();
        return (rows, rows.Where(r => r.Service is not null && r.Image is not null).GroupBy(r => r.Service!).ToDictionary(g => g.Key, g => g.First().Image!), null);
    }

    private static string NewJob() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    private async Task<Result<DeployStarted>> RunAsync(Actor actor, string? address, string stack, string tool, Mode mode, int? version, bool dumpTaken, bool byClick, CancellationToken ct, bool edit = false)
    {
        var guarded = mode != Mode.Plain;
        if (Refuse(stack, byClick, guarded) is { } refused) return refused;
        DeployHealth? row = null;
        if (guarded && !Health().TryGetValue(stack, out row)) return Error.Conflict("no_health", "This stack has no health check, so it cannot be updated with a guard.");
        if (!guarded && Health().ContainsKey(stack)) return Error.Conflict("use_guarded", "This stack has a health check: use the guarded update.");
        if (guarded && _nextGuarded.TryGetValue(stack, out var next) && next > time.GetUtcNow()) return Error.TooMany((int)Math.Ceiling((next - time.GetUtcNow()).TotalSeconds));
        if (!await _one.WaitAsync(0, CancellationToken.None)) return Error.Conflict("deploy_busy", "Another deploy is running.");
        try
        {
            if (GuardBusy(stack, guarded) is { } busy) return busy;
            var (loaded, error) = await LoadAsync(stack, mode, version, byClick, ct);
            if (error is not null) return error;
            var (row0, target, current) = (loaded!.Stack, loaded.Target, loaded.Current);
            if (!await NoteAsync(actor.Id, address, StartEvent, tool + " " + stack)) return Error.Conflict("deploy_audit", "The note of this deploy could not be written, so it did not start.");

            async Task<Result<DeployStarted>> Failed(Error e, long? line = null, string? result = null)
            {
                await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, null, target.Version, null, result ?? e.Code));
                if (line is { } id) await InTxAsync(async tx => await history.SetResultAsync(tx, id, result ?? "failed:" + e.Code, CancellationToken.None));
                return e;
            }

            var rendered = await RenderAsync(stack, target, ct);
            if (rendered.Error is { } bad) return await Failed(bad);
            var running = await RunningAsync(stack, ct);
            if (running.Error is { } docked) return await Failed(docked);
            var changes = Differences(rendered.Images!, running.Images!);
            // a guard puts the old version back when the new one is not good: that needs an old one that was good. A person's roll-out of a stack that is not good now (the reason to change it) runs without the guard
            var guard = guarded;
            string? unhealthyBefore = null;
            if (guarded)
            {
                if (running.Rows.Count == 0 || !running.Rows.All(GuardWatch.Fine))
                {
                    if (!byClick) return await Failed(Error.Conflict("not_healthy", "The stack is not healthy now."));
                    (guard, unhealthyBefore) = (false, "unhealthy_before");
                }
                if (mode == Mode.Guarded)
                {
                    if (!edit && changes.Count == 0) return await Failed(Error.Conflict("nothing_to_do", "Nothing changes."));
                    if (!edit && rendered.Images!.Values.Any(r => !ComposeCheck.Pinned(r))) return await Failed(Error.Conflict("unpinned", "An image has no fixed version."));
                    if ((!edit || changes.Count > 0) && ComposeCheck.HasDatabase(rendered.Images!.Values) && !dumpTaken) return await Failed(Error.Conflict("needs_dump", "This stack has a database: take a dump first."));
                }
            }
            if (HasNoRoom()) return await Failed(Error.Conflict("no_space", "There is not enough free disk space."));
            if (_limits.TryTake("deploy", DeploysPerHour, TimeSpan.FromHours(1)) is { } wait) return await Failed(Error.TooMany(wait));      // only a deploy that really starts uses the hour's budget

            var who = new HistoryEntry(actor.Kind, actor.Id, actor.Chat, mode switch { Mode.Plain => "stack.update", Mode.Guarded => "stack.update_guarded", _ => "stack.rollback" }, stack, "version " + target.Version, "started");
            long line = 0;
            await InTxAsync(async tx => line = await history.AddAsync(tx, who, CancellationToken.None));

            // the files of the version, written before every call (0600), then pull and up
            var paths = files.Write(stack, target.Compose, target.Env);
            var pulled = await compose.PullAsync(stack, paths.Compose, paths.Env, null, ct);
            if (!pulled.Ok) return await Failed(ComposeFailure(pulled), line);
            // the way back makes again only what differs from what runs now (decision 92); null (a file we cannot read) is all, as before
            var up = mode == Mode.Rollback
                ? await WayBackUpAsync(stack, paths, current!, target, ct)
                : await compose.UpAsync(stack, paths.Compose, paths.Env, false, null, ct);
            if (!up.Ok)
            {
                if (mode == Mode.Plain) return await Failed(ComposeFailure(up), line);
                // `up` may have changed some services: the old version is made again, as the guard does, so the stack is not left mixed
                var undone = await WayBackUpAsync(stack, files.Write(stack, current!.Compose, current.Env), target, current, ct);
                return await Failed(ComposeFailure(up), line, undone.Ok ? "rolled_back" : "rollback_failed");
            }
            var digests = running.Rows.Where(r => r.Service is not null && r.Fingerprints.Count > 0).GroupBy(r => r.Service!).ToDictionary(g => g.Key, g => g.First().Fingerprints[0]);

            if (!guard)
            {
                // `up` worked, so this is what runs now, whatever the wait says: the version is kept first
                await InTxAsync(async tx => await Keep(tx, row0, target, current, digests));
                var seen = await WaitUntilAsync(stack, rendered.Images!, ct);
                await InTxAsync(async tx => await history.SetResultAsync(tx, line, seen ? "ok" : "failed:not_running", CancellationToken.None));
                if (!seen) { await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, null, target.Version, null, "not_running")); return Error.Conflict("not_running", "The containers did not run in time."); }
                await NoteAsync(actor.Id, address, OkEvent, Detail(stack, null, target.Version, changes, unhealthyBefore));
                _ = machine.RefreshAsync(CancellationToken.None);
                return new DeployStarted("", stack, target.Version, false, changes);
            }

            var jobId = NewJob();
            var state = _jobs[jobId] = new Job(stack);
            _last = jobId;
            _guard = jobId;
            _nextGuarded[stack] = time.GetUtcNow() + GuardedGap;
            await NoteAsync(actor.Id, address, AcceptedEvent, Detail(stack, jobId, target.Version, changes, null));
            var watch = new Watching(jobId, state, actor, address, stack, row0, target, current!, rendered.Images!, running.Images!, digests, row!, line, mode == Mode.Rollback);
            _ = Task.Run(() => GuardAsync(watch), CancellationToken.None);
            _ = machine.RefreshAsync(CancellationToken.None);
            return new DeployStarted(jobId, stack, target.Version, true, changes);
        }
        finally { _one.Release(); }
    }

    /// <summary>
    /// The way back (decision 92): from <paramref name="running"/> to <paramref name="back"/>, only the services that differ are made again. When the two versions cannot be compared (a file the small parser does not read) every container is made again, as the way back always did.
    /// </summary>
    private Task<ComposeResult> WayBackUpAsync(string stack, StackPaths paths, StackVersion running, StackVersion back, CancellationToken ct) =>
        ComposeDiff.ToRecreate(running.Compose, running.Env, back.Compose, back.Env) is { } services
            ? compose.UpAsync(stack, paths.Compose, paths.Env, services, null, ct)
            : compose.UpAsync(stack, paths.Compose, paths.Env, true, null, ct);

    private bool HasNoRoom()
    {
        if (timing.MinFreeBytes <= 0) return false;
        try { Directory.CreateDirectory(files.Root); return new DriveInfo(files.Root).AvailableFreeSpace < timing.MinFreeBytes; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>What a deploy leaves in the tables: the version runs now, and the one that was left has the fingerprints it ran with.</summary>
    private async ValueTask Keep(SqlTx tx, StackRow row, StackVersion target, StackVersion? left, IReadOnlyDictionary<string, string> digests)
    {
        if (left is not null && left.Version != target.Version && digests.Count > 0) await stacks.SetDigestsAsync(tx, row.Id, left.Version, digests, CancellationToken.None);
        await stacks.SetCurrentAsync(tx, row.Id, target.Version, CancellationToken.None);
    }

    /// <summary>The plain update waits until the services run the images they should and every container is fine.</summary>
    private async Task<bool> WaitUntilAsync(string stack, IReadOnlyDictionary<string, string> expected, CancellationToken ct)
    {
        var end = time.GetUtcNow() + timing.PlainWait;
        while (true)
        {
            var running = await RunningAsync(stack, ct);
            if (running.Error is null && GuardWatch.IsGood(running.Rows, expected)) return true;
            if (time.GetUtcNow() > end) return false;
            await Task.Delay(timing.PlainEvery, time, ct);
        }
    }

    // ---- the guard (the deployer's guard mode, in a task of the app)

    private sealed record Watching(string Id, Job State, Actor Actor, string? Address, string Stack, StackRow Row, StackVersion Target, StackVersion Old,
        IReadOnlyDictionary<string, string> NewImages, IReadOnlyDictionary<string, string> OldImages, IReadOnlyDictionary<string, string> OldDigests, DeployHealth Health, long Line, bool WayBack);

    /// <summary>True when the stack becomes good within <paramref name="firstGood"/> and then stays good for <c>Need</c> looks in a row (a bad look starts the count again); false when the time is up or a container has failed or restarts again and again.</summary>
    private async Task<bool> WatchAsync(string stack, IReadOnlyDictionary<string, string> expected, DeployHealth health, TimeSpan firstGood, CancellationToken ct)
    {
        var end = time.GetUtcNow() + firstGood;
        var streak = 0;
        while (true)
        {
            var running = await RunningAsync(stack, ct);
            if (running.Error is null && GuardWatch.IsGood(running.Rows, expected) && await probe.OkAsync(health, ct))
            {
                if (++streak >= timing.Need) return true;
            }
            else
            {
                streak = 0;
                if (running.Error is null && GuardWatch.BrokenForGood(running.Rows)) return false;
            }
            if (time.GetUtcNow() >= end && streak == 0) return false;
            await Task.Delay(timing.Every, time, ct);
        }
    }

    /// <summary>
    /// The whole work of a guard: watch the new version; when it is not good in time, put the old files back, make the containers again and watch that. Then the result is written (the job, the history line, the security history) and the next guarded
    /// update of the stack is held back (an hour after a way back). A fault of the guard itself is <c>guard_error</c>; the app being stopped ends the watch without a result.
    /// </summary>
    private async Task GuardAsync(Watching w)
    {
        var stop = lifetime.ApplicationStopping;
        var result = "guard_error";
        try
        {
            if (await WatchAsync(w.Stack, w.NewImages, w.Health, w.WayBack ? timing.RollbackFirstGood : timing.FirstGood, stop))
            {
                w.State.Add("{\"guard\": \"ok\"}");
                await InTxAsync(async tx => await Keep(tx, w.Row, w.Target, w.Old, w.OldDigests));
                result = "ok";
            }
            else
            {
                w.State.Add("{\"guard\": \"bad_update\", \"action\": \"way_back\"}");
                var back = files.Write(w.Stack, w.Old.Compose, w.Old.Env);
                var up = await WayBackUpAsync(w.Stack, back, w.Target, w.Old, stop);
                if (!up.Ok) { w.State.Add("{\"guard\": \"rollback_failed\", \"step\": \"compose\"}"); result = "rollback_failed"; }
                else if (await WatchAsync(w.Stack, w.OldImages, w.Health, timing.BackWait, stop)) { w.State.Add("{\"guard\": \"rolled_back\"}"); result = "rolled_back"; }
                else { w.State.Add("{\"guard\": \"rollback_failed\", \"step\": \"health\"}"); result = "rollback_failed"; }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { w.State.State = "guard_error"; _guard = null; return; }
        catch (Exception e)
        {
            log.LogError(e, "The guard of a deploy failed");
            w.State.Add("{\"guard\": \"guard_error\"}");
        }
        try
        {
            await InTxAsync(async tx => await history.SetResultAsync(tx, w.Line, result, CancellationToken.None));
            if (result == "rolled_back") _nextGuarded[w.Stack] = time.GetUtcNow() + AfterWayBack;
            await NoteAsync(w.Actor.Id, w.Address, result switch { "ok" => OkEvent, "rolled_back" => RolledBackEvent, "rollback_failed" => RollbackFailedEvent, _ => FailedEvent }, Detail(w.Stack, w.Id, w.Target.Version, null, result));
        }
        catch (Exception e) { log.LogError(e, "The result of a guard could not be written"); }
        finally
        {
            w.State.State = result;
            _guard = null;
            _ = machine.RefreshAsync(CancellationToken.None);
        }
    }

    /// <summary>How a guarded update stands: <c>running</c> and then <c>ok</c>, <c>rolled_back</c>, <c>rollback_failed</c> or <c>guard_error</c>, with the lines of the watch. Without a job id, the last job started here.</summary>
    public Result<DeployState> Status(string? job)
    {
        job ??= _last;
        if (job is null || !JobPattern().IsMatch(job) || !_jobs.TryGetValue(job, out var state)) return Error.NotFound();
        return new DeployState(job, state.Stack, state.State, state.Lines(20));
    }

    // ---- containers (the access layer to Docker does the work and keeps its own protection)

    public async Task<(string? Id, Error? Error)> ContainerAsync(Actor actor, string? address, string verb, string name, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name)) return (null, Error.Invalid("invalid", "That is not a container name."));
        // by name, and by the Compose project of the last look (the core's project, the app's own): the tool refuses at once with the code, instead of starting a job that refuses later
        var view = machine.Current;
        var stack = view.Stacks.SelectMany(x => x.Containers).FirstOrDefault(x => x.Name == name)?.Stack;
        if (Protected.Contains(name) || Protection.Covers(docker.Shielded(view), name, stack)) return (null, Error.Conflict("protected", "This container is protected: no tool changes it."));
        if (_limits.TryTake("container", ContainerCallsPerHour, TimeSpan.FromHours(1)) is { } wait) return (null, Error.TooMany(wait));
        var (id, code) = await actions.StartAsync(actor, address, new JobSpec("container", verb, name), ct);
        return id is not null ? (id, null) : (null, code switch
        {
            "busy" => Error.Conflict("action_busy", "Another action is running."),
            "not_found" => Error.NotFound(),
            "audit" => Error.Conflict("action_audit", "The note of this action could not be written, so it did not start."),
            _ => Error.Invalid("invalid", "That cannot be done."),
        });
    }

    /// <summary>The last lines of a log. Never sends <c>protected_ok</c>: the logs of protected things stay closed to the tool door.</summary>
    public async Task<Result<LogLines>> LogsAsync(string name, int lines, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name) || lines is < 1 or > 200) return Error.Invalid("invalid", "That is not a container name, or the number of lines is not 1 to 200.");
        if (_limits.TryTake("logs", LogReadsPerMinute, TimeSpan.FromMinutes(1)) is { } wait) return Error.TooMany(wait);
        var a = await docker.LogsAsync(name, lines, false, ct);
        return a.Ok ? new LogLines([.. a.Value!.Lines.Select(l => l.Text)]) : a.Code switch
        {
            "not_found" => Error.NotFound(),
            "protected" => Error.Conflict("protected", "The log of a protected container is closed to tools."),
            "busy" => Error.Conflict("action_busy", "Docker is busy. Try again."),
            _ => Error.Conflict("deploy_failed", "The log cannot be read now."),
        };
    }

    /// <summary>A sliding window per bucket: null when the call may go on, else the seconds to wait.</summary>
    private sealed class Limiter(TimeProvider time)
    {
        private readonly Dictionary<string, Queue<DateTimeOffset>> _seen = [];

        public int? TryTake(string bucket, int max, TimeSpan window)
        {
            lock (_seen)
            {
                var now = time.GetUtcNow();
                if (!_seen.TryGetValue(bucket, out var q)) _seen[bucket] = q = new();
                while (q.Count > 0 && q.Peek() <= now - window) q.Dequeue();
                if (q.Count >= max) return (int)Math.Ceiling((q.Peek() + window - now).TotalSeconds);
                q.Enqueue(now);
                return null;
            }
        }
    }
}
