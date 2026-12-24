using Base.Core;
using Base.Data;
using DockerApp.Adopt;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Install;

/// <summary>
/// Taking a running, hand-installed stack into the store (decision 117): the same stack, the same volumes, but from now on the store's version of the app. One job of the install desk (kind <c>take_over</c>, one at a time, steps with history like a
/// reinstall) that a person starts after one question: keep the stack if the app does not keep it (version 1 is what runs, file and settings), grant the exceptions the question showed, <c>compose down</c> with version 1 (never <c>-v</c>, never
/// <c>--remove-orphans</c>), a copy of EVERY volume of the stack while nothing runs (the normal copies, kept for their days), the row becomes a family app's, version 2 is the catalog's block with the settings of version 1, and up. A failure after the
/// down brings version 1 up again by itself and puts the kind back (outcome <c>failed_way_back</c>; <c>failed</c> when even that fails, and the copies are named). The way back later is version 1 on the Versions tab.
/// </summary>
public sealed partial class InstallDesk
{
    /// <summary>What a take-over has changed so far, so a failure after the down brings back exactly what was there.</summary>
    private sealed class TakeUndo { public bool DownStarted; public int Baseline; public string KindBefore = "foreign"; public IReadOnlyList<string> OwnBefore = []; public bool OwnSet; public readonly List<string> Copies = []; }

    private static Error TakeInError(string code) => code switch
    {
        "self" => Error.Conflict(code, "The docker app does not take its own stack into the store."),
        "not_in_catalog" => Error.Conflict(code, "The catalog has no install block for this app."),
        "no_version" => Error.Conflict(code, "No version of this app may run yet."),
        "not_running" => Error.Conflict(code, "No stack of this name runs here."),
        "unreachable_file" => Error.Conflict(code, "The app cannot read the file this stack runs from."),
        "already_store" => Error.Conflict(code, "This stack is in the store already."),
        "database_take_over" => Error.Conflict(code, "This app needs a database on the shared server: taking it over is not possible yet."),
        "volume_missing" => Error.Conflict(code, "A volume the store's version names does not exist here."),
        "env_missing" => Error.Conflict(code, "The store's version needs settings that this stack does not have."),
        "confirm_take_over" => Error.Conflict(code, "Taking a stack into the store replaces its containers: it needs a yes first."),
        "self_stop" => Error.Conflict(code, "The docker app does not take its own stack into the store."),
        "protected" => Error.Conflict(code, "This stack is protected: no tool changes it."),
        _ => Error.Conflict(code, "This cannot be done now."),
    };

    /// <summary>The volumes a stack's containers use and the ones its name starts (what a take-over keeps and copies), sorted; from Docker now.</summary>
    private async Task<IReadOnlyList<string>> StackVolumesAsync(string app, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (all.Ok) foreach (var c in all.Value!.Where(c => c.Stack == app)) foreach (var v in c.VolumeNames ?? []) names.Add(v);
        foreach (var v in OverviewBuild.VolumesOf(app, machine.Current.Storage)) names.Add(v.Name);
        return [.. names.Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Looks at one app for the question page and for the start: what the catalog and the machine say, the refusal if there is one, and what the take-over would keep, replace and grant. Changes nothing (it renders the block with Compose and reads the
    /// running stack's file as the take-over does).
    /// </summary>
    public async Task<Result<TakeInPlan>> PlanAsync(string app, CancellationToken ct)
    {
        if (!StackNames.IsValid(app)) return Error.Invalid("invalid", "That is not a stack name.");
        var data = catalog.Read();
        if (data.State != CatalogState.Ok) return Error.Conflict("catalog_unavailable", "The catalog cannot be read.");
        var entry = data.InstallOf(app);
        var chosen = entry is null ? null : data.InstallVersion(app, time.GetUtcNow(), await RunningOfAsync(data, entry, app, ct));
        var projects = await docker.ProjectsAsync(ct);
        if (!projects.Ok) return Error.Conflict("docker_unavailable", "Docker cannot be asked now.");
        if (await docker.OwnNamesAsync(ct) is not { } own) return Error.Conflict("self_unknown", "The app cannot tell which container is its own, so it changes nothing.");
        var project = projects.Value!.FirstOrDefault(p => p.Name == app);
        StackRow? row;
        StackVersion? current = null;
        IReadOnlyList<StackException> granted;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            row = await stacks.FindAsync(tx, app, ct);
            granted = await exceptions.GrantsAsync(tx, app, ct);
            if (row?.CurrentVersion is { } cv) current = await stacks.VersionAsync(tx, row.Id, cv, ct);
        }
        var isSelf = own.Contains(app) || app == ComposeContext.SelfStack;
        IReadOnlyDictionary<string, string>? netValues = null;
        if (entry is not null && chosen is not null)
        {
            if (InstallRules.UnpinnedImage(entry, chosen) is not null) return Error.Conflict("unpinned", "The catalog has no fingerprint for a further image of this version.");
            var (values, netCode) = await NetValuesAsync(app, entry, ct);
            if (netCode is not null) return Error.Conflict(netCode, netCode == "net_unknown" ? "A network or an address the catalog names is not on this machine." : "Docker cannot be asked now.");
            netValues = values;
        }
        var rendered = entry is not null && chosen is not null ? InstallRules.Render(entry, chosen.Fingerprint, chosen.Images, netValues) : null;
        var reach = row is not null ? StackReach.Kept : deploy.Reach(false, project);

        // what needs a look at Compose or at the running file is looked at only when nothing earlier refuses
        var first = TakeIntoStoreRules.Decide(new TakeInFacts(app, isSelf, entry, rendered, null, project is not null, reach, row?.Kind, new HashSet<string>(), [], granted));
        string? config = null;
        var existing = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<string> envNames = [];
        if (first.Refusal is null or "env_missing")
        {
            var json = await deploy.ConfigJsonAsync(app, rendered!, "", ct);
            if (!json.Ok) return json.Error!;
            config = json.Value;
            foreach (var v in TakeIntoStoreRules.VolumeKeys(config, app))
            {
                var there = await docker.VolumeExistsAsync(v.Name, ct);
                if (!there.Ok) return Error.Conflict("docker_unavailable", "Docker cannot be asked now.");
                if (there.Value) existing.Add(v.Name);
            }
            if (current is not null) envNames = EnvText.Names(current.Env);
            else
            {
                var (look, error) = await adopt.OneAsync(app, granted, ct, entry?.OwnsNetworks);
                if (error is not null) return Error.Conflict("docker_unavailable", "Docker cannot be asked now.");
                envNames = look is null ? [] : EnvText.Names(look.Env);
            }
        }
        var decision = TakeIntoStoreRules.Decide(new TakeInFacts(app, isSelf, entry, rendered, config, project is not null, reach, row?.Kind, existing, envNames, granted));
        var reserved = ComposeContext.For(app, docker.Protected).Reserved;
        var networks = decision.Grant.Where(x => x.Kind == "network").Select(x => new TakeInNetwork(x.Value, ComposeCheck.ReservedOwner(x.Value, reserved))).ToList();
        var core = Guard.StandingOfStack(docker.Protected, app) == Standing.Core || row?.Kind == "core";
        return new TakeInPlan(app, entry?.Label ?? app, chosen?.Version, decision.Refusal, decision.MissingVolumes, decision.MissingEnv, decision.Grant, networks,
            project is null ? [] : await StackVolumesAsync(app, ct), [.. (project?.Containers.Select(c => c.Name) ?? []).Order(StringComparer.Ordinal)], core, row is not null);
    }

    /// <summary>
    /// Starts the take-over of a running stack into the store. Refused here, before anything changes, with a fixed code: the refusals of <see cref="TakeIntoStoreRules"/> in their order, then the guard's question (<c>confirm_take_over</c> until
    /// <paramref name="confirmed"/>, the core's stacks too; never the app itself). <paramref name="host"/> (optional) is the address the person gave; without it there is no address step. A person only: the service says so.
    /// </summary>
    public async Task<(string? Id, Error? Error)> StartTakeOverAsync(Actor actor, string? client, string app, string? host, bool confirmed, CancellationToken ct, bool byPerson = true)
    {
        if (!StackNames.IsValid(app)) return (null, Error.Invalid("invalid", "That is not a stack name."));
        if (host is not null && !InstallRules.IsHost(host)) return (null, Error.Invalid("invalid", "That is not a host name."));
        var plan = await PlanAsync(app, ct);
        if (!plan.Ok) return (null, plan.Error);
        if (plan.Value.Refusal is { } refusal) return (null, TakeInError(refusal));
        var standing = plan.Value.Core ? Standing.Core : Standing.Other;
        if (Guard.Refusal(standing, "take_over", new Asker(byPerson, byPerson && confirmed)) is { } asked) return (null, TakeInError(asked));
        // what the take-over grants as exceptions (a network, a mount, a setting) only a person says yes to (decision 73, no tool widens what a stack may do): a tool takes over a stack that needs none
        if (!byPerson && plan.Value.Grant.Count > 0) return (null, Error.Forbidden("exceptions_need_person", "This take-over grants exceptions: only a person says yes to them."));
        var job = New(actor, client, "take_over", app, new InstallRequest(app, host, null, null, false));
        return await RegisterAsync(job, RunTakeOverAsync);
    }

    private async Task RunTakeOverAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        var (app, actor) = (job.App, job.Actor);
        var undo = new TakeUndo();
        long? whole = await jobHistory.BeginAsync(actor, "app.take_over", app, null);
        try
        {
            await BeginAsync(job, "catalog");
            var planned = await PlanAsync(app, stop);
            if (!planned.Ok) throw new InstallFailure(planned.Error!.Code);
            var plan = planned.Value!;
            if (plan.Refusal is { } refusal) throw new InstallFailure(refusal);
            var data = catalog.Read();
            var entry = data.InstallOf(app) ?? throw new InstallFailure("not_in_catalog");
            var chosen = data.InstallVersion(app, time.GetUtcNow(), await RunningOfAsync(data, entry, app, stop)) ?? throw new InstallFailure(data.NoneBecause(app, time.GetUtcNow()));
            await drift.CheckAsync(actor, app, stop);                        // (decision 227) what was brought up beside the app is taken over before its version is judged
            await RefuseOlderAsync(data, entry, app, chosen.Version, stop);
            await EndAsync(job, "catalog", entry.Label + " " + chosen.Version);

            // keep: the exceptions the question showed, and the stack itself when the app does not keep it (version 1 is what runs); one transaction, so a refusal changes nothing
            await BeginAsync(job, "keep");
            StackRow row;
            var grantedNow = new List<StackException>();
            await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
            {
                foreach (var x in plan.Grant)
                    if (await exceptions.AddAsync(tx, Ids.New(), app, x, actor.Id.Length > 64 ? actor.Id[..64] : actor.Id, time.GetUtcNow(), "take over into the store", CancellationToken.None)) grantedNow.Add(x);
                if (await stacks.FindAsync(tx, app, CancellationToken.None) is null)
                {
                    var kept = await adopt.TakeOverAsync(tx, actor, true, new AdoptInput(app, "foreign", "take over into the store", new string('0', 32)), automatic: true, stop, entry.OwnsNetworks);
                    if (!kept.Ok) throw new InstallFailure(kept.Error!.Code);
                }
                row = await stacks.FindAsync(tx, app, CancellationToken.None) ?? throw new InstallFailure("not_found");
                undo.OwnBefore = await stacks.OwnNetworksAsync(tx, app, CancellationToken.None);
                undo.OwnSet = true;
                await stacks.SetOwnNetworksAsync(tx, row.Id, entry.OwnsNetworks, CancellationToken.None);          // before the check of version 2 reads it; the way back puts the old list back
                await tx.CommitAsync(CancellationToken.None);
            }
            foreach (var x in grantedNow) await jobHistory.EndAsync(await jobHistory.BeginAsync(actor, "stack.exception_grant", app, x.Short), "ok");
            await drift.CheckAsync(actor, app, stop);                        // (decision 213) the way back of this take-over starts what runs today
            await using (var tx = await SqlTx.BeginAsync(db, stop)) row = await stacks.FindAsync(tx, app, stop) ?? throw new InstallFailure("not_found");
            undo.Baseline = row.CurrentVersion ?? throw new InstallFailure("no_baseline");
            undo.KindBefore = row.Kind;
            StackVersion baseline;
            await using (var tx = await SqlTx.BeginAsync(db, stop)) baseline = await stacks.VersionAsync(tx, row.Id, undo.Baseline, stop) ?? throw new InstallFailure("no_baseline");
            var volumes = await StackVolumesAsync(app, stop);
            await EndAsync(job, "keep", "v" + undo.Baseline.ToString(System.Globalization.CultureInfo.InvariantCulture));

            // stack: version 2 is the catalog's block with the settings of version 1, saved and checked BEFORE anything is stopped (a file the check refuses never takes the app down)
            await BeginAsync(job, "stack");
            var (netNow, netCode) = await NetValuesAsync(app, entry, stop);
            if (netCode is not null) throw new InstallFailure(netCode);
            var taken = InstallRules.Render(entry, chosen.Fingerprint, chosen.Images, netNow, InstallRules.ProxyTrustedOf(baseline.Compose, entry.Service));
            var saved = await deploy.SaveAsync(actor, job.Client, app, taken, null, "take over into the store " + chosen.Version, undo.Baseline, true, "app.take_over", stop, rollOut: false);
            if (!saved.Ok) throw new InstallFailure(saved.Error!.Code);
            var number = saved.Value!.Version;
            await EndAsync(job, "stack", "v" + number.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (InstallRules.ProxyTrustedAdded(baseline.Compose, entry.Compose, taken, entry.Service)) await NoteProxyTrustedAsync(actor, app);

            // (decision 246) the way back starts version 1: it is looked at before anything is stopped
            if (await deploy.MissingSideFileAsync(app, baseline.Compose, baseline.Env, stop) is not null) throw new InstallFailure("side_file_missing");

            // stop: down with the file and settings of version 1; from here on a failure brings it up again
            await BeginAsync(job, "stop");
            var paths = files.Write(app, baseline.Compose, baseline.Env);
            undo.DownStarted = true;
            var down = await compose.DownAsync(app, paths.Compose, paths.Env, null, stop);
            if (!down.Ok) throw new InstallFailure(down.Code == "unavailable" ? "compose_unavailable" : "tool_failed");
            await EndAsync(job, "stop", "");

            // copy: every volume of the stack, with nothing running
            await BeginAsync(job, "copy");
            foreach (var volume in volumes)
            {
                var id = Guid.NewGuid();
                var line = await jobHistory.BeginAsync(actor, "install.step.copy", app, volume);
                var made = await storage.CopyVolumeAsync(volume, id, _ => { }, stop);
                await jobHistory.EndAsync(line, made.Ok ? "ok" : HistoryWord(made.Code), made.Ok ? made.CopyId : null);
                if (!made.Ok) throw new InstallFailure(made.Code is "no_backup_dir" or "disk_full" ? made.Code : "copy_failed");
                undo.Copies.Add(volume);
            }
            await EndAsync(job, "copy", volumes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));

            await BeginAsync(job, "start");
            await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
            {
                await stacks.SetKindAsync(tx, row.Id, "family", CancellationToken.None);          // the row is the store's now
                await tx.CommitAsync(CancellationToken.None);
            }
            var up = await deploy.UpTakenOverAsync(actor, job.Client, app, number, stop);
            if (!up.Ok) throw new InstallFailure(up.Error!.Code);
            if (!await deploy.WaitHealthyAsync(app, stop)) throw new InstallFailure("not_healthy");
            await EndAsync(job, "start", "");

            if (job.Request.Host is null)
            {
                await BeginAsync(job, "address");
                await EndAsync(job, "address", ""); job.AddressOutcome = "ok_no_address";
            }
            else
            {
                job.Host = job.Request.Host;
                await AddressStepAsync(job, entry, stop);
            }
            Finish(job, job.AddressOutcome ?? "ok");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailTakeOverAsync(job, "unreachable", undo); }
        catch (InstallFailure f) { await FailTakeOverAsync(job, f.Code, undo); }
        catch (Exception e)
        {
            log.LogWarning(e, "A take-over into the store failed");
            await FailTakeOverAsync(job, "failed", undo);
        }
        finally { await Closing(job, whole); }
    }

    /// <summary>A failed take-over: before the down nothing is changed on the machine, so it ends with the reason; after it version 1 is brought up again and the kind put back. When that works the outcome is <c>failed_way_back</c>; when it does not, <c>failed</c> and the copies are named.</summary>
    private async Task FailTakeOverAsync(Job job, string code, TakeUndo undo)
    {
        await FailStepAsync(job, job.CurrentStep, code);
        if (!undo.DownStarted)
        {
            // nothing was stopped: only the list of own networks that the keep step set goes back (a refused file must not leave the stack with a right it does not have)
            if (undo.OwnSet)
                try
                {
                    await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                    if (await stacks.FindAsync(tx, job.App, CancellationToken.None) is { } kept) await stacks.SetOwnNetworksAsync(tx, kept.Id, undo.OwnBefore, CancellationToken.None);
                    await tx.CommitAsync(CancellationToken.None);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The own networks of a stack were not put back after a refused take-over"); }
            Finish(job, code);
            return;
        }
        var back = false;
        try
        {
            await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
            {
                if (await stacks.FindAsync(tx, job.App, CancellationToken.None) is { } row) { await stacks.SetKindAsync(tx, row.Id, undo.KindBefore, CancellationToken.None); await stacks.SetOwnNetworksAsync(tx, row.Id, undo.OwnBefore, CancellationToken.None); }
                await tx.CommitAsync(CancellationToken.None);
            }
            var up = await deploy.UpTakenOverAsync(job.Actor, job.Client, job.App, undo.Baseline, CancellationToken.None, wayBack: true);
            back = up.Ok && await deploy.WaitHealthyAsync(job.App, CancellationToken.None);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Bringing a stack back after a failed take-over did not go through");
        }
        if (!back) lock (job.Gate) { job.Kept.Add("copies"); job.Warnings.AddRange(undo.Copies.Select(c => "copy:" + c)); }
        Finish(job, back ? "failed_way_back" : "failed");
    }
}
