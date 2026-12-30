using System.Globalization;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using DockerApp.Deploy;
using DockerApp.Stacks;

namespace DockerApp.Backup;

/// <summary>What to read of a set: its name (the newest good set when empty), and optionally a restore job to report on.</summary>
public sealed record ReadSetInput(string? Set = null, long? Job = null);

/// <summary>A restore job as a page or a model reads it: how far it is, how it ended (a fixed code, <c>rs_*</c>), the set and scope it was asked for, and whether the old state can still be put back.</summary>
public sealed record RestoreRunView(long Job, string State, string? Outcome, string? Set, string? Scope, IReadOnlyList<RestoreStepView> Steps, bool CanGoBack, bool IsBack);

public sealed record RestoreStepView(string Step, string State);

/// <summary>One set: its time, kind and size, the apps in it (what each would replace, and whether it can be put back here) and, when asked, a restore job. <see cref="ContentsKnown"/> is false for a set made before decision 203 (its run kept no list); <see cref="Kept"/> then names the apps of this machine that can be tried.</summary>
public sealed record BackupSetView(string Set, string Kind, DateTimeOffset At, long SizeBytes, bool ContentsKnown, IReadOnlyList<RestoreApp> Apps, RestoreRunView? Restore, IReadOnlyList<string>? Kept = null, IReadOnlyList<SkippedItem>? Skipped = null);

/// <summary>
/// Reads what one set of the machine backup holds, from what its run kept (nothing is opened, no NAS is woken): every app with its size, whether it has a database, which volumes it has and whether it can be put back here (<c>ok</c>), is a core or protected stack (<c>core</c>)
/// or is not kept on this machine (<c>not_kept</c>). <c>skipped</c> is what the set does not hold, each with its reason. A set made before the list was kept has no apps here; <c>kept</c> names the apps of this machine that <c>restore_from_backup</c> can try (it opens the set and changes nothing when the app is not in it). Without a name it reads the newest good set. With <c>job</c> it also reports a restore job: running, ok or how it failed, and its steps. Read only; no key, path or file name is ever in the answer.
/// </summary>
[Tool(Main = true)]
public sealed class ReadBackupSet(BackupStore store, RestoreDesk desk, JobRuns runs) : Service<ReadSetInput, BackupSetView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(ReadSetInput input) =>
        input.Set is not null && BackupRules.ParseSet(input.Set) is null ? Error.Invalid("set", "That is not the name of a set.") : null;

    protected override async ValueTask<Result<BackupSetView>> Run(Call<ReadSetInput> c)
    {
        RunRow? run = c.In.Set is { } name ? await store.RunOfSetAsync(name, c.Ct) : await store.LastGoodAsync(c.Ct);
        RestoreRunView? restore = null;
        if (c.In.Job is { } job) restore = await RestoreReads.JobAsync(runs, desk, job, c.Ct);
        if (run is null || run.State != "ok") return restore is not null && c.In.Set is null ? new BackupSetView("", "", default, 0, false, [], restore) : Error.NotFound();
        var apps = await desk.AppsAsync(run.SetName, c.Ct);
        return new BackupSetView(run.SetName, run.Kind, run.StartedAt, run.SizeBytes, apps is not null, apps ?? [], restore, apps is null ? await desk.KeptChoicesAsync(c.Ct) : null, run.Skipped ?? []);
    }
}

internal static class RestoreReads
{
    public static async Task<RestoreRunView?> JobAsync(JobRuns runs, RestoreDesk desk, long job, CancellationToken ct)
    {
        if (await runs.ReadViewAsync(job, ct) is not { } found || found.Run.Kind != RestoreRules.JobKind) return null;
        var (run, view) = found;
        var subject = (run.Subject ?? "").Split(' ');
        var isBack = subject[0] == "back";
        var canBack = !isBack && view.State is "ok" or "failed" && (await desk.PointsOfAsync(job, ct)).Count > 0;
        return new RestoreRunView(job, view.State, view.Outcome, isBack ? null : subject[0], isBack ? "back" : subject.ElementAtOrDefault(1), [.. view.Steps.Select(s => new RestoreStepView(s.Key, s.State))], canBack, isBack);
    }
}

public sealed record RestoreInput(string Set, string Stack);

/// <summary>
/// Puts one app, or every app that is not a core stack, back from a set of the machine backup, on the running machine. <c>stack</c> is the app's name or <c>all</c>. Today's state of each app is kept first as a point (its way back, 7 days), the set's files are decrypted and checked
/// beside the live data, then the app is stopped, its volumes and databases are replaced from the set and it is started again; if that fails the point is put back and the app started again. The app is unreachable while that goes on (minutes). A core or protected stack, the docker app, the shared
/// database server, an app this machine does not keep and one that does not run are refused. The recovery key is not needed: the machine's own key opens its sets. A set that sits only on the NAS needs the NAS app to wake it (03:00 to 05:00 for a tool). Answers at once with a job id; follow it with
/// read_backup_set (job). Dangerous: it runs only after the person approved exactly this call; it cannot be freed.
/// </summary>
[Tool(Main = true)]
public sealed class RestoreFromBackup(RestoreDesk desk, HubPeople hub) : Service<RestoreInput, RestoreStarted>
{
    // replaces the data of the app with an older state; today's state is kept as a point for 7 days
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous };

    protected override Error? Validate(RestoreInput input) =>
        BackupRules.ParseSet(input.Set) is null ? Error.Invalid("set", "That is not the name of a set.") : input.Stack == "all" ? null : Checks.Stack(input.Stack);

    // Dangerous, so the person approved this very call at the door: that is a person's press, which automatic hours never block (owner, 16 Dec), so the NAS may wake by day for it
    protected override async ValueTask<Result<RestoreStarted>> Run(Call<RestoreInput> c) =>
        await desk.StartAsync(Actor.Of(c.Caller), c.In.Set, c.In.Stack, await NasConfirm.ApprovedAsync(c.Caller, hub, c.Ct), c.Ct);
}

/// <summary>The page's own start of a restore (the confirm dialog is its one question; a person's click also confirms the NAS wake). A model has restore_from_backup.</summary>
[NoTool("a person's click on the confirm dialog; a model has restore_from_backup")]
public sealed class RestoreFromBackupByPerson(RestoreDesk desk, HubPeople hub) : Service<RestoreInput, RestoreStarted>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings);

    protected override Error? Validate(RestoreInput input) =>
        BackupRules.ParseSet(input.Set) is null ? Error.Invalid("set", "That is not the name of a set.") : input.Stack == "all" ? null : Checks.Stack(input.Stack);

    protected override async ValueTask<Result<RestoreStarted>> Run(Call<RestoreInput> c) =>
        await desk.StartAsync(Actor.Of(c.Caller), c.In.Set, c.In.Stack, await NasConfirm.PersonAsync(c.Caller, hub, c.Ct), c.Ct);
}

public sealed record WayBackInput(long Job);

/// <summary>"Back to the old state" on the page of a finished restore: puts the points of that restore back and starts the apps again.</summary>
[NoTool("a person's click on the page of a restore")]
public sealed class RestoreWayBack(RestoreDesk desk) : Service<WayBackInput, RestoreStarted>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings);

    protected override async ValueTask<Result<RestoreStarted>> Run(Call<WayBackInput> c) => await desk.StartWayBackAsync(Actor.Of(c.Caller), c.In.Job, c.Ct);
}

public sealed record NasRemoved(bool Removed);

internal static class Removed
{
    public static async Task<Result<NasRemoved>> Of(NasTargets nas, CancellationToken ct)
    {
        try { return new NasRemoved(await nas.RemoveAsync(ct)); }
        catch (Base.Web.Backup.BackupTargetException e) { return Error.Conflict(e.Code, "The NAS target could not be removed now (" + e.Code + ")."); }
    }
}

/// <summary>Removes the NAS as a backup target: its row and its stored password go; the sets already on the NAS stay there and are not touched. The next backup no longer goes to the NAS until it is set up again (add_nas_backup_target). Dangerous: it runs only after the person approved exactly this call; it cannot be freed.</summary>
[Tool(Main = true)]
public sealed class RemoveNasBackupTarget(NasTargets nas) : Service<None, NasRemoved>
{
    // the row and its sealed password are deleted; the sets on the NAS stay, so nothing of the backups is lost
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override async ValueTask<Result<NasRemoved>> Run(Call<None> c) => await Removed.Of(nas, c.Ct);
}

/// <summary>The page's own removal of the NAS target (its confirm dialog is the one question). A model has remove_nas_backup_target.</summary>
[NoTool("a person's click on the confirm dialog; a model has remove_nas_backup_target")]
public sealed class RemoveNasBackupTargetByPerson(NasTargets nas) : Service<None, NasRemoved>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings);

    protected override async ValueTask<Result<NasRemoved>> Run(Call<None> c) => await Removed.Of(nas, c.Ct);
}
