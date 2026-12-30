using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Web;
using DockerApp.Copies;
using DockerApp.Events;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Drift;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Deploy;

/// <summary>
/// What the deploy tools do (decision 66; the deployer's work, moved into the app): keeps the rules of what a tool may touch, takes a stack's version from the tables, checks its Compose file (<see cref="ComposeCheck"/>), writes its files, runs <c>docker compose</c>
/// (<see cref="ComposeCli"/>) and, for a guarded update or a way back, watches the new version in a task of its own and puts the old one back by itself when it is not good (the deployer's guard mode). The history lines (<see cref="HistoryLog"/>) and the lines of the
/// security history say who, what and how it ended: a stack, a job, a version and image references, never an environment value, a compose file, a log line, a key or a token. Limits (decision 164): one deploy per stack and three at once, 10 minutes after a way back (that stack only),
/// 30 deploys and 30 container calls an hour, 20 log reads and 6 stack lists a minute. The jobs of this process are kept in memory; a guard that is running when the app stops is not continued (the app cannot replace itself while
/// it runs: its own stack is the core program's, <c>self_update_by_core_program</c>).
/// </summary>
public sealed partial class DeployDesk(
    ComposeCli compose, StackFiles files, StackStore stacks, ExceptionStore exceptions, HistoryLog history, NpgsqlDataSource db, HealthFile healthFile, HealthProbe probe, GuardTiming timing,
    DockerAccess docker, ImportFiles import, ActionRunner actions, MachineSnapshot machine, AuditStore audit, IHostApplicationLifetime lifetime, TimeProvider time, ILogger<DeployDesk> log, SharedDbNetwork dbNetwork, DriftDesk drift, PointDesk points, HubMessages messages, EventMessages eventTexts, Notices notices, MajorWall wall, SideCarry side, CatalogFile catalog)
{
    public const string StartEvent = "deploy.start", AcceptedEvent = "deploy.accepted", OkEvent = "deploy.ok", FailedEvent = "deploy.failed", RolledBackEvent = "deploy.rolled_back", RollbackFailedEvent = "deploy.rollback_failed";
    public static readonly TimeSpan AfterWayBack = TimeSpan.FromMinutes(10);
    public const int DeploysAtOnce = 3, DeploysPerHour = 30, ContainerCallsPerHour = 30, LogReadsPerMinute = 20, ListsPerMinute = 6;

    [GeneratedRegex(@"^[0-9a-f]{32}\z")] private static partial Regex JobPattern();
    [GeneratedRegex(@"[^A-Za-z0-9._:/@+-]")] private static partial Regex Unsafe();

    private enum Mode { Plain, Guarded, Rollback }

    /// <summary>
    /// The state of a deploy's job, written by its task and read by <see cref="Status"/>: its steps (pull, up, wait), the state (<c>running</c>, then <c>ok</c> or <c>failed</c> for a plain one; a guarded one ends <c>ok</c>, <c>rolled_back</c>, <c>rollback_failed</c> or
    /// <c>guard_error</c>, or <c>failed</c> when the pull or <c>up</c> did not work) and the code of what went wrong.
    /// </summary>
    private sealed record Again(string Tool, Mode Mode, int? Version, bool Edit, Guid? DataPoint, bool ByClick, bool Update, bool WayBack, int? PutBack, bool UnlikeOk);

    /// <summary>Whether a roll-out got as far as its line in the history (decision 225: a saved version that does not roll out has a line of its own).</summary>
    private sealed class Rolled
    {
        public bool Noted;
    }

    private sealed class Job(string stack, string person, DateTimeOffset started)
    {
        public string Stack { get; } = stack;
        public string Person { get; } = person;
        public DateTimeOffset Started { get; } = started;
        public volatile string State = "running";
        /// <summary>The pre-update point this job made (decision 187) and, when the data was put back, the time of the point it came from.</summary>
        public volatile PointRow? Point;
        public DateTimeOffset? BackAt;
        /// <summary>The copies that hold the data from before the update, named when the way back did not work (decision 223).</summary>
        public volatile string? Kept;
        /// <summary>What the job was asked to do, to start the same roll-out again without the point (a person's "go on without a backup" after <c>backup_failed</c>).</summary>
        public Again? Repeat;
        public volatile bool Continued;
        public readonly PullProgress Pulled = new();
        public DateTimeOffset? Finished { get; private set; }
        public string? Code { get; private set; }
        private readonly List<string> _log = [];
        private readonly List<(string Key, StepState State)> _steps = [("pull", StepState.Wait), ("up", StepState.Wait), ("wait", StepState.Wait)];

        /// <summary>The job's task adds, a request thread reads: both under the lock.</summary>
        public void Add(string line) { lock (_log) _log.Add(line); }

        public string[] Lines(int max) { lock (_log) return [.. _log.Take(max)]; }

        public void Step(string key, StepState state) { lock (_steps) { var i = _steps.FindIndex(s => s.Key == key); if (i >= 0) _steps[i] = (key, state); } }

        /// <summary>A step that only some jobs have (the backup point): put in after the one named.</summary>
        public void InsertStep(string key, string after) { lock (_steps) { var i = _steps.FindIndex(s => s.Key == after); if (i >= 0) _steps.Insert(i + 1, (key, StepState.Wait)); } }

        public IReadOnlyList<(string Key, StepState State)> Steps() { lock (_steps) return [.. _steps]; }

        /// <summary>The end: the state is set last, so a reader that sees it also sees the time and the code.</summary>
        public void End(string state, string? code, DateTimeOffset at) { Code = code; Finished = at; State = state; }
    }

    private readonly object _gate = new();
    private readonly HashSet<string> _deploying = [];       // the stacks with a deploy in its accepting or job phase (decision 164): one per stack, three machine-wide
    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _nextGuarded = new();
    private readonly Limiter _limits = new(time);
    private readonly ConcurrentDictionary<string, string> _guards = new();      // stack -> the job of the guard that watches it now (decision 164: one per stack)
    private string? _last;

    /// <summary>The names no tool may change: <c>DOCKER_PROTECTED</c> (comma separated; the root-owned stack file of the machine sets it; the same list as the access layer's). Names that are no plain name are left out.</summary>
    public IReadOnlySet<string> Protected => docker.Protected;

    /// <summary>The refusal of a failed <c>docker compose</c>: a code of its own where the reason is known (decision 240). With the settings of the stack at hand the last lines go to the log, their values taken out; without them nothing of the engine's text is kept.</summary>
    private Error ComposeFailure(ComposeResult r, string? env = null, string? composeText = null)
    {
        if (r.Code == "unavailable") return Error.Conflict("compose_unavailable", "Docker Compose cannot be run.");
        if (env is not null && r.Tail.Count > 0) log.LogWarning("docker compose failed ({Code}): {Lines}", r.Code, string.Join(" | ", FailureReason.Safe(r.Tail.TakeLast(5), env, composeText)));
        return FailureReason.Of(r.Tail) is { } reason ? Error.Conflict(reason, "There is no free address range for a new network.") : Error.Conflict("tool_failed", "A step of the deploy failed.");
    }

    /// <summary>Longer than any setting: an image reference is not cut through a value, so a tool's answer hides it whole (<see cref="HiddenAsync"/>).</summary>
    private const int ImageCut = EnvFile.MaxValue + 500;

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
    private bool GuardWatches(string stack) => _guards.ContainsKey(stack);

    /// <summary>The refusal of a deploy while a guard watches the same stack (another stack's guard does not hold it back, decision 164).</summary>
    private Error? GuardBusy(string stack) =>
        GuardWatches(stack) ? Error.Conflict("deploy_busy", "A guard is watching a deploy.") : null;

    /// <summary>Takes the deploy lock of a stack (decision 164): the same stack twice is <c>deploy_busy</c>, and at most <see cref="DeploysAtOnce"/> deploys run machine-wide. Null: taken, and <see cref="Leave"/> gives it back.</summary>
    private Error? Enter(string stack)
    {
        lock (_gate)
        {
            if (_deploying.Contains(stack)) return Error.Conflict("deploy_busy", "Another deploy of this stack is running.");
            if (_deploying.Count >= DeploysAtOnce) return Error.Conflict("deploy_busy", "Three deploys are running.");
            _deploying.Add(stack);
            return null;
        }
    }

    private void Leave(string stack) { lock (_gate) _deploying.Remove(stack); }

    /// <summary>Whether a deploy of this stack could not start now (its lock is taken or the machine-wide three are running): the edit looks before it saves anything.</summary>
    private Error? WouldBeBusy(string stack)
    {
        lock (_gate)
            return _deploying.Contains(stack) ? Error.Conflict("deploy_busy", "Another deploy of this stack is running.")
                : _deploying.Count >= DeploysAtOnce ? Error.Conflict("deploy_busy", "Three deploys are running.") : null;
    }

    /// <summary>Whether a deploy of this stack runs right now.</summary>
    public bool Deploying(string stack) { lock (_gate) return _deploying.Contains(stack); }

    /// <summary>Whether a health row is set for the stack: then an edit rolls out under the guard.</summary>
    public bool HasHealthRow(string stack) => Health().ContainsKey(stack);

    /// <summary>
    /// What a tool or a click may not touch (before any read of the tables): a name that is no stack name; a protected or core stack unless the owner clicked (<paramref name="byClick"/>); the docker app itself, always (it cannot replace its own container
    /// while it runs: the core program does that); a protected or core stack by a plain update, which must be guarded. <paramref name="kind"/> is the kind in the table, once it is known.
    /// </summary>
    public Error? Refuse(string stack, bool byClick = false, bool guarded = true, string? kind = null, bool updating = false)
    {
        if (!StackNames.IsValid(stack)) return Error.Invalid("invalid", "That is not a stack name.");
        var core = IsCore(stack, kind);
        // an update, a guarded update or a way back of a core stack is open to a tool too (decision 164), but only under the guard; every other change of a core stack is a person's
        if (core && !byClick && !updating) return Error.Conflict("protected", "This stack is protected: no tool changes it.");
        if (stack == ComposeContext.SelfStack) return Error.Conflict("self_update_by_core_program", "The docker app cannot replace itself while it runs.");
        if (core && !guarded) return Error.Conflict("no_health", "A core stack is changed only with a guard, and this one has no health check.");
        return null;
    }

    /// <summary>Whether a stack is a core or protected one (by its name or its kind in the table).</summary>
    public bool IsCore(string stack, string? kind = null) => Protected.Contains(stack) || Core.Names.Contains(stack) || kind == "core";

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

    /// <summary>The plain update: deploys a version of the stack (the one that runs, when none is named: "fetch the images again") and waits until the containers run. A stack with a health row is updated under the guard by itself (decision 164).</summary>
    public async Task<Result<DeployStarted>> UpdateAsync(Actor actor, string? address, string stack, int? version, bool byClick, CancellationToken ct, bool confirmed = false, bool wait = false, string tool = "update_stack", bool noPoint = false, bool wayBack = false, bool install = false)
    {
        if (version is null && StackNames.IsValid(stack) && !await IsKeptAsync(stack, ct))
            return await UpdateUnkeptAsync(actor, address, stack, byClick, confirmed, ct, wait);                 // not kept: in place, or refused (decision 102)
        // a stack with a health check is updated under the guard by itself (decision 164); fetching the images again (no version named) needs no changed, fixed image
        return StackNames.IsValid(stack) && Health().ContainsKey(stack)
            ? await RunAsync(actor, address, stack, tool, Mode.Guarded, version, byClick, ct, edit: version is null, wait: wait, noPoint: noPoint, wayBack: wayBack, update: !install && !wayBack, unlikeOk: install)
            : await RunAsync(actor, address, stack, tool, Mode.Plain, version, byClick, ct, wait: wait, noPoint: noPoint, wayBack: wayBack, update: !install && !wayBack, unlikeOk: install);
    }

    /// <summary>
    /// Rolls out a version that an edit or a way back to an old version has just saved (slice 4, decision 72): a stack with a health row takes it under the guard (which puts the running version back when the new one is not good), any other plainly.
    /// An edit of ports or settings changes no image, so the guard does not ask for a changed, fixed image here (<c>edit</c>); a database stack still needs its dump when an image changes.
    /// </summary>
    private async Task<Result<DeployStarted>> RollOutAsync(Actor actor, string? address, string stack, int version, bool byClick, CancellationToken ct, bool wait, Guid? dataPoint, bool noPoint, bool wayBack, int? putBack, Rolled rolled) =>
        Health().ContainsKey(stack) ? await RunAsync(actor, address, stack, "save_stack_version", Mode.Guarded, version, byClick, ct, edit: true, wait: wait, dataPoint: dataPoint, noPoint: noPoint, wayBack: wayBack, putBack: putBack, rolled: rolled, unlikeOk: true)
                                    : await RunAsync(actor, address, stack, "save_stack_version", Mode.Plain, version, byClick, ct, wait: wait, dataPoint: dataPoint, noPoint: noPoint, wayBack: wayBack, putBack: putBack, rolled: rolled, unlikeOk: true);

    /// <summary>The same as <see cref="UpdateAsync"/> (decision 164: <c>update_stack_guarded</c> is the alias of <c>update_stack</c>; only the name in the history differs).</summary>
    public Task<Result<DeployStarted>> GuardedAsync(Actor actor, string? address, string stack, int? version, bool byClick, CancellationToken ct) =>
        UpdateAsync(actor, address, stack, version, byClick, ct, tool: "update_stack_guarded");

    /// <summary>Puts the version before the one that runs back, under a guard (the restore record of the deployer is the previous row of <c>stack_versions</c>).</summary>
    public async Task<Result<DeployStarted>> RollbackAsync(Actor actor, string? address, string stack, bool byClick, CancellationToken ct, bool withData = false, bool noPoint = false)
    {
        Guid? dataPoint = null;
        if (withData)
        {
            if (!StackNames.IsValid(stack)) return Error.Invalid("invalid", "That is not a stack name.");
            var (id, error) = await DataPointAsync(stack, null, ct);
            if (error is not null) return error;
            dataPoint = id;
        }
        return await RunAsync(actor, address, stack, "rollback_stack", Mode.Rollback, null, byClick, ct, dataPoint: dataPoint, noPoint: noPoint);
    }

    /// <summary>The backup point for the step back to <paramref name="wanted"/> (null: the previous version) from the version that runs: the point made when that very step was done forward (decision 187). Null when there is none.</summary>
    public async Task<PointRow?> PointForAsync(string stack, int? wanted, CancellationToken ct)
    {
        int cur, want;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await stacks.FindAsync(tx, stack, ct) is not { CurrentVersion: { } c } row) return null;
            cur = c;
            if ((wanted ?? await stacks.PreviousVersionAsync(tx, row.Id, c, ct)) is not { } w) return null;
            want = w;
        }
        return await points.ForStepAsync(stack, want, cur, ct);
    }

    private async Task<(Guid? Id, Error? Error)> DataPointAsync(string stack, int? wanted, CancellationToken ct) =>
        await PointForAsync(stack, wanted, ct) is { } p ? (p.Id, null) : (null, Error.Conflict("no_point", "There is no backup point from before the update that this step undoes."));

    /// <summary>The one way a tool puts a core stack back to an older version (decision 183): the hub asks the owner for each call. Runs under the guard like any other way back.</summary>
    public async Task<Result<DeployStarted>> StepBackAsync(Actor actor, string? address, string stack, int version, CancellationToken ct) =>
        await RunAsync(actor, address, stack, "step_back_core_stack", Mode.Guarded, version, false, ct, edit: true, stepBack: true);

    /// <summary>The answer to a tool that would put a core stack back (decision 183).</summary>
    public static Error BackNeedsPerson => Error.Forbidden("back_needs_person", "A core stack goes only forward through a tool. A person puts it back on the page, or the owner allows the tool step_back_core_stack.");

    private sealed record Loaded(StackRow Stack, StackVersion Target, StackVersion? Current);

    private async Task<(Loaded? Loaded, Error? Error)> LoadAsync(string stack, Mode mode, int? version, bool byClick, CancellationToken ct, bool stepBack = false)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        if (await stacks.FindAsync(tx, stack, ct) is not { } row) return (null, Error.NotFound());
        if (Refuse(stack, byClick, mode != Mode.Plain, row.Kind, updating: true) is { } refused) return (null, refused);
        var current = row.CurrentVersion is { } cv ? await stacks.VersionAsync(tx, row.Id, cv, ct) : null;
        if (mode != Mode.Plain && current is null) return (null, Error.Conflict("no_baseline", "This stack has no version that runs yet."));
        int? wanted = mode == Mode.Rollback ? await stacks.PreviousVersionAsync(tx, row.Id, current!.Version, ct) : version ?? row.CurrentVersion;
        if (wanted is null) return (null, mode == Mode.Rollback ? Error.Conflict("no_previous", "This stack has no earlier version.") : Error.Conflict("no_baseline", "This stack has no version that runs yet."));
        // a core stack goes only forward through a tool (decision 183): a lower version number, or the way back to the previous one, needs a person or step_back_core_stack
        if (!byClick && !stepBack && IsCore(stack, row.Kind) && (mode == Mode.Rollback || current is not null && wanted < current.Version)) return (null, BackNeedsPerson);
        return await stacks.VersionAsync(tx, row.Id, wanted.Value, ct) is { } target ? (new Loaded(row, target, current), null) : (null, Error.NotFound());
    }

    /// <summary>The refusal of a file that breaks a rule: the rules by their codes, from the file's own words only after they are made safe.</summary>
    private static Error Unsafe(IEnumerable<Finding> refusals, bool byClick = false)
    {
        var list = refusals.ToList();
        // an exception belongs to the image it was given for (decision 180): a service that runs another image than that one needs it granted again, and only a person on the page does that
        if (!byClick && list.Where(f => f.OtherImage && f.Needs?.Image is not null).Select(f => Safe(f.Where, 63) + " (" + Safe(f.Needs!.Image, ImageCut) + ")").Distinct().Take(10).ToList() is { Count: > 0 } other)
            return Error.Forbidden("exceptions_need_person", "These services run another image than the one their exceptions were given for: " + string.Join(", ", other) + ". Only a person grants them again for the new image, on the stack's page.");
        return Error.Conflict("unsafe_compose", "The compose file of this stack breaks a rule: " + string.Join(", ", list.Take(10).Select(f => Safe(f.Where, 63) + ":" + Safe(f.Rule, 40))) + ".");
    }

    /// <summary>Looks at a Compose text without deploying it: the words of the file as written, then, when none of them refuses it, the file as Compose renders it, checked by <see cref="ComposeCheck"/> with the stack's exceptions. An error only when the file cannot be rendered at all; refusals are in the result (with no images when nothing was rendered). A <paramref name="kept"/> text (a version the app holds) is rendered all the same.</summary>
    private async Task<(CheckResult? Check, IReadOnlyDictionary<string, string>? Images, Error? Error)> CheckFileAsync(string stack, string composeText, string env, CancellationToken ct, bool machine = true, bool wayBack = false, IReadOnlyList<StackException>? more = null, bool kept = false)
    {
        var words = ComposeCheck.Source(composeText);
        if (words.Count > 0 && !kept) return (new CheckResult(words, []), new Dictionary<string, string>(), null);
        using var scratch = files.Scratch(stack, composeText, env);
        var config = await compose.ConfigAsync(stack, scratch.Paths.Compose, ct, kept);
        if (config.Code is "unavailable" or "timeout") return (null, null, ComposeFailure(config));
        if (!config.Ok) return (null, null, Error.Conflict("compose_unreadable", "Docker Compose cannot read the file."));
        IReadOnlyList<StackException> grants; IReadOnlyList<string> own; var netShared = false;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) { grants = await exceptions.GrantsAsync(tx, stack, ct); own = await stacks.OwnNetworksAsync(tx, stack, ct); netShared = await stacks.SharedDbAsync(tx, stack, ct); }
        try
        {
            var context = ComposeContext.For(stack, Protected, more is null ? grants : [.. grants, .. more], own, netShared ? dbNetwork.Name : null) with { WayBack = wayBack };
            var check = machine ? await CheckOnMachineAsync(stack, config.Output, context, ct) : ComposeCheck.Run(config.Output, context);
            if (check is null) return (null, null, DockerSilent);
            var result = new CheckResult([.. words, .. check.Refusals], check.Warnings, check.Allowed);
            // (decision 246) the one wall: a text that needs a file beside it that is not there is refused before anything is pulled, copied, stopped or recreated
            if (result.Ok && await side.MissingAsync(stack, config.Active, Path.GetDirectoryName(scratch.Paths.Compose)!, ct) is { } need) return (null, null, SideMissing(need.Name));
            return (result, ComposeCheck.Images(config.Active), null);
        }
        catch (System.Text.Json.JsonException) { return (null, null, Error.Conflict("compose_unreadable", "Docker Compose cannot read the file.")); }
    }

    /// <summary>Why no update is rolled out over what runs (decision 248): the engine could not be asked, or something runs that no file says. Null when neither.</summary>
    public static Error? RunsUnlike(DriftResult drifted) =>
        drifted.Blind ? DockerSilent
        : drifted.Unlike.Count > 0 ? Error.Conflict("runs_unlike_stored", "What runs has something the stored file does not say: " + string.Join(", ", drifted.Unlike.Take(20)) + ". Put the file that runs into the stack's file on its Compose page. Nothing was changed.")
        : null;

    private static Error SideMissing(string name) => Error.Conflict("side_file_missing", "A file this stack needs beside its compose file is missing: " + name + ". Nothing was changed.");

    /// <summary>The file a stored text needs beside it and that is missing (decision 246), by its name; null when nothing is.</summary>
    public async Task<string?> MissingSideFileAsync(string stack, string composeText, string env, CancellationToken ct) => (await side.MissingOfAsync(stack, composeText, env, ct))?.Name;

    /// <summary>
    /// What a renewal with this file would be refused with before anything is stopped (decision 252), or null: the check and the walls of the save and the roll-out, asked without writing anything. <paramref name="given"/> are the exceptions the renewal
    /// grants first.
    /// </summary>
    public async Task<string?> RenewRefusalAsync(string stack, DriftResult drifted, string composeText, string env, IReadOnlyList<StackException> given, CancellationToken ct)
    {
        var (check, images, error) = await CheckFileAsync(stack, composeText, env, ct, more: given);
        if (error is not null) return error.Code;
        if (!check!.Ok) return "unsafe_compose";
        if (drifted.Gaps?.Any(g => images!.TryGetValue(g.Service, out var next) && !DriftRules.SameImage(next, g.Runs)) == true) return "running_newer";
        var running = await RunningAsync(stack, ct);
        if (running.Error is not null) return null;
        var (row, current) = await CurrentAsync(stack, ct);
        if ((await LookAtDatabasesAsync(stack, images!, composeText, running.Rows, row, current, false, false, ct)).Moved is not null) return DatabaseMajor.Code;
        return Health().ContainsKey(stack) && current is not null && await MissingSideFileAsync(stack, current.Compose, current.Env, ct) is not null ? "side_file_missing" : null;
    }

    private static Error DockerSilent => Error.Conflict("docker_unavailable", "Docker cannot be asked now.");

    /// <summary>
    /// The check with the machine's side (decision 209): the volumes and networks the file names that exist. Null when Docker cannot say (the way back after a bad update then goes by the file alone). What the stack asks for
    /// already is not new: its containers say so, and where something is refused, the versions of it that ran are read too, the one that runs first, until nothing is left to explain.
    /// </summary>
    private async Task<CheckResult?> CheckOnMachineAsync(string stack, string configJson, ComposeContext context, CancellationToken ct)
    {
        List<StackVersion> ran = []; List<string> kept;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            kept = await stacks.NamesAsync(tx, ct);
            if (await stacks.FindAsync(tx, stack, ct) is { } row) ran = await stacks.RanAsync(tx, row.Id, ct);
        }
        if (await new MachineUseLook(docker).ReadAsync(stack, ComposeCheck.Named(configJson, stack), kept, ct) is not { } use)
            return context.WayBack ? ComposeCheck.Run(configJson, context) : null;
        context = context with { Machine = use };
        var check = ComposeCheck.Run(configJson, context);
        if (context.WayBack) return check;
        var read = new HashSet<(string, string)>();
        foreach (var version in ran)
        {
            if (!check.Refusals.Any(ComposeCheck.MayBeAlreadyDeclared)) break;
            if (!read.Add((version.Compose, version.Env))) continue;
            using var scratch = files.Scratch(stack, version.Compose, version.Env);
            var rendered = await compose.ConfigAsync(stack, scratch.Paths.Compose, ct, kept: true);
            if (!rendered.Ok) continue;
            ComposeCheck.Declare(rendered.Active, stack, use.Before);
            check = ComposeCheck.Run(configJson, context);
        }
        return check;
    }

    /// <summary>Looks at a version without deploying it. The images of the services come back.</summary>
    private async Task<(IReadOnlyDictionary<string, string>? Images, Error? Error)> RenderAsync(string stack, StackVersion v, CancellationToken ct, bool wayBack = false)
    {
        if (ComposeCheck.Source(v.Compose) is { Count: > 0 } words) return (null, Unsafe(words));
        var (check, images, error) = await CheckFileAsync(stack, v.Compose, v.Env, ct, wayBack: wayBack);
        if (error is not null) return (null, error);
        return check!.Ok ? (images, null) : (null, Unsafe(check.Refusals));
    }

    private static IReadOnlyList<ImageChange> Differences(IReadOnlyDictionary<string, string> wanted, IReadOnlyDictionary<string, string> running) =>
        [.. wanted.OrderBy(w => w.Key, StringComparer.Ordinal).Where(w => running.GetValueOrDefault(w.Key) != w.Value).Select(w => new ImageChange(Safe(w.Key, 63), Safe(running.GetValueOrDefault(w.Key), ImageCut), Safe(w.Value, ImageCut)))];

    /// <summary>The containers of a stack as Docker shows them now.</summary>
    private async Task<(IReadOnlyList<ContainerFacts> Rows, IReadOnlyDictionary<string, string>? Images, Error? Error)> RunningAsync(string stack, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) return ([], null, Error.Conflict("deploy_failed", "Docker cannot be asked now."));
        var rows = all.Value!.Where(c => c.Stack == stack).ToList();
        return (rows, rows.Where(r => r.Service is not null && r.Image is not null).GroupBy(r => r.Service!).ToDictionary(g => g.Key, g => g.First().Image!), null);
    }

    private static string NewJob() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>
    /// A deploy answers as soon as it is accepted (decision 159): what refuses fast (the rules, the health row, the one-at-a-time gate, the check of the file, the note of the security history, the budget, the line of the history) happens here, in the request; the pull, <c>up</c>
    /// and the wait run as a job of the app (<see cref="Job"/>, followed by <see cref="Status"/>) with the app's own token, so a caller that goes away does not stop it. <paramref name="wait"/> is for the app's own jobs (an install, an update run), which need the end
    /// of the roll-out: they get the answer a deploy gave before (for a guarded one: when the guard starts to watch); the job still runs on if their token is cancelled.
    /// </summary>
    private async Task<Result<DeployStarted>> RunAsync(Actor actor, string? address, string stack, string tool, Mode mode, int? version, bool byClick, CancellationToken ct, bool edit = false, bool wait = false, bool stepBack = false, Guid? dataPoint = null, bool noPoint = false, bool wayBack = false, bool update = false, int? putBack = null, Rolled? rolled = null, bool unlikeOk = false)
    {
        var guarded = mode != Mode.Plain;
        if (mode == Mode.Rollback && !byClick && !stepBack && StackNames.IsValid(stack) && IsCore(stack)) return BackNeedsPerson;     // a tool never puts a core stack back (decision 183)
        if (Refuse(stack, byClick, guarded, updating: true) is { } refused) return refused;
        DeployHealth? row = null;
        if (guarded && !Health().TryGetValue(stack, out row)) return Error.Conflict("no_health", "This stack has no health check, so it cannot be updated with a guard.");
        if (guarded && _nextGuarded.TryGetValue(stack, out var next) && next > time.GetUtcNow()) return Error.TooMany((int)Math.Ceiling((next - time.GetUtcNow()).TotalSeconds));
        if (Enter(stack) is { } locked) return locked;
        var handed = false;                                  // the job's task releases the stack's lock from then on
        try
        {
            if (GuardBusy(stack) is { } busy) return busy;
            // one truth (decision 185): what runs is compared with the stored current version first; a difference is adopted as a new version, and the roll-out (a way back too) goes on from it
            var drifted = await drift.CheckAsync(actor, stack, ct);
            var (loaded, error) = await LoadAsync(stack, mode, version, byClick, ct, stepBack);
            if (error is not null) return error;
            var (row0, target, current) = (loaded!.Stack, loaded.Target, loaded.Current);
            if (!await NoteAsync(actor.Id, address, StartEvent, tool + " " + stack)) return Error.Conflict("deploy_audit", "The note of this deploy could not be written, so it did not start.");

            async Task<Result<DeployStarted>> Refused(Error e)
            {
                await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, null, target.Version, null, e.Code));
                return e;
            }

            var rendered = await RenderAsync(stack, target, ct, wayBack);
            if (rendered.Error is { } bad) return await Refused(bad);
            var running = await RunningAsync(stack, ct);
            if (running.Error is { } docked) return await Refused(docked);
            var changes = Differences(rendered.Images!, running.Images!);
            // (decision 221) no roll-out moves a database to another major, before anything is pulled or stopped; a way back to the data's own major goes through
            var databases = await LookAtDatabasesAsync(stack, rendered.Images!, target.Compose, running.Rows, row0, current, wayBack || mode == Mode.Rollback || dataPoint is not null,
                putBack is not null || current is not null && target.Version < current.Version, ct);
            if (databases.Moved is not null) return await Refused(DatabaseMajor);
            // (decision 231) a text the app rebuilt by itself never takes a running service off a network it shares
            if (await CutsNetworkAsync(stack, target, running.Rows, ct)) return await Refused(NetworkLost);
            // (decision 219) an update of the version that runs is older than what runs when the running state cannot be read and an image differs: it would set the service back. A version named on purpose, and an install, go on
            if (update && (version is null || version == current?.Version) && drifted.Gaps?.Any(g => rendered.Images!.TryGetValue(g.Service, out var stored) && !DriftRules.SameImage(stored, g.Runs)) == true)
                return await Refused(Error.Conflict("running_newer", "An image that runs differs from the stored one and the running state cannot be read. Put the file that runs into the stack's file first."));
            // (decision 248) the same for everything else that runs and no file says. A person who names an earlier version puts it back on purpose; the way back after a bad update, an install and a saved edit have their own say
            if (!(unlikeOk || wayBack || byClick && (mode == Mode.Rollback || version is not null && current is not null && target.Version < current.Version)) && RunsUnlike(drifted) is { } unlike)
                return await Refused(unlike);
            // a guard puts the old version back when the new one is not good: that needs an old one that was good. A person's roll-out of a stack that is not good now (the reason to change it) runs without the guard
            var guard = guarded;
            string? unhealthyBefore = null;
            if (guarded)
            {
                if (running.Rows.Count == 0 || !running.Rows.All(GuardWatch.Fine))
                {
                    // a tool's update of a stack that is not healthy now keeps the guard (it compares with what runs); a person's roll-out of one runs without it
                    if (byClick) (guard, unhealthyBefore) = (false, "unhealthy_before");
                }
                if (mode == Mode.Guarded)
                {
                    if (!edit && changes.Count == 0) return await Refused(Error.Conflict("nothing_to_do", "Nothing changes."));
                    if (!edit && rendered.Images!.Values.Any(r => !ComposeCheck.Pinned(r))) return await Refused(Error.Conflict("unpinned", "An image has no fixed version."));
                }
            }
            // (decision 246) the way back of a guard gets the same look first: it never begins what it cannot end. A person's roll-out that no longer needs the file goes on without the guard
            if (guard && current is not null && current.Version != target.Version && await MissingSideFileAsync(stack, current.Compose, current.Env, ct) is { } gone)
            {
                if (!byClick) return await Refused(SideMissing(gone));
                (guard, unhealthyBefore) = (false, "unhealthy_before");
            }
            // a way back: a database that cannot be dumped is copied as its folder is (decision 222). The data from before the update goes back by itself only on the automatic way back of an update that has just failed (wayBack, decision 223): when a
            // person or a tool steps back, days of new data may stand in between, so the data is never changed by itself there and the copies are only named
            var back = wayBack || mode == Mode.Rollback || putBack is not null || current is not null && target.Version < current.Version;
            var beforeUpdate = back && dataPoint is null && current is not null && points.Enabled ? await points.ForStepAsync(stack, putBack ?? target.Version, current.Version, ct) : null;
            // decision 187: a point (dumps and volume copies) before the new images start; no folder or a full disk refuses a tool, a person may go on without it
            PointPlan? plan = null;
            if (points.Enabled && !PointDesk.Excluded(stack) && current is not null && running.Rows.Count > 0 && (changes.Count > 0 || target.Version != current.Version))
            {
                plan = await points.PlanAsync(stack, row0.Database, running.Rows, ct, wayBack: back);
                if (!plan.Any || byClick && noPoint) plan = null;
                else if (points.SpaceRefusal(plan) is { } space) return await Refused(Error.Conflict(space, "There is no room for the backup before the update."));
            }
            if (HasNoRoom()) return await Refused(Error.Conflict("no_space", "There is not enough free disk space."));
            if (_limits.TryTake("deploy", DeploysPerHour, TimeSpan.FromHours(1)) is { } wait0) return await Refused(Error.TooMany(wait0));      // only a deploy that really starts uses the hour's budget

            var who = new HistoryEntry(actor.Kind, actor.Id, actor.Chat, mode switch { Mode.Plain => "stack.update", Mode.Guarded => "stack.update_guarded", _ => "stack.rollback" }, stack, "version " + target.Version, "started");
            long line = 0;
            await InTxAsync(async tx => line = await history.AddAsync(tx, who, CancellationToken.None));
            if (rolled is not null) rolled.Noted = true;

            var jobId = NewJob();
            var state = _jobs[jobId] = new Job(stack, actor.Id, time.GetUtcNow());
            _last = jobId;
            state.Repeat = new Again(tool, mode, version, edit, dataPoint, byClick, update, wayBack, putBack, unlikeOk);
            if (drifted.JobLine is { } driftLine) state.Add(driftLine);
            var started = new DeployStarted(jobId, stack, target.Version, guard, changes);
            var images = rendered.Images!;
            var digests = running.Rows.Where(r => r.Service is not null && r.Fingerprints.Count > 0).GroupBy(r => r.Service!).ToDictionary(g => g.Key, g => g.First().Fingerprints[0]);

            async Task<Result<DeployStarted>> Fail(Error e, string? result = null)
            {
                await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, jobId, target.Version, null, result ?? e.Code));
                await InTxAsync(async tx => await history.SetResultAsync(tx, line, result ?? "failed:" + e.Code, CancellationToken.None));
                state.End("failed", (result ?? e.Code).Replace("failed:", ""), time.GetUtcNow());
                return e;
            }

            // the job begins with its pull: the status says so from the moment the deploy is accepted, not only once the job's task has been picked up by a thread
            state.Step("pull", StepState.Run);
            var run = RunJob(state, started, wait, ct, async (release, early) =>
            {
                var stop = lifetime.ApplicationStopping;
                // the files of the version, written before every call (0600), then pull and up
                var paths = files.Write(stack, target.Compose, target.Env);
                var pulled = databases.NotPulled.Count == 0
                    ? await compose.PullAsync(stack, paths.Compose, paths.Env, state.Pulled.Line, stop)
                    : await compose.PullServicesAsync(stack, paths.Compose, paths.Env, [.. images.Keys.Where(s => !databases.NotPulled.Contains(s)).Order(StringComparer.Ordinal)], stop);
                if (!pulled.Ok) { state.Step("pull", StepState.Failed); early(await Fail(ComposeFailure(pulled, target.Env, target.Compose))); return; }
                state.Step("pull", StepState.Done);
                // the pre-update point (decision 187): the data as it is now, before the new images start
                PointRow? madePoint = null;
                if (plan is not null)
                {
                    state.InsertStep("backup", "pull");
                    state.Step("backup", StepState.Run);
                    var (taken, why) = await points.TakeAsync(jobId, stack, current!.Version, target.Version, plan, state.Add, stop, wayBack: back);
                    if (taken is null)
                    {
                        state.Step("backup", StepState.Failed);
                        if (beforeUpdate is not null) await NameCopiesAsync(actor, state, stack, beforeUpdate);
                        early(await Fail(Error.Conflict(why ?? "backup_failed", why == "cold_copy_failed" ? "The data could neither be dumped nor copied, so nothing was changed." : "The backup before the update could not be made, so nothing was changed.")));
                        return;
                    }
                    state.Point = madePoint = taken;
                    state.Step("backup", StepState.Done);
                }
                // a person's (or a tool's) way back with data: the stack is stopped, the data of the point put back, and the files of this version start on it
                if (dataPoint is { } backTo)
                {
                    var nowKept = await points.DatabaseFoldersAsync(stop);               // asked before the containers are gone
                    var down = await compose.DownAsync(stack, paths.Compose, paths.Env, null, stop);
                    var old = down.Ok ? await points.GetAsync(backTo, stop) : null;
                    var put = old is null ? "point_gone" : await points.PutBackAsync(old, stack, paths, MayNameAsync, state.Add, stop, nowKept);
                    if (put != "ok")
                    {
                        state.Add("{\"data\": \"not_back\", \"stack\": \"stopped\"}");
                        if (old is not null) await NameCopiesAsync(actor, state, stack, old.Row);
                        await InTxAsync(async tx => await messages.QueueAsync(tx, eventTexts.DataBackFailed(stack), CancellationToken.None));
                        early(await Fail(Error.Conflict("data_failed", "The data could not be put back; the stack stays stopped."), "failed:data_failed"));
                        return;
                    }
                    state.BackAt = old!.Row.CreatedAt;
                }
                state.Step("up", StepState.Run);
                // the way back makes again only what differs from what runs now (decision 92); null (a file we cannot read) is all, as before
                var up = mode == Mode.Rollback
                    ? await WayBackUpAsync(stack, paths, current!, target, stop)
                    : await compose.UpAsync(stack, paths.Compose, paths.Env, false, null, stop);
                // the automatic way back that has the present state kept and the data from before the update goes on to the check even when `up` failed: that data goes back once there
                var onceMore = wayBack && beforeUpdate is not null && madePoint is not null;
                if (!up.Ok && !onceMore)
                {
                    state.Step("up", StepState.Failed);
                    if (beforeUpdate is not null) await NameCopiesAsync(actor, state, stack, beforeUpdate);
                    if (mode == Mode.Plain) { early(await Fail(ComposeFailure(up, target.Env, target.Compose))); return; }
                    // `up` may have changed some services: the old version is made again, as the guard does, so the stack is not left mixed
                    var undone = await WayBackUpAsync(stack, files.Write(stack, current!.Compose, current.Env), target, current, stop);
                    if (mode != Mode.Rollback) await notices.UpdateFailedAsync(stack, undone.Ok);
                    early(await Fail(ComposeFailure(up, target.Env, target.Compose), undone.Ok ? "rolled_back" : "rollback_failed"));
                    return;
                }
                state.Step("up", up.Ok ? StepState.Done : StepState.Failed);

                if (!guard)
                {
                    // `up` worked, so this is what runs now, whatever the wait says: the version is kept first
                    await InTxAsync(async tx => await Keep(tx, row0, target, current, digests));
                    state.Step("wait", StepState.Run);
                    var seen = up.Ok && await WaitUntilAsync(stack, images, stop);
                    var why = "not_running";
                    if (!seen && onceMore)
                    {
                        why = await DataBackOnceAsync(state, stack, paths, beforeUpdate!, () => WaitUntilAsync(stack, images, stop), stop);
                        seen = why == "ok";
                        if (why == "data_failed") await InTxAsync(async tx => await messages.QueueAsync(tx, eventTexts.DataBackFailed(stack), CancellationToken.None));
                    }
                    state.Step("wait", seen ? StepState.Done : StepState.Failed);
                    await InTxAsync(async tx => await history.SetResultAsync(tx, line, seen ? "ok" : "failed:" + why, CancellationToken.None));
                    if (!seen)
                    {
                        if (beforeUpdate is not null) await NameCopiesAsync(actor, state, stack, beforeUpdate);
                        await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, jobId, target.Version, null, why));
                        state.End("failed", why, time.GetUtcNow());
                        early(Error.Conflict(why, why == "data_failed" ? "The data could not be put back; the stack stays stopped." : "The containers did not run in time."));
                        return;
                    }
                    await NoteAsync(actor.Id, address, OkEvent, Detail(stack, jobId, target.Version, changes, unhealthyBefore));
                    state.End("ok", null, time.GetUtcNow());
                    early(started);
                    return;
                }

                _guards[stack] = jobId;
                await NoteAsync(actor.Id, address, AcceptedEvent, Detail(stack, jobId, target.Version, changes, null));
                state.Step("wait", StepState.Run);
                release();                                   // the guard's watch is no deploy: the next one of this stack is held back by <c>_guards</c> instead
                early(started);
                await GuardAsync(new Watching(jobId, state, actor, address, stack, row0, target, current!, images, running.Images!, digests, row!, line, mode == Mode.Rollback, madePoint, beforeUpdate, wayBack, back && !wayBack && dataPoint is null));
            }, async e =>
            {
                // a crash of the job: it ends failed with a line in the history, never "running"; the gate is freed by the caller of this
                var code = e is OperationCanceledException ? "cancelled" : "error";
                if (state.State == "running") await Fail(Error.Conflict("deploy_failed", "The deploy stopped."), "failed:" + code);
                _guards.TryRemove(new KeyValuePair<string, string>(stack, jobId));
            });
            handed = true;
            return await run;
        }
        finally { if (!handed) Leave(stack); }
    }

    /// <summary>
    /// Starts the task of a deploy job with the app's own lifetime (the caller's token never reaches it): <paramref name="body"/> does the work and says the early answer once (<c>early</c>); <paramref name="release"/> frees the gate (once; the end of the task does it
    /// too). A crash of the body goes to <paramref name="crashed"/>; the job never stays "running". Without <paramref name="wait"/> the answer is <paramref name="started"/> at once.
    /// </summary>
    private Task<Result<DeployStarted>> RunJob(Job state, DeployStarted started, bool wait, CancellationToken ct, Func<Action, Action<Result<DeployStarted>>, Task> body, Func<Exception, Task> crashed)
    {
        var answer = new TaskCompletionSource<Result<DeployStarted>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = 0;
        void Release() { if (Interlocked.Exchange(ref released, 1) == 0) Leave(state.Stack); }
        _ = Task.Run(async () =>
        {
            try { await body(Release, r => { Release(); answer.TrySetResult(r); }); }                // the work is done (or the guard's watch begins) when it answers: the gate is free for the caller's next deploy
            catch (Exception e)
            {
                log.LogError(e, "A deploy job failed");
                try { await crashed(e); } catch (Exception f) { log.LogError(f, "The end of a failed deploy job could not be written"); }
            }
            finally
            {
                if (state.State == "running") state.End("failed", "error", time.GetUtcNow());
                answer.TrySetResult(Error.Conflict("deploy_failed", "The deploy stopped."));
                Release();
                _ = machine.RefreshAsync(CancellationToken.None);
            }
        }, CancellationToken.None);
        return wait ? answer.Task.WaitAsync(ct) : Task.FromResult<Result<DeployStarted>>(started);
    }

    /// <summary>
    /// The way back (decision 92): from <paramref name="running"/> to <paramref name="back"/>, only the services that differ are made again. When the two versions cannot be compared (a file the small parser does not read) every container is made again, as the way back always did.
    /// </summary>
    private async Task<ComposeResult> WayBackUpAsync(string stack, StackPaths paths, StackVersion running, StackVersion back, CancellationToken ct)
    {
        if (ComposeDiff.ToRecreate(running.Compose, running.Env, back.Compose, back.Env) is not { } services) return await compose.UpAsync(stack, paths.Compose, paths.Env, true, null, ct);
        return await compose.UpAsync(stack, paths.Compose, paths.Env, await NameableAsync(stack, back.Compose, back.Env, services, ct), null, ct);
    }

    /// <summary>
    /// The services of <paramref name="services"/> that may be started by name. Compose starts a service that is named, behind a profile or not: a version that no longer passes the rules (saved before they saw every profile) names only what a
    /// plain `up` would start anyway.
    /// </summary>
    private async Task<IReadOnlyList<string>> NameableAsync(string stack, string composeText, string env, IReadOnlyList<string> services, CancellationToken ct)
    {
        if (services.Count == 0 || !composeText.Contains("profiles", StringComparison.Ordinal)) return services;
        var (check, images, error) = await CheckFileAsync(stack, composeText, env, ct, wayBack: true, kept: true);
        return error is null && check!.Ok ? services : [.. services.Where(s => images?.ContainsKey(s) == true)];
    }

    /// <summary>Whether the service of the version written to <paramref name="files"/> may be started by name (<see cref="NameableAsync"/>).</summary>
    public async Task<bool> MayNameAsync(string stack, StackPaths files, string service, CancellationToken ct) =>
        (await NameableAsync(stack, await File.ReadAllTextAsync(files.Compose, ct), await File.ReadAllTextAsync(files.Env, ct), [service], ct)).Count == 1;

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
        IReadOnlyDictionary<string, string> NewImages, IReadOnlyDictionary<string, string> OldImages, IReadOnlyDictionary<string, string> OldDigests, DeployHealth Health, long Line, bool WayBack, PointRow? Point = null, PointRow? Before = null, bool Automatic = false, bool LeaveData = false);

    /// <summary>
    /// The data from before the update, put back once on the automatic way back (decision 223): the version that is rolled out (<paramref name="paths"/>) is taken down, the point's data put back, and it is started again. <c>ok</c> when it is good then, <c>not_running</c> when it is not,
    /// <c>data_failed</c> when the data is half put back (nothing is started on it). No copy is removed.
    /// </summary>
    private async Task<string> DataBackOnceAsync(Job state, string stack, StackPaths paths, PointRow before, Func<Task<bool>> good, CancellationToken stop)
    {
        state.Add("{\"data\": \"from_before_the_update\"}");
        var nowKept = await points.DatabaseFoldersAsync(stop);
        var down = await compose.DownAsync(stack, paths.Compose, paths.Env, null, stop);
        var point = down.Ok ? await points.GetAsync(before.Id, stop) : null;
        var put = point is null ? "point_gone" : await points.PutBackAsync(point, stack, paths, MayNameAsync, state.Add, stop, nowKept);
        if (put is "volume_failed" or "db_failed") return "data_failed";
        if (put == "ok") state.BackAt = point!.Row.CreatedAt;
        var up = await compose.UpAsync(stack, paths.Compose, paths.Env, false, null, stop);
        return up.Ok && await good() && put == "ok" ? "ok" : "not_running";
    }

    /// <summary>A way back that did not work says which copies hold the data from before the update: in the job, on its page and in the history. Names of files only.</summary>
    private async Task NameCopiesAsync(Actor actor, Job state, string stack, PointRow before)
    {
        if (state.Kept is not null || await points.GetAsync(before.Id, CancellationToken.None) is not { } point) return;
        var names = point.Files.Select(f => f.Path).OfType<string>().Select(path => System.IO.Path.GetFileName(path)).ToList();
        if (names.Count == 0) return;
        var words = string.Join(", ", names);
        state.Kept = words;
        state.Add("{\"data\": \"kept_in\", \"files\": " + System.Text.Json.JsonSerializer.Serialize(names) + "}");
        await InTxAsync(async tx => await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.data_kept", stack, words.Length > 200 ? words[..200] : words, "ok"), CancellationToken.None));
    }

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
        var dataTold = false;                              // data_back_failed was sent: no second message about the same update
        try
        {
            if (await WatchAsync(w.Stack, w.NewImages, w.Health, w.WayBack ? timing.RollbackFirstGood : timing.FirstGood, stop))
            {
                w.State.Add("{\"guard\": \"ok\"}");
                await InTxAsync(async tx => await Keep(tx, w.Row, w.Target, w.Old, w.OldDigests));
                result = "ok";
            }
            else if (w.Automatic && w.Before is not null && w.Point is not null)
            {
                // the automatic way back that is not good: the data from before the update once, and the version that was left is not brought up again (decision 223)
                w.State.Add("{\"guard\": \"bad_way_back\", \"action\": \"data_back\"}");
                var paths = files.Write(w.Stack, w.Target.Compose, w.Target.Env);
                var once = await DataBackOnceAsync(w.State, w.Stack, paths, w.Before, () => WatchAsync(w.Stack, w.NewImages, w.Health, timing.RollbackFirstGood, stop), stop);
                if (once == "data_failed")
                {
                    await InTxAsync(async tx => await messages.QueueAsync(tx, eventTexts.DataBackFailed(w.Stack), CancellationToken.None));
                    dataTold = true;
                }
                else await InTxAsync(async tx => await Keep(tx, w.Row, w.Target, w.Old, w.OldDigests));          // it is what runs
                result = once == "ok" ? "ok" : "rollback_failed";
                if (once != "ok") await NameCopiesAsync(w.Actor, w.State, w.Stack, w.Before);
            }
            else
            {
                w.State.Add("{\"guard\": \"bad_update\", \"action\": \"way_back\"}");
                var back = files.Write(w.Stack, w.Old.Compose, w.Old.Env);
                var dataBack = true;
                if (w.Point is { } made && !w.LeaveData)          // a person's or a tool's step back without data: none is put back here either (decision 223)
                {
                    // decision 187: with data. The new version is stopped, the data of the point put back, and then the old version starts
                    var newFiles = files.Write(w.Stack, w.Target.Compose, w.Target.Env);
                    var nowKept = await points.DatabaseFoldersAsync(stop);               // the database folders of the version that is left, asked before its containers are gone
                    var down = await compose.DownAsync(w.Stack, newFiles.Compose, newFiles.Env, null, stop);
                    back = files.Write(w.Stack, w.Old.Compose, w.Old.Env);
                    var point = down.Ok ? await points.GetAsync(made.Id, stop) : null;
                    var put = point is null ? "point_gone" : await points.PutBackAsync(point, w.Stack, back, MayNameAsync, w.State.Add, stop, nowKept);
                    if (put != "ok")
                    {
                        dataBack = false;
                        w.State.Add("{\"guard\": \"rollback_failed\", \"step\": \"data\", \"stack\": \"stopped\"}");
                        await InTxAsync(async tx => await messages.QueueAsync(tx, eventTexts.DataBackFailed(w.Stack), CancellationToken.None));
                        dataTold = true;
                        notices.Mark(w.Stack);
                        result = "rollback_failed";
                    }
                    else w.State.BackAt = point!.Row.CreatedAt;
                }
                var up = dataBack ? await WayBackUpAsync(w.Stack, back, w.Target, w.Old, stop) : null;
                if (up is null) { }
                else if (!up.Ok) { w.State.Add("{\"guard\": \"rollback_failed\", \"step\": \"compose\"}"); result = "rollback_failed"; }
                else if (await WatchAsync(w.Stack, w.OldImages, w.Health, timing.BackWait, stop)) { w.State.Add("{\"guard\": \"rolled_back\"}"); result = "rolled_back"; }
                else { w.State.Add("{\"guard\": \"rollback_failed\", \"step\": \"health\"}"); result = "rollback_failed"; }
                // a step back that did not work names where the data from before the update is
                if (w.Before is not null) await NameCopiesAsync(w.Actor, w.State, w.Stack, w.Before);
                else if (result == "rollback_failed" && w.Point is not null) await NameCopiesAsync(w.Actor, w.State, w.Stack, w.Point);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { w.State.End("guard_error", "cancelled", time.GetUtcNow()); _guards.TryRemove(new KeyValuePair<string, string>(w.Stack, w.Id)); return; }
        catch (Exception e)
        {
            log.LogError(e, "The guard of a deploy failed");
            w.State.Add("{\"guard\": \"guard_error\"}");
        }
        if (result != "ok" && !w.WayBack && !dataTold) await notices.UpdateFailedAsync(w.Stack, result == "rolled_back");
        try
        {
            await InTxAsync(async tx => await history.SetResultAsync(tx, w.Line, result, CancellationToken.None));
            if (result == "rolled_back") _nextGuarded[w.Stack] = time.GetUtcNow() + AfterWayBack;
            await NoteAsync(w.Actor.Id, w.Address, result switch { "ok" => OkEvent, "rolled_back" => RolledBackEvent, "rollback_failed" => RollbackFailedEvent, _ => FailedEvent }, Detail(w.Stack, w.Id, w.Target.Version, null, result));
        }
        catch (Exception e) { log.LogError(e, "The result of a guard could not be written"); }
        finally
        {
            w.State.End(result, result == "ok" ? null : result, time.GetUtcNow());
            _guards.TryRemove(new KeyValuePair<string, string>(w.Stack, w.Id));
            _ = machine.RefreshAsync(CancellationToken.None);
        }
    }

    /// <summary>How a deploy stands: <c>running</c> and then <c>ok</c> or <c>failed</c> (a plain one; the code says why), for a guarded one <c>ok</c>, <c>rolled_back</c>, <c>rollback_failed</c> or <c>guard_error</c> (<c>failed</c> when the pull or <c>up</c> did not work), with the steps (pull, up, wait: <c>wait</c>, <c>running</c>, <c>done</c>, <c>failed</c>) and the lines of the watch. Without a job id, the last job started here.</summary>
    /// <summary>How far the running deploy of a stack is, 0 to 1 (the pull weighs most); null when none runs.</summary>
    public double? ProgressOf(string stack)
    {
        if (_jobs.Values.FirstOrDefault(j => j.Stack == stack && j.State == "running") is not { } job) return null;
        var steps = job.Steps();
        bool Done(string key) => steps.Any(s => s.Key == key && s.State == StepState.Done);
        return Done("wait") ? 1 : Done("up") ? 0.85 : Done("pull") ? 0.7 : 0.7 * job.Pulled.Value;
    }

    public Result<DeployState> Status(string? job)
    {
        job ??= _last;
        if (job is null || !JobPattern().IsMatch(job) || !_jobs.TryGetValue(job, out var state)) return Error.NotFound();
        return new DeployState(job, state.Stack, state.State, state.Lines(20), [.. state.Steps().Select(x => new DeployStep(x.Key, x.State switch { StepState.Run => "running", StepState.Done => "done", StepState.Failed => "failed", StepState.Skipped => "skipped", _ => "wait" }))], state.Code);
    }

    /// <summary>A deploy job as the page of an action shows it (a click on update or on a save leads to <c>/actions/{id}</c>); null when there is no such job.</summary>
    public ActionView? View(string id)
    {
        if (!JobPattern().IsMatch(id) || !_jobs.TryGetValue(id, out var j)) return null;
        var state = j.State;
        var outcome = state == "running" ? null : state == "ok" ? "ok" : j.Code ?? "failed";
        return new ActionView(id, "project", "update", j.Stack, j.Person, [], [.. j.Steps().Select(x => new StepView(x.Key, x.State, ""))], [], j.Started, j.Finished, outcome) { PointAt = j.Point?.CreatedAt, BackAt = j.BackAt, Kept = j.Kept, WithoutBackup = CanContinue(j) };
    }

    /// <summary>Whether a finished job may be started again without its backup: a person's roll-out whose point failed (<c>backup_failed</c>, or <c>cold_copy_failed</c> of a way back) and that was not continued yet. A tool's job never offers it.</summary>
    private static bool CanContinue(Job j) => j.State == "failed" && j.Code is "backup_failed" or "cold_copy_failed" && j.Repeat is { ByClick: true } && !j.Continued;

    /// <summary>
    /// "Go on without a backup" (decision 189) after a roll-out ended with <c>backup_failed</c>: the same stack, version, mode and way (an edit, a way back with data) are started again with no point. Only for a job of a person (a tool's <c>backup_failed</c> stays
    /// a failure); the caller is a person's click or, since decision 205, the tool continue_without_backup, which is Dangerous (the owner approves each call). A job is continued once.
    /// </summary>
    public async Task<Result<DeployStarted>> ContinueWithoutBackupAsync(Actor actor, string? address, string id, bool byClick, CancellationToken ct)
    {
        if (!JobPattern().IsMatch(id) || !_jobs.TryGetValue(id, out var j)) return Error.NotFound();
        if (!CanContinue(j)) return Error.Conflict("not_continuable", "This job cannot go on without a backup.");
        var r = j.Repeat!;
        var started = await RunAsync(actor, address, j.Stack, r.Tool, r.Mode, r.Version, true, ct, edit: r.Edit, dataPoint: r.DataPoint, noPoint: true, update: r.Update, wayBack: r.WayBack, putBack: r.PutBack, unlikeOk: r.UnlikeOk);
        if (started.Ok) j.Continued = true;
        return started;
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

    /// <summary>
    /// Starts, stops or restarts every container of a stack as a job (decision 202), for a tool: the job is the one the page's button makes, with the id of its job as the answer. A core stack, a protected name and the app itself are refused at once
    /// (<c>protected</c>, as a tool is refused on a container), a name that is no stack name is invalid, a stack nothing of which is shown is not found.
    /// </summary>
    public async Task<(string? Id, Error? Error)> StackActionAsync(Actor actor, string? address, string verb, string stack, CancellationToken ct)
    {
        if (!StackNames.IsValid(stack)) return (null, Error.Invalid("invalid", "That is not a stack name."));
        var view = machine.Current;
        if (Guard.StandingOfStack(Protected, stack) != Standing.Other || Protection.Covers(docker.Shielded(view), stack, stack)) return (null, GuardError("protected"));
        if (await docker.RefusalAsync("project", verb, stack, Asker.Tool, ct) is { } refused) return (null, GuardError(refused));
        if (_limits.TryTake("container", ContainerCallsPerHour, TimeSpan.FromHours(1)) is { } wait) return (null, Error.TooMany(wait));
        var (id, code) = await actions.StartAsync(actor, address, new JobSpec("project", verb, stack), ct);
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
