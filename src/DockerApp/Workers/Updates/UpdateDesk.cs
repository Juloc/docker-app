using Base.Core;
using DockerApp.Actions;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Base.Data;
using Npgsql;
using DockerApp.Copies;
using DockerApp.Deploy;
using DockerApp.History;
using DockerApp.Install;

namespace DockerApp.Updates;

/// <summary>How one stack's update ended: <c>ok</c>, or a fixed code. <c>Transient</c> says nothing was done and nothing is wrong with the new version (the window tries again at its next look); <c>From</c> and <c>To</c> are the words of the change.</summary>
public sealed record UpdateOutcome(string Code, string From = "", string To = "", bool Transient = false)
{
    public bool Ok => Code == "ok";
}

/// <summary>
/// One stack's update, from the copy to the way back (slice 6, decision 74; decisions 52, 60, 66): the images of the candidates that may run are written into the stack's Compose file as the next version (the text is changed only where an image is written,
/// <see cref="ComposeModel"/>), then <list type="number">
/// <item>a copy of every named volume of the stack, in the backup folder, for the days the setting says (<see cref="StorageDesk"/>); a stack with a database image is stopped for it and started again (a copy of a running database is not a consistent copy,
/// and the app has no dump of its own, so the copy of the stopped volume is the dump); no copy, no update;</item>
/// <item>the guarded update of <see cref="DeployDesk"/> (check the file, pull, up, watch the health through the proxy, take the old version back by itself when it is not good) for a stack with a health row, else the plain one that waits until the containers run and, when
/// they do not, puts the old version back as a new version;</item>
/// <item>the lines of the history (a line for each copy, the lines of the deploy, one line for the whole: <c>update.run</c>) and, on a failure that is not transient, a mark that the window does not try the same target again for three days.</item></list>
/// Core stacks are never updated here: <see cref="UpdateRunner"/> asks the core program for them. Steps are told to the caller (the page of the run).
/// </summary>
public sealed class UpdateDesk(DeployDesk deploy, StackStore stacks, StorageDesk storage, DockerAccess docker, JobHistory jobHistory, UpdateStore store, UpdateScanner scanner, NpgsqlDataSource db, GuardTiming timing, DriftDesk drift, TimeProvider time, ILogger<UpdateDesk> log, Events.Notices notices, CatalogFile catalog)
{
    public static readonly Actor Window = new("window", "update window", null);

    /// <summary>The candidates of a stack that this kind of run may apply (a person may also take a major version, the window never does; nobody takes one that still has days to wait).</summary>
    public static IReadOnlyList<UpdateCandidate> Applicable(IEnumerable<UpdateCandidate> all, string stack, bool window) =>
        [.. all.Where(c => c.Stack == stack && c.Rewritable && !c.Core && c.MayRunFrom is null && (!window || c is { Major: false, AutoUpdate: true }))];

    /// <summary>
    /// Skips what is offered to a stack now, a new major version and a database's too, or shows it again (<paramref name="undo"/>): decision 257. A line of the history for both. False when there is nothing to skip.
    /// </summary>
    public async Task<bool> SkipAsync(Actor actor, string stack, bool undo, CancellationToken ct)
    {
        var offered = scanner.Current.Candidates.Where(c => c.Stack == stack && c.IsUpdate && !c.Core).ToList();
        if (!undo && offered.Count == 0) return false;
        string words;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (undo)
            {
                words = string.Join(", ", (await store.SkipsAsync(tx, ct)).Where(s => s.Stack == stack).Select(s => s.Version).Distinct());
                await store.UnskipAsync(tx, stack, ct);
            }
            else
            {
                words = string.Join(", ", offered.Select(c => c.To).Distinct());
                foreach (var c in offered) await store.SkipAsync(tx, new UpdateSkip(stack, UpdateRules.SkipKey(c), c.To.Length > 100 ? c.To[..100] : c.To), actor.Id, ct);
            }
            scanner.SetSkips(await store.SkipsAsync(tx, ct));
            await tx.CommitAsync(ct);
        }
        var line = await jobHistory.BeginAsync(actor, undo ? "update.unskip" : "update.skip", stack, words.Length > 200 ? words[..200] : words);
        await jobHistory.EndAsync(line, "ok");
        return true;
    }

    private async Task InTxAsync(Func<SqlTx, ValueTask> work)
    {
        await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
        await work(tx);
        await tx.CommitAsync(CancellationToken.None);
    }

    private static string Words(IReadOnlyList<UpdateCandidate> c, Func<UpdateCandidate, string> pick) => string.Join(", ", c.Select(pick));

    public async Task<UpdateOutcome> UpdateStackAsync(Actor actor, string? address, string stack, bool window, Action<string, StepState, string> step, CancellationToken ct, IReadOnlyList<UpdateCandidate>? planned = null)
    {
        // a tool's run takes exactly what it planned, pinned by fingerprints (decision 235); a click and the window take what the check found
        var chosen = planned ?? Applicable(window ? scanner.Current.Candidates : scanner.Unfiltered.Candidates, stack, window);
        // (decision 253) the rule is asked again at the start: a version held since the check, or since the plan, is started by nobody
        var released = catalog.Read();
        if (chosen.Any(c => !released.Offers(c))) return new UpdateOutcome("not_released", Transient: true);
        // the window (and a schedule, which is the same) leaves a target alone that failed lately; a person's click does not
        if (window) { var marks = scanner.Failures; var now = time.GetUtcNow(); chosen = UpdateRules.Together(chosen, c => !UpdateRules.Held(marks, c, now)); }
        if (chosen.Count == 0) return new UpdateOutcome(scanner.Current.Skipped.Any(c => c.Stack == stack) ? "skipped" : "nothing_to_do", Transient: true);
        // one truth (decision 185): what runs is compared with the stored version first; after an adopt the candidates (found against the old stored version) are stale, so the next look decides again
        var drifted = await drift.CheckAsync(actor, stack, ct);
        if (drifted.Code == "adopted") return Stale();
        var from = Words(chosen, c => c.From);
        var to = Words(chosen, c => c.To);
        // (decision 219) what runs cannot be read and an image differs: the stored version is older than what runs, so nothing of it is rolled out. Nothing is stopped yet and no mark is written
        if (drifted is { Code: "unreadable", Gaps.Count: > 0 }) return new UpdateOutcome("running_newer", from, to, Transient: true);
        // (decision 248) something runs that no file says, or the engine cannot be asked: nothing is copied or stopped
        if (DeployDesk.RunsUnlike(drifted) is { } unlike) return new UpdateOutcome(unlike.Code, from, to, Transient: true);

        StackRow row; StackVersion current; bool sourced;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            if (await stacks.FindAsync(tx, stack, ct) is not { } found || found.CurrentVersion is not { } v || await stacks.VersionAsync(tx, found.Id, v, ct) is not { } version) return new UpdateOutcome("not_found", from, to);
            (row, current) = (found, version);
            sourced = (await stacks.SourcedAsync(tx, ct)).ContainsKey(stack);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogError(e, "A stack cannot be read for its update"); return new UpdateOutcome("failed", from, to, Transient: true); }
        if (ComposeModel.Parse(current.Compose).Model is not { } model) return new UpdateOutcome("text_only", from, to);
        // (decision 219) the list is only as young as its check: a candidate is written only while the stored version still names the image it was made for
        chosen = UpdateRules.Together(chosen, c => UpdateRules.Fits(c, model));
        if (chosen.Count == 0) return Stale();
        (from, to) = (Words(chosen, c => c.From), Words(chosen, c => c.To));
        var text = model.Apply([.. chosen.GroupBy(c => c.Service).Select(g => new ServiceEdit(g.Key, Image: g.First().NewRef))]).Text;
        if (text is null) return new UpdateOutcome("text_only", from, to);
        // a base app of the catalog that sits behind the proxy gets the line it needs with its update (decision 218); a file that names it keeps its value, an entry of a source never gets it
        var trustAdded = false;
        if (!sourced && catalog.Read().InstallOf(stack) is { } entry && InstallRules.RunsImage(text, entry.Service, entry.Image) && InstallRules.JoinsProxy(text, entry.Service) && InstallRules.ProxyTrustedOf(text, entry.Service) is null)
        {
            var with = InstallRules.WithProxyTrusted(text, entry.Service);
            (text, trustAdded) = (with, with != text);
        }

        // (decision 246) a file the stack needs beside it and that is missing: nothing is stopped or copied for an update that could not start it
        if (await deploy.MissingSideFileAsync(stack, text, current.Env, ct) is not null) return new UpdateOutcome("side_file_missing", from, to, Transient: true);

        var words = from + " -> " + to;
        var line = await jobHistory.BeginAsync(actor, UpdateStore.RunAction, stack, words.Length > 200 ? words[..200] : words);
        var told = notices.Told(stack);
        UpdateOutcome outcome;
        try { outcome = await RunAsync(actor, address, row, current, model, chosen, text, step, ct); }
        catch (OperationCanceledException) { outcome = new UpdateOutcome("cancelled", Transient: true); }
        catch (Exception e)
        {
            log.LogWarning(e, "The update of a stack broke off");
            outcome = new UpdateOutcome("failed", Transient: true);
        }
        outcome = outcome with { From = from, To = to };
        if (trustAdded && outcome.Ok) await jobHistory.EndAsync(await jobHistory.BeginAsync(actor, "stack.proxy_trusted", stack, InstallRules.ProxyTrustedName), "ok");
        var failed = !outcome.Ok;
        // the window or a schedule: nobody is looking at a page that says it, so an update that stopped before the guard or the way back could tell (the pull, the copy, a refused file) is told here
        if (window && failed && !outcome.Transient && outcome.Code != "guard_error" && notices.Told(stack) == told) await notices.UpdateNotDoneAsync(stack);
        await jobHistory.EndAsync(line, outcome.Ok || DockerApp.History.HistoryRules.Failures.Contains(outcome.Code) ? outcome.Code : "failed");
        try
        {
            await InTxAsync(async tx =>
            {
                if (outcome.Ok) await store.ClearAsync(tx, stack, CancellationToken.None);
                else if (!outcome.Transient)
                    foreach (var newRef in chosen.Select(c => c.Listed ?? c.NewRef).Distinct(StringComparer.Ordinal))      // one mark for each new image: a long list is never cut
                        await store.MarkAsync(tx, stack, newRef.Length > 400 ? newRef[..400] : newRef, outcome.Code.Length > 100 ? outcome.Code[..100] : outcome.Code, time.GetUtcNow(), CancellationToken.None);
                scanner.SetFailures(await store.FailuresAsync(tx, CancellationToken.None));
            });
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogError(e, "The mark of an update could not be written"); }
        if (!failed) _ = scanner.ScanAsync(false, CancellationToken.None);
        return outcome;
    }

    /// <summary>The list was made for another stored version: nothing is done, and a new check is started.</summary>
    private UpdateOutcome Stale()
    {
        _ = scanner.ScanAsync(false, CancellationToken.None);
        return new UpdateOutcome("nothing_to_do", Transient: true);
    }

    private async Task<UpdateOutcome> RunAsync(Actor actor, string? address, StackRow row, StackVersion current, ComposeModel model, IReadOnlyList<UpdateCandidate> chosen, string text, Action<string, StepState, string> step, CancellationToken ct)
    {
        var stack = row.Name;
        // ---- the copy
        step("copy", StepState.Run, "");
        var containers = await docker.ContainersAsync(ct);
        if (!containers.Ok) { step("copy", StepState.Failed, ""); return new UpdateOutcome("failed", Transient: true); }
        var mine = containers.Value!.Where(c => c.Stack == stack).ToList();
        var volumes = mine.SelectMany(c => c.VolumeNames ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var database = ComposeCheck.HasDatabase(model.Services.Select(s => s.Image.Value)) || ComposeCheck.HasDatabase(mine.Select(c => c.Image ?? ""));
        var stopped = false;
        if (database && volumes.Count > 0 && mine.Any(c => c.Running))
        {
            var stop = await docker.ActAsync("project", "stop", stack, _ => { }, ct);
            if (stop.Code != "ok") { step("copy", StepState.Failed, ""); return new UpdateOutcome(stop.Code is "busy" ? "busy" : "stop_failed", Transient: stop.Code == "busy"); }
            stopped = true;
        }
        string? copyFailure = null, startCode = null;
        try
        {
            foreach (var volume in volumes)
            {
                var id = Guid.NewGuid();
                var copyLine = await jobHistory.BeginAsync(actor, "update.copy", stack, volume);
                var made = await storage.CopyVolumeAsync(volume, id, _ => { }, ct);
                await jobHistory.EndAsync(copyLine, made.Ok ? "ok" : made.Code, made.Ok ? made.CopyId : null);
                if (!made.Ok) { copyFailure = made.Code; break; }
            }
        }
        finally
        {
            // whatever happens to the copy (a failure, a stop of the app, an exception), the database that was stopped for it runs again
            if (stopped) startCode = (await docker.ActAsync("project", "start", stack, _ => { }, CancellationToken.None)).Code;
        }
        if (stopped)
        {
            if (startCode != "ok" || !await WaitFineAsync(stack, ct)) { step("copy", StepState.Failed, ""); await notices.UpdateFailedAsync(stack, false); return new UpdateOutcome("not_running"); }
        }
        if (copyFailure is not null) { step("copy", StepState.Failed, ""); return new UpdateOutcome(copyFailure == "ok" ? "copy_failed" : copyFailure); }
        step("copy", StepState.Done, volumes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // ---- the update with its check
        step("update", StepState.Run, "");
        var note = "update: " + Words(chosen, c => c.Service + " " + c.From + " -> " + c.To);
        if (note.Length > 500) note = note[..500];
        var saved = await deploy.SaveAsync(actor, address, stack, text, null, note, current.Version, false, "update.version", ct, wait: true);
        if (!saved.Ok) { step("update", StepState.Failed, ""); return new UpdateOutcome(saved.Error!.Code, Transient: saved.Error.Kind == ErrorKind.TooMany || UpdateRules.IsTransient(saved.Error.Code)); }
        if (saved.Value!.DeployError is { } code)
        {
            step("update", StepState.Failed, "");
            if (code == "not_running") return await TakeBackAsync(actor, address, stack, current.Version, step, ct);
            // the version is saved and not rolled out; if Compose had begun, the old one is made again (best effort: a stack with a guard cannot be re-upped plainly, and its guard has not started)
            if (!deploy.HasHealthRow(stack) && code is "tool_failed" or FailureReason.NoAddressRange) await deploy.UpdateAsync(actor, address, stack, null, false, ct, wait: true, wayBack: true);
            return new UpdateOutcome(code, Transient: UpdateRules.IsTransient(code));
        }
        // the text equals the newest version and it runs: nothing to roll out (a retry)
        if (saved.Value.Deploy is not { } started) { step("update", StepState.Done, ""); step("check", StepState.Done, ""); return new UpdateOutcome("ok"); }
        if (!started.Guarded) { step("update", StepState.Done, ""); step("check", StepState.Done, ""); return new UpdateOutcome("ok"); }
        step("update", StepState.Done, "");

        // ---- the guard's watch
        step("check", StepState.Run, "");
        var end = time.GetUtcNow() + timing.FirstGood + timing.BackWait + timing.RollbackFirstGood + TimeSpan.FromMinutes(2);
        while (true)
        {
            var status = deploy.Status(started.Job);
            if (status.Ok && status.Value!.State != "running")
            {
                switch (status.Value.State)
                {
                    case "ok": step("check", StepState.Done, ""); return new UpdateOutcome("ok");
                    case "rolled_back": step("check", StepState.Failed, ""); step("back", StepState.Done, ""); return new UpdateOutcome("rolled_back");
                    case "rollback_failed": step("check", StepState.Failed, ""); step("back", StepState.Failed, ""); return new UpdateOutcome("rollback_failed");
                    default: step("check", StepState.Failed, ""); return new UpdateOutcome("guard_error");
                }
            }
            if (!status.Ok || time.GetUtcNow() > end) { step("check", StepState.Failed, ""); return new UpdateOutcome("guard_error"); }
            await Task.Delay(timing.PlainEvery, time, ct);
        }
    }

    /// <summary>A plain update whose containers did not run: the old version is put back as a new version (nothing is deleted), which is the same roll-out again.</summary>
    private async Task<UpdateOutcome> TakeBackAsync(Actor actor, string? address, string stack, int oldVersion, Action<string, StepState, string> step, CancellationToken ct)
    {
        step("check", StepState.Failed, "");
        step("back", StepState.Run, "");
        var back = await deploy.RestoreAsync(actor, address, stack, oldVersion, false, ct, wait: true, stepBack: true, wayBack: true);
        var good = back.Ok && back.Value!.DeployError is null;
        step("back", good ? StepState.Done : StepState.Failed, "");
        await notices.UpdateFailedAsync(stack, good);                  // the plain update has no guard that would tell
        return new UpdateOutcome(good ? "rolled_back" : "rollback_failed");
    }

    private async Task<bool> WaitFineAsync(string stack, CancellationToken ct)
    {
        var end = time.GetUtcNow() + timing.PlainWait;
        while (true)
        {
            var all = await docker.ContainersAsync(ct);
            if (all.Ok && all.Value!.Where(c => c.Stack == stack).ToList() is { Count: > 0 } rows && rows.All(GuardWatch.Fine)) return true;
            if (time.GetUtcNow() > end) return false;
            await Task.Delay(timing.PlainEvery, time, ct);
        }
    }
}
