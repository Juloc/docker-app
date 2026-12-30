using Base.Core;
using DockerApp.Actions;
using DockerApp.Adopt;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

/// <summary>
/// The stacks without a take-over (decisions 101, 102): the list of every Compose project of the machine, merged with the stacks the app keeps, and how far the app reaches each (<see cref="StackReach"/>); and pull, update and down for a stack that
/// is kept (from the app's file), one that is not kept but whose files the app reads where they are (<see cref="StackReach.InPlace"/>: <c>docker compose</c> on those files, read only) or one that only the engine reaches (pull the images, stop and
/// remove the containers by the engine's calls; an update is refused, <c>file_unreachable</c>). Who may do what is the <see cref="Guard"/>'s (decision 100); a question of the guard (<c>confirm_core</c>, <c>confirm_down</c>) comes back as an error with that
/// code, and the caller asks again with <c>confirmed</c>. History lines, security lines and the one-at-a-time rule are those of the other deploys.
/// </summary>
public sealed partial class DeployDesk
{
    public const int MaxStacks = DockerAccess.MaxContainers;

    // ---- the list

    /// <summary>Every Compose project of the machine merged with the stacks the app keeps: name, kind, kept or not, state, how many run, the files it was started with and how far the app reaches it. At most <see cref="MaxStacks"/>.</summary>
    public async Task<Result<StackList>> ListAsync(IReadOnlyList<StackRow> rows, CancellationToken ct)
    {
        if (_limits.TryTake("list", ListsPerMinute, TimeSpan.FromMinutes(1)) is { } wait) return Error.TooMany(wait);
        var found = await docker.ProjectsAsync(ct);
        if (!found.Ok) return Error.Conflict("deploy_failed", "Docker cannot be asked now.");
        var withHealth = Health().Keys.ToHashSet();
        var view = machine.Current;
        var kept = rows.ToDictionary(r => r.Name, StringComparer.Ordinal);
        var live = found.Value!.ToDictionary(p => p.Name, StringComparer.Ordinal);
        var items = new List<StackSummary>();
        foreach (var name in kept.Keys.Concat(live.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(MaxStacks))
        {
            kept.TryGetValue(name, out var row);
            live.TryGetValue(name, out var project);
            var kind = row?.Kind ?? StackReach.KindOf(name, Protected, project?.FamilyLabel ?? false);
            // (decision 247) a container that ran to its end as the stack asks is not one that is missing
            var finished = StackMath.Find(view, name)?.Containers.Where(x => x.Finished).Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
            var (running, total) = (project?.Containers.Count(c => c.Running) ?? 0, project?.Containers.Count(c => c.Running || finished?.Contains(c.Name) != true) ?? 0);
            var healthy = StackMath.Find(view, name)?.Containers.All(x => x.Fine) ?? false;
            items.Add(new StackSummary(name, kind, Protected.Contains(name) || kind == "core", withHealth.Contains(name), row?.CurrentVersion, total, healthy,
                row is not null, StackReach.StateOf(running, total), running, total, [.. (project?.ConfigFiles ?? []).Take(10).Select(f => Safe(f, 200))], ReachOf(row is not null, project)));
        }
        return new StackList(items);
    }

    /// <summary>How far the app reaches a project (<see cref="StackReach"/>); in place only when every file and the folder are also really there under their root.</summary>
    private string ReachOf(bool kept, FoundProject? project)
    {
        if (kept) return StackReach.Kept;
        if (project is null) return StackReach.EngineOnly;
        return StackReach.Of(false, import.Roots, project.ConfigFiles, project.WorkingDir) == StackReach.InPlace && project.ConfigFiles.Append(project.WorkingDir!).All(import.Reachable)
            ? StackReach.InPlace : StackReach.EngineOnly;
    }

    private static ComposeCli.InPlace Where(FoundProject p) => new([.. p.ConfigFiles.Select(f => ImportPaths.Clean(f)!)], ImportPaths.Clean(p.WorkingDir)!);

    private static Error GuardError(string code) => code switch
    {
        "self_update_by_core_program" => Error.Conflict(code, "The docker app cannot replace itself while it runs."),
        "self_stop" => Error.Conflict(code, "The docker app itself can be restarted, not stopped, taken down or paused."),
        "self_unknown" => Error.Conflict(code, "The app cannot tell which container is its own, so it changes nothing."),
        _ => Error.Conflict("protected", "This stack is protected: no tool changes it."),
    };

    private static readonly Error Unreachable = Error.Conflict("file_unreachable", "The file of this stack is outside the reach of the app: take the stack over, or mount its folder.");

    // ---- judging a call

    private sealed record Judged(StackRow? Row, FoundProject? Project, string Reach);

    /// <summary>What a call on a stack meets before anything runs: a name that is no stack name, nothing of that name (neither kept nor on the machine), the guard's answer, and the reach.</summary>
    private async Task<(Judged? Judged, Error? Error)> JudgeAsync(string stack, string verb, Asker by, CancellationToken ct)
    {
        if (!StackNames.IsValid(stack)) return (null, Error.Invalid("invalid", "That is not a stack name."));
        if (!by.Person && Guard.StandingOfStack(Protected, stack) != Standing.Other) return (null, GuardError("protected"));      // a tool never touches a protected name, before anything is asked
        StackRow? row;
        await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, stack, ct);
        var projects = await docker.ProjectsAsync(ct);
        if (!projects.Ok) return (null, Error.Conflict("deploy_failed", "Docker cannot be asked now."));
        var project = projects.Value!.FirstOrDefault(p => p.Name == stack);
        if (row is null && project is null) return (null, Error.NotFound());
        if (await docker.OwnNamesAsync(ct) is not { } own) return (null, GuardError("self_unknown"));
        var standing = own.Contains(stack) ? Standing.Self : Guard.StandingOfStack(Protected, stack);
        if (standing == Standing.Other && row?.Kind == "core") standing = Standing.Core;
        var reach = ReachOf(row is not null, project);
        if (Guard.Refusal(standing, verb, by) is { } code) return (null, GuardError(code));
        return (new Judged(row, project, reach), null);
    }

    // ---- pull and down

    /// <summary>Fetches the images of a stack again. A kept stack from the app's file, one in reach from its files where they are, any other by the engine (each image of its containers).</summary>
    public Task<Result<StackDone>> PullAsync(Actor actor, string? address, string stack, bool byPerson, CancellationToken ct) =>
        StackCallAsync(actor, address, stack, "pull", byPerson, false, ct);

    /// <summary>Takes a stack down (its containers stop and are removed; volumes and networks of the file stay as Compose leaves them). A person's click is the yes (decision 165): <paramref name="confirmed"/> is not read.</summary>
    public Task<Result<StackDone>> DownAsync(Actor actor, string? address, string stack, bool byPerson, bool confirmed, CancellationToken ct) =>
        StackCallAsync(actor, address, stack, "down", byPerson, confirmed, ct);

    private async Task<Result<StackDone>> StackCallAsync(Actor actor, string? address, string stack, string verb, bool byPerson, bool confirmed, CancellationToken ct)
    {
        var by = new Asker(byPerson, byPerson && confirmed);
        var (judged, error) = await JudgeAsync(stack, verb, by, ct);
        if (error is not null) return error;
        if (Enter(stack) is { } locked) return locked;
        try
        {
            if (GuardWatches(stack)) return Error.Conflict("deploy_busy", "A guard is watching a deploy.");      // its files and containers are the guard's until it has its result (a down would be "put back" by it)
            if (!byPerson && TakeBudget() is { } over) return over;
            if (!await NoteAsync(actor.Id, address, StartEvent, verb + "_stack " + stack + " " + judged!.Reach)) return Error.Conflict("deploy_audit", "The note of this deploy could not be written, so it did not start.");
            long line = 0;
            var entry = new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack." + verb, stack, judged.Reach, "started");
            await InTxAsync(async tx => line = await history.AddAsync(tx, entry, CancellationToken.None));
            var (code, count) = await RunCallAsync(actor, judged, stack, verb, by, ct);
            await InTxAsync(async tx => await history.SetResultAsync(tx, line, code == "ok" ? "ok" : "failed:" + code, CancellationToken.None));
            await NoteAsync(actor.Id, address, code == "ok" ? OkEvent : FailedEvent, Detail(stack, null, null, null, verb + " " + judged.Reach + " = " + code));
            _ = machine.RefreshAsync(CancellationToken.None);
            return code == "ok" ? new StackDone(stack, verb, judged.Reach, count) : CallError(code);
        }
        finally { Leave(stack); }
    }

    /// <summary>One start against the hourly budget of the tools (<see cref="DeploysPerHour"/>, decision 164): the answer is the refusal (<c>rate_limited</c> with the seconds to wait) or null. A person's click never takes one.</summary>
    public Error? TakeBudget() => _limits.TryTake("deploy", DeploysPerHour, TimeSpan.FromHours(1)) is { } wait ? Error.TooMany(wait) : null;

    private static Error CallError(string code) => code switch
    {
        "unavailable" => Error.Conflict("compose_unavailable", "Docker Compose cannot be run."),
        "busy" => Error.Conflict("action_busy", "Docker is busy. Try again."),
        "protected" or "self_stop" or "self_unknown" => GuardError(code),
        _ => Error.Conflict("tool_failed", "A step of the call failed."),
    };

    private async Task<(string Code, int Count)> RunCallAsync(Actor actor, Judged j, string stack, string verb, Asker by, CancellationToken ct)
    {
        try
        {
            if (j.Reach == StackReach.Kept)
            {
                StackVersion? version = null;
                await drift.CheckAsync(actor, stack, ct);                    // (decision 213) else a later start, or the undo of a down, brings an older image back
                await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct)) version = j.Row!.CurrentVersion is { } cv ? await stacks.VersionAsync(tx, j.Row.Id, cv, ct) : null;
                if (version is null) return ("no_baseline", 0);
                var paths = files.Write(stack, version.Compose, version.Env);
                var done = verb == "pull" ? await compose.PullAsync(stack, paths.Compose, paths.Env, null, ct) : await compose.DownAsync(stack, paths.Compose, paths.Env, null, ct);
                return (done.Ok ? "ok" : done.Code, 1);
            }
            if (j.Reach == StackReach.InPlace)
            {
                var done = verb == "pull" ? await compose.PullAsync(stack, Where(j.Project!), null, ct) : await compose.DownAsync(stack, Where(j.Project!), null, ct);
                return (done.Ok ? "ok" : done.Code, j.Project!.Containers.Count);
            }
            return verb == "pull" ? await EnginePullAsync(stack, ct) : await EngineDownAsync(stack, by, ct);
        }
        catch (OperationCanceledException) { return ("cancelled", 0); }
    }

    /// <summary>The tag to pull for an image reference of a container: nothing for one that is fixed by its fingerprint (<c>@sha256:</c>), <c>latest</c> when the reference has no tag.</summary>
    public static (string Reference, string ShortId)? PullTarget(string? image)
    {
        if (string.IsNullOrEmpty(image) || image.Contains('@')) return null;
        var reference = DockerAccess.SplitTag(image) is not null ? image : image.LastIndexOf(':') < image.LastIndexOf('/') || !image.Contains(':') ? image + ":latest" : null;
        return reference is null ? null : (reference, reference.Length > 12 ? reference[..12] : reference);
    }

    private async Task<(string Code, int Count)> EnginePullAsync(string stack, CancellationToken ct)
    {
        var running = await RunningAsync(stack, ct);
        if (running.Error is not null) return ("failed", 0);
        var pulls = running.Rows.Select(r => PullTarget(r.Image)).OfType<(string Reference, string ShortId)>().DistinctBy(t => t.Reference).ToList();
        var failed = 0;
        foreach (var (reference, shortId) in pulls)
        {
            var reply = await docker.PullImageAsync(reference, shortId, _ => { }, ct);
            if (!reply.Ok) { if (reply.Code == "cancelled") throw new OperationCanceledException(); failed++; }
        }
        return (failed == 0 ? "ok" : "failed", pulls.Count);
    }

    private async Task<(string Code, int Count)> EngineDownAsync(string stack, Asker by, CancellationToken ct)
    {
        var running = await RunningAsync(stack, ct);
        if (running.Error is not null) return ("failed", 0);
        var stopped = await docker.ActAsync("project", "stop", stack, _ => { }, ct, by);
        if (!stopped.Ok) return (stopped.Code, 0);
        var removed = 0;
        foreach (var row in running.Rows)
        {
            var gone = await docker.RemoveContainerAsync(row.Name, _ => { }, ct, by);
            if (!gone.Ok && gone.Code != "not_found") return (gone.Code, removed);
            removed++;
        }
        return ("ok", removed);
    }

    // ---- the update without a take-over

    private async Task<bool> IsKeptAsync(string stack, CancellationToken ct)
    {
        await using var tx = await Base.Data.SqlTx.BeginAsync(db, ct);
        return await stacks.FindAsync(tx, stack, ct) is not null;
    }

    /// <summary>
    /// The update of a stack the app does not keep. In reach (<see cref="StackReach.InPlace"/>): the files are rendered where they are, checked by <see cref="ComposeCheck"/> (a refusal ends it with the check's codes), then <c>pull</c> and <c>up -d</c> in place,
    /// and the app waits until the containers run. Out of reach: <c>file_unreachable</c>. The app's own stack stays the core program's (<c>self_update_by_core_program</c>).
    /// </summary>
    private async Task<Result<DeployStarted>> UpdateUnkeptAsync(Actor actor, string? address, string stack, bool byPerson, bool confirmed, CancellationToken ct, bool wait = false)
    {
        var by = new Asker(byPerson, byPerson && confirmed);
        var (judged, error) = await JudgeAsync(stack, "update", by, ct);
        if (error is not null) return error;
        if (judged!.Reach != StackReach.InPlace) return Unreachable;
        if (Enter(stack) is { } locked) return locked;
        var handed = false;                                  // the job's task releases the stack's lock from then on (decision 159)
        try
        {
            if (GuardWatches(stack)) return Error.Conflict("deploy_busy", "A guard is watching a deploy.");
            if (!await NoteAsync(actor.Id, address, StartEvent, "update_stack " + stack + " " + judged.Reach)) return Error.Conflict("deploy_audit", "The note of this deploy could not be written, so it did not start.");
            async Task<Result<DeployStarted>> Refused(Error e)
            {
                await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, null, null, null, e.Code));
                return e;
            }

            var where = Where(judged.Project!);
            var rendered = await RenderInPlaceAsync(stack, where, ct);
            if (rendered.Error is { } bad) return await Refused(bad);
            var running = await RunningAsync(stack, ct);
            if (running.Error is { } docked) return await Refused(docked);
            var changes = Differences(rendered.Images!, running.Images!);
            // (decision 221) the same wall for a stack that is updated where its files are: the containers say what is there now
            var databases = await LookAtDatabasesAsync(stack, rendered.Images!, null, running.Rows, null, null, false, false, ct);
            if (databases.Moved is not null) return await Refused(DatabaseMajor);
            if (HasNoRoom()) return await Refused(Error.Conflict("no_space", "There is not enough free disk space."));
            if (_limits.TryTake("deploy", DeploysPerHour, TimeSpan.FromHours(1)) is { } wait0) return await Refused(Error.TooMany(wait0));      // only a deploy that really starts uses the hour's budget
            long line = 0;
            var entry = new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.update", stack, judged.Reach, "started");
            await InTxAsync(async tx => line = await history.AddAsync(tx, entry, CancellationToken.None));

            var jobId = NewJob();
            var state = _jobs[jobId] = new Job(stack, actor.Id, time.GetUtcNow());
            _last = jobId;
            var started = new DeployStarted(jobId, stack, 0, false, changes);
            async Task<Result<DeployStarted>> Fail(Error e, string? result = null)
            {
                await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, jobId, null, null, result ?? e.Code));
                await InTxAsync(async tx => await history.SetResultAsync(tx, line, result ?? "failed:" + e.Code, CancellationToken.None));
                state.End("failed", (result ?? e.Code).Replace("failed:", ""), time.GetUtcNow());
                return e;
            }

            var run = RunJob(state, started, wait, ct, async (release, early) =>
            {
                var stop = lifetime.ApplicationStopping;
                state.Step("pull", StepState.Run);
                var pulled = databases.NotPulled.Count == 0 ? await compose.PullAsync(stack, where, null, stop)
                    : await compose.PullServicesAsync(stack, where, [.. rendered.Images!.Keys.Where(s => !databases.NotPulled.Contains(s)).Order(StringComparer.Ordinal)], stop);
                if (!pulled.Ok) { state.Step("pull", StepState.Failed); early(await Fail(ComposeFailure(pulled))); return; }
                state.Step("pull", StepState.Done);
                state.Step("up", StepState.Run);
                var up = await compose.UpAsync(stack, where, null, stop);
                if (!up.Ok) { state.Step("up", StepState.Failed); early(await Fail(ComposeFailure(up))); return; }
                state.Step("up", StepState.Done);
                state.Step("wait", StepState.Run);
                var seen = await WaitUntilAsync(stack, rendered.Images!, stop);
                state.Step("wait", seen ? StepState.Done : StepState.Failed);
                await InTxAsync(async tx => await history.SetResultAsync(tx, line, seen ? "ok" : "failed:not_running", CancellationToken.None));
                if (!seen)
                {
                    await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, jobId, null, null, "not_running"));
                    state.End("failed", "not_running", time.GetUtcNow());
                    early(Error.Conflict("not_running", "The containers did not run in time."));
                    return;
                }
                await NoteAsync(actor.Id, address, OkEvent, Detail(stack, jobId, null, changes, null));
                state.End("ok", null, time.GetUtcNow());
                early(started);
            }, async e =>
            {
                if (state.State == "running") await Fail(Error.Conflict("deploy_failed", "The deploy stopped."), "failed:" + (e is OperationCanceledException ? "cancelled" : "error"));
            });
            handed = true;
            return await run;
        }
        finally { if (!handed) Leave(stack); }
    }

    /// <summary>Looks at the files of a project where they are: their words as written, then, when none of them refuses them, the file as Compose renders it, checked by <see cref="ComposeCheck"/> with the stack's exceptions. Refusals end it with their codes (<c>unsafe_compose</c>).</summary>
    private async Task<(IReadOnlyDictionary<string, string>? Images, Error? Error)> RenderInPlaceAsync(string stack, ComposeCli.InPlace where, CancellationToken ct)
    {
        var words = new List<Finding>();
        foreach (var path in where.Files)
        {
            var read = import.Read(path, NewVersion.MaxCompose);
            if (!read.Ok) return (null, Unreachable);
            words.AddRange(ComposeCheck.Source(read.Text!));
        }
        if (words.Count > 0) return (null, Unsafe(words));
        var config = await compose.ConfigAsync(stack, where, ct);
        if (config.Code is "unavailable" or "timeout") return (null, ComposeFailure(config));
        if (!config.Ok) return (null, Error.Conflict("compose_unreadable", "Docker Compose cannot read the file."));
        IReadOnlyList<StackException> grants; IReadOnlyList<string> own; var netShared = false;
        await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct)) { grants = await exceptions.GrantsAsync(tx, stack, ct); own = await stacks.OwnNetworksAsync(tx, stack, ct); netShared = await stacks.SharedDbAsync(tx, stack, ct); }
        try
        {
            if (await CheckOnMachineAsync(stack, config.Output, ComposeContext.For(stack, Protected, grants, own, netShared ? dbNetwork.Name : null), ct) is not { } check) return (null, DockerSilent);
            if (!check.Ok) return (null, Unsafe(check.Refusals));
            // (decision 246) the same wall where the files are the project's own
            return SideFiles.Missing(SideFiles.Needed(config.Output, where.Directory), where.Directory) is [var need, ..] ? (null, SideMissing(need.Name)) : (ComposeCheck.Images(config.Output), null);
        }
        catch (System.Text.Json.JsonException) { return (null, Error.Conflict("compose_unreadable", "Docker Compose cannot read the file.")); }
    }

    // ---- forgetting a kept stack (decision 104)

    /// <summary>
    /// Forgets a KEPT stack whose project has no container left: its row and versions and its folder of files go; the history lines stay and a line <c>stack.forget</c> is added. Refused while any container of the project exists
    /// (<c>has_containers</c>), for the app's own stack (<c>self_stop</c>), for a stack that is not kept (not found). A tool may forget a stack too (decision 167) but never a core one (<c>protected</c>) and it counts against the deploy budget.
    /// </summary>
    public async Task<Result<StackDone>> ForgetAsync(Actor actor, string? address, string stack, bool byPerson, bool confirmed, CancellationToken ct)
    {
        if (!StackNames.IsValid(stack)) return Error.Invalid("invalid", "That is not a stack name.");
        StackRow? row;
        await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, stack, ct);
        if (row is null) return Error.NotFound();
        return await DropKeptAsync(actor, address, row, confirmed, null, ct, byPerson: byPerson);
    }

    /// <summary>
    /// A person's install of an app whose kept row has no container left (a leftover) takes the row's place: the same drop as a forget (<see cref="DropKeptAsync"/>), but for the app itself and for any core or protected stack
    /// it is refused outright (<c>self_stop</c>, <c>protected</c>), whatever is confirmed. Nothing of the volumes is touched. A row that is gone already is not an error.
    /// </summary>
    public async Task<Result<StackDone>> ReplaceLeftoverAsync(Actor actor, string? address, string stack, bool dryRun, CancellationToken ct)
    {
        if (!StackNames.IsValid(stack)) return Error.Invalid("invalid", "That is not a stack name.");
        StackRow? row;
        await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, stack, ct);
        if (row is null) return new StackDone(stack, "forget", StackReach.Kept, 0);
        return await DropKeptAsync(actor, address, row, true, "replaced by an install", ct, dryRun, installing: true);
    }

    private async Task<Result<StackDone>> DropKeptAsync(Actor actor, string? address, StackRow row, bool confirmed, string? replacedBy, CancellationToken ct, bool dryRun = false, bool installing = false, bool byPerson = true)
    {
        var stack = row.Name;
        if (await docker.OwnNamesAsync(ct) is not { } own) return GuardError("self_unknown");
        var standing = own.Contains(stack) ? Standing.Self : Guard.StandingOfStack(Protected, stack);
        if (standing == Standing.Other && row.Kind == "core") standing = Standing.Core;
        if (installing && standing != Standing.Other) return GuardError(standing == Standing.Self ? "self_stop" : "protected");
        if (Guard.Refusal(standing, "forget", new Asker(byPerson, byPerson && confirmed)) is { } code) return GuardError(code);
        var projects = await docker.ProjectsAsync(ct);
        if (!projects.Ok) return Error.Conflict("deploy_failed", "Docker cannot be asked now.");
        if (projects.Value!.Any(p => p.Name == stack && p.Containers.Count > 0)) return Error.Conflict("has_containers", "This stack still has containers: take it down first.");
        if (dryRun) return new StackDone(stack, "forget", StackReach.Kept, 0);
        if (Enter(stack) is { } locked) return locked;
        try
        {
            if (GuardWatches(stack)) return Error.Conflict("deploy_busy", "A guard is watching a deploy.");
            if (!byPerson && TakeBudget() is { } over) return over;
            if (!await NoteAsync(actor.Id, address, StartEvent, "forget_stack " + stack)) return Error.Conflict("deploy_audit", "The note of this deploy could not be written, so it did not start.");
            await InTxAsync(async tx =>
            {
                await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.forget", stack, replacedBy is not null ? replacedBy : row.CurrentVersion is { } v ? "version " + v : null, "ok"), CancellationToken.None);
                await stacks.DeleteAsync(tx, row.Id, CancellationToken.None);
            });
            try { files.Remove(stack); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("The folder of a forgotten stack could not be removed: {Reason}", e.GetType().Name); }
            await NoteAsync(actor.Id, address, OkEvent, Detail(stack, null, null, null, "forget"));
            _ = machine.RefreshAsync(CancellationToken.None);
            return new StackDone(stack, "forget", StackReach.Kept, 0);
        }
        finally { Leave(stack); }
    }
}
