using Base.Core;
using Base.Service;
using DockerApp.Machine;
using DockerApp.Actions;
using DockerApp.Stacks;
using DockerApp.Versions;
using Base.Data;
using Npgsql;

namespace DockerApp.Deploy;

// The deploy tools (docs/DEPLOY-TOOLS.md 4, as changed by decision 66). Every one is a tool for a model (TOOL-01) and none has a step-up (TOOL-04): they are Routine or read, so the owner can free the writes for the chief's key (TOOL-03), and the guards
// are in the Compose check, in the limits of DeployDesk and in the access layer to Docker. The page action (StartAction) keeps its step-up. The person is the one the key belongs to (TOOL-02). The stacks and their versions are rows the machine owns
// (docs/V1-BUILD.md "Tables"): the permission of the service is the owner check, and no tool ever sees the settings of a version.

/// <summary>Every Compose project of the machine merged with the stacks the app keeps, and how far the app reaches each (decision 101).</summary>
[Tool(Main = true)]
public sealed class ListStacks(DeployDesk desk, StackStore stacks) : Service<None, StackList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };
    protected override async ValueTask<Result<StackList>> Run(Call<None> c) => await desk.ListAsync(await stacks.ListAsync(c.Sql, c.Ct), c.Ct);
}

/// <summary>What deploying a version of one stack would change (image references only) and why a real update might be refused. It takes the input of the updates (the dump flag is ignored) so it is their preview: a refusal for lack of an approval carries this answer (TOOL-03).</summary>
[Tool(Main = true)]
public sealed class PlanStackUpdate(DeployDesk desk, StackStore stacks) : Service<UpdateInput, StackPlan>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);

    protected override async ValueTask<Result<StackPlan>> Run(Call<UpdateInput> c) =>
        await desk.HiddenAsync(c.Caller.Via == Via.Browser, c.In.Stack, await PlanAsync(c), c.Ct);

    private async ValueTask<Result<StackPlan>> PlanAsync(Call<UpdateInput> c)
    {
        if (desk.Refuse(c.In.Stack) is { } refused) return refused;
        if (await stacks.FindAsync(c.Sql, c.In.Stack, c.Ct) is not { } row) return Error.NotFound();
        if ((c.In.Version ?? row.CurrentVersion) is not { } wanted) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        return await stacks.VersionAsync(c.Sql, row.Id, wanted, c.Ct) is { } version ? await desk.PlanAsync(row, version, c.Ct) : Error.NotFound();
    }
}

/// <summary>The plain update of a stack.</summary>
[Tool(Main = true)]
public sealed class UpdateStack(DeployDesk desk) : Service<UpdateInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, ForeignText = true, Preview = typeof(PlanStackUpdate) };
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<UpdateInput> c) =>
        await desk.HiddenAsync(c.Caller.Via == Via.Browser, c.In.Stack, await desk.UpdateAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Version, false, c.Ct), c.Ct);
}

/// <summary>The guarded update: the app watches the new version and takes it back by itself.</summary>
[Tool(Main = true)]
public sealed class UpdateStackGuarded(DeployDesk desk) : Service<UpdateInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, ForeignText = true, Preview = typeof(PlanStackUpdate) };
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<UpdateInput> c) =>
        await desk.HiddenAsync(c.Caller.Via == Via.Browser, c.In.Stack, await desk.GuardedAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Version, false, c.Ct), c.Ct);
}

/// <summary>
/// Puts the version before the one that runs back, under a guard. Only files and images go back, the data stays as it is, and the version that ran stays stored: Routine with an undo (decision 205, <see cref="UndoStackChange"/>). With the data it is
/// <see cref="RollbackStackWithData"/>.
/// </summary>
[Tool(Main = true)]
public sealed class RollbackStack(DeployDesk desk, StackStore stacks, ChangeStore changes, NpgsqlDataSource db) : Service<StackInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, ForeignText = true, Undo = typeof(UndoStackChange) };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<StackInput> c) =>
        await desk.HiddenAsync(c.Caller.Via == Via.Browser, c.In.Stack, await RollbackAsync(c), c.Ct);

    private async ValueTask<Result<DeployStarted>> RollbackAsync(Call<StackInput> c)
    {
        var before = await StackChanges.RunningAsync(db, stacks, c.In.Stack, c.Ct);
        var started = await desk.RollbackAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, false, c.Ct, false);
        if (!started.Ok || before is null) return started;
        return started.Value! with { Id = await StackChanges.NoteAsync(db, changes, "version", c.In.Stack, before, started.Value.Version, null, c.Ct) };
    }
}

/// <summary>The way back of <see cref="RollbackStack"/> with the data: the volumes and databases are put back too, from the backup point that was taken before the update this step undoes (decision 187); refused <c>no_point</c> when there is none. What was written since the point is lost: Dangerous, no undo.</summary>
[Tool(Main = true)]
public sealed class RollbackStackWithData(DeployDesk desk) : Service<StackInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, ForeignText = true, Danger = Danger.Dangerous };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<StackInput> c) =>
        await desk.HiddenAsync(c.Caller.Via == Via.Browser, c.In.Stack, await desk.RollbackAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, false, c.Ct, true), c.Ct);
}

/// <summary>
/// Puts a core stack back to an older stored version (decision 183). The other tools move a core stack only forward; this is the one way back for a tool, and the hub asks the owner every time. Under the guard.
/// </summary>
[Tool(Main = true)]
public sealed class StepBackCoreStack(DeployDesk desk) : Service<RestoreInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, ForeignText = true, Danger = Danger.Dangerous };
    protected override Error? Validate(RestoreInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<RestoreInput> c) =>
        await desk.HiddenAsync(c.Caller.Via == Via.Browser, c.In.Stack, await desk.StepBackAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Version, c.Ct), c.Ct);
}

/// <summary>How a guarded update stands.</summary>
[Tool(Main = true)]
public sealed class DeployStatus(DeployDesk desk) : Service<JobInput, DeployState>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };
    protected override Error? Validate(JobInput input) => input.Job is null || input.Job.Length == 32 && input.Job.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.Invalid("invalid", "That is not a job id.");
    protected override async ValueTask<Result<DeployState>> Run(Call<JobInput> c)
    {
        var status = desk.Status(c.In.Job);
        return await desk.HiddenAsync(c.Caller.Via == Via.Browser, status.Ok ? status.Value!.Stack : null, status, c.Ct);
    }
}

/// <summary>Starts one container.</summary>
[Tool(Main = true)]
public sealed class StartContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "start");
}

/// <summary>Stops one container. Its own tool, so the owner can free the restart and keep this one on "ask first".</summary>
[Tool(Main = true)]
public sealed class StopContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "stop");
}

/// <summary>Restarts one container.</summary>
[Tool(Main = true)]
public sealed class RestartContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "restart");
}

/// <summary>Pauses one running container (decision 88). Nothing is lost and unpause_container is the way back, so it is routine like stop (no Undo mark: the base wants an id, a container has its name).</summary>
[Tool(Main = true)]
public sealed class PauseContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "pause");
}

/// <summary>Lets one paused container go on.</summary>
[Tool(Main = true)]
public sealed class UnpauseContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "unpause");
}

/// <summary>The last lines of one container's log.</summary>
[Tool(Main = true)]
public sealed class ContainerLogs(DeployDesk desk, MachineSnapshot machine, StackStore stacks) : Service<LogsInput, LogLines>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };
    protected override Error? Validate(LogsInput input) => Checks.Container(input.Name) ?? (input.Lines is >= 1 and <= 200 ? null : Error.Invalid("invalid", "Lines are 1 to 200."));
    protected override async ValueTask<Result<LogLines>> Run(Call<LogsInput> c)
    {
        var logs = await desk.LogsAsync(c.In.Name, c.In.Lines, c.Ct);
        if (!logs.Ok) return logs;
        // what the container printed may hold a secret of its stack: an AI reads it hidden (decision 179)
        var stack = machine.Current.Stacks.SelectMany(x => x.Containers).FirstOrDefault(x => x.Name == c.In.Name)?.Stack;
        var (lines, count) = (await MaskSources.ForStackAsync(stacks, c.Sql, stack, c.Ct)).ApplyAll(logs.Value!.Lines);
        return new LogLines(lines, count);
    }
}

internal static class ContainerCalls
{
    public static async ValueTask<Result<ActionId>> Run(DeployDesk desk, Call<ContainerInput> c, string verb)
    {
        var (id, error) = await desk.ContainerAsync(Actor.Of(c.Caller), c.Client.Address, verb, c.In.Name, c.Ct);
        return id is not null ? new ActionId(id) : error!;
    }
}

internal static class StackCalls
{
    public static async ValueTask<Result<ActionId>> Run(DeployDesk desk, Call<StackInput> c, string verb)
    {
        var (id, error) = await desk.StackActionAsync(Actor.Of(c.Caller), c.Client.Address, verb, c.In.Stack, c.Ct);
        return id is not null ? new ActionId(id) : error!;
    }
}

internal static class Checks
{
    public static Error? Stack(string? s) => s is { Length: > 0 and <= 63 } && s[0] is >= 'a' and <= 'z' or >= '0' and <= '9' && s.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-') ? null : Error.Invalid("invalid", "That is not a stack name.");
    public static Error? Version(int? v) => v is null or >= 1 ? null : Error.Invalid("invalid", "That is not a version.");
    public static Error? Container(string? s) => EngineNames.IsPlain(s) ? null : Error.Invalid("invalid", "That is not a container name.");
}

// ---- a person's calls on a stack that need no take-over (decision 102)

/// <summary>Fetches the images of a stack again: from the app's file, from its files where they are, or by the engine (decision 102). A person's click; a model has update_stack.</summary>
[NoTool("a person's click on the stack; a model has pull_stack")]
public sealed class PullStackByPerson(DeployDesk desk, IHostApplicationLifetime lifetime, ILogger<PullStackByPerson> log) : Service<StackCallInput, StackDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackCallInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<StackDone>> Run(Call<StackCallInput> c) =>
        await Behind.Soon(desk.PullAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.Caller.Via == Via.Browser, lifetime.ApplicationStopping), new StackDone(c.In.Stack, "pull", "behind", 0), log);
}

/// <summary>Fetches the newest images of a stack without starting them (decision 202). A kept stack from the app's file, one in reach from its files where they are, any other by the engine; counts against the deploy budget; refuses a core stack and the app itself (<c>protected</c>).</summary>
[Tool]
public sealed class PullStack(DeployDesk desk) : Service<StackInput, StackDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<StackDone>> Run(Call<StackInput> c) => await desk.PullAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, false, c.Ct);
}

/// <summary>Starts every container of a stack (decision 202). Routine: nothing is lost. The answer is the job (read_action shows how it ends). A core stack and the app itself are refused (<c>protected</c>).</summary>
[Tool]
public sealed class StartStack(DeployDesk desk) : Service<StackInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<ActionId>> Run(Call<StackInput> c) => await StackCalls.Run(desk, c, "start");
}

/// <summary>Stops every container of a stack; they stay, with their data, and start_stack brings them back (decision 202). Routine like stop_container. Refuses a core stack and the app itself (<c>protected</c>).</summary>
[Tool]
public sealed class StopStack(DeployDesk desk) : Service<StackInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<ActionId>> Run(Call<StackInput> c) => await StackCalls.Run(desk, c, "stop");
}

/// <summary>Restarts every container of a stack (decision 202). Routine. Refuses a core stack and the app itself (<c>protected</c>).</summary>
[Tool]
public sealed class RestartStack(DeployDesk desk) : Service<StackInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<ActionId>> Run(Call<StackInput> c) => await StackCalls.Run(desk, c, "restart");
}

/// <summary>Takes a stack down: its containers stop and are removed; volumes and databases stay. A person's click on the stack's page; a model has down_stack.</summary>
[NoTool("a person's click on the stack; a model has down_stack")]
public sealed class DownStackByPerson(DeployDesk desk, IHostApplicationLifetime lifetime, ILogger<DownStackByPerson> log) : Service<StackCallInput, StackDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackCallInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<StackDone>> Run(Call<StackCallInput> c) =>
        await Behind.Soon(desk.DownAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.Caller.Via == Via.Browser, c.In.Confirmed, lifetime.ApplicationStopping), new StackDone(c.In.Stack, "down", "behind", 0), log);
}

/// <summary>The plain update of a stack by a person's click: a kept stack as the tool does, any other in place when its files are in reach (<c>file_unreachable</c> when not); a core stack after the yes (<c>confirmed</c>).</summary>
[NoTool("a person's click on the stack; a model has update_stack")]
public sealed class UpdateStackByPerson(DeployDesk desk) : Service<StackCallInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackCallInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<StackCallInput> c) => await desk.UpdateAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, null, c.Caller.Via == Via.Browser, c.Ct, c.In.Confirmed, noPoint: c.In.SkipBackup && c.Caller.Via == Via.Browser);
}

/// <summary>
/// Goes on without a backup after the roll-out of a person ended with <c>backup_failed</c> (read_action shows it): the same roll-out starts again with no backup point, so what the update changes in the data cannot be put back. Input: id, the job that failed.
/// Dangerous (decision 205): an update without its backup. A tool's own <c>backup_failed</c> stays a failure (<c>not_continuable</c>).
/// </summary>
[Tool(Main = true)]
public sealed class ContinueWithoutBackup(DeployDesk desk) : Service<ActionId, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous };
    protected override Error? Validate(ActionId input) => input.Id is { Length: 32 } id && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.NotFound();
    protected override async ValueTask<Result<DeployStarted>> Run(Call<ActionId> c) =>
        await desk.HiddenAsync(c.Caller.Via == Via.Browser, desk.StackOfJob(c.In.Id), await desk.ContinueWithoutBackupAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Id, c.Caller.Via == Via.Browser, c.Ct), c.Ct);
}

/// <summary>Makes the app forget a kept stack that has no container left (its row, versions and files; the history stays). A person's click on the stack's page; a model has forget_stack.</summary>
[NoTool("a person's click on the stack; a model has forget_stack")]
public sealed class ForgetStackByPerson(DeployDesk desk) : Service<StackCallInput, StackDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackCallInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<StackDone>> Run(Call<StackCallInput> c) => await desk.ForgetAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.Caller.Via == Via.Browser, c.In.Confirmed, c.Ct);
}

// ---- the tools of the same acts (decision 167, the owner, 15 Dec: everything a person can do is a tool too). A tool call is the act: no question. A core stack, the app itself and anything the guard shields stay a person's (<c>protected</c>, <c>self_stop</c>).

/// <summary>Takes a stack down: its containers stop and are removed; the volumes and the databases stay. Counts against the deploy budget; refuses a core stack (<c>protected</c>) and the docker app (<c>protected</c>).</summary>
[Tool(Main = true)]
public sealed class DownStack(DeployDesk desk, StackStore stacks, ChangeStore changes, NpgsqlDataSource db) : Service<StackInput, StackDone>
{
    // Routine with an undo (decision 205): the volumes and the databases stay, and the undo starts the stack again with the version that runs
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Undo = typeof(UndoStackChange) };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<StackDone>> Run(Call<StackInput> c)
    {
        var kept = await StackChanges.RunningAsync(db, stacks, c.In.Stack, c.Ct);
        var done = await desk.DownAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.Caller.Via == Via.Browser, false, c.Ct);
        // a stack the app does not keep, or one that had no container, has nothing to start again: no id, no undo
        if (!done.Ok || kept is null || done.Value!.Count == 0) return done;
        return done.Value with { Id = await StackChanges.NoteAsync(db, changes, "down", c.In.Stack, kept, null, null, c.Ct) };
    }
}

/// <summary>Makes the app forget a kept stack that has no container left: its row, versions and files go (the volumes, the database and the history stay). Counts against the deploy budget; refuses a stack with containers (<c>has_containers</c>), a core stack and the app itself.</summary>
[Tool(Main = true)]
public sealed class ForgetStack(DeployDesk desk) : Service<StackInput, StackDone>
{
    // the row, the versions and the files of the stack are deleted for good
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<StackDone>> Run(Call<StackInput> c) => await desk.ForgetAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.Caller.Via == Via.Browser, false, c.Ct);
}
