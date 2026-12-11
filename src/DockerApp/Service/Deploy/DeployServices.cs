using Base.Core;
using Base.Service;
using DockerApp.Machine;
using DockerApp.Actions;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

// The deploy tools (docs/DEPLOY-TOOLS.md 4, as changed by decision 66). Every one is a tool for a model (TOOL-01) and none has a step-up (TOOL-04): they are Routine or read, so the owner can free the writes for the chief's key (TOOL-03), and the guards
// are in the Compose check, in the limits of DeployDesk and in the access layer to Docker. The page action (StartAction) keeps its step-up. The person is the one the key belongs to (TOOL-02). The stacks and their versions are rows the machine owns
// (docs/V1-BUILD.md "Tables"): the permission of the service is the owner check, and no tool ever sees the settings of a version.

/// <summary>Every Compose project of the machine merged with the stacks the app keeps, and how far the app reaches each (decision 101).</summary>
[Tool(Main = true)]
public sealed class ListStacks(DeployDesk desk, StackStore stacks) : Service<None, StackList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override async ValueTask<Result<StackList>> Run(Call<None> c) => await desk.ListAsync(await stacks.ListAsync(c.Sql, c.Ct), c.Ct);
}

/// <summary>What deploying a version of one stack would change (image references only) and why a real update might be refused. It takes the input of the updates (the dump flag is ignored) so it is their preview: a refusal for lack of an approval carries this answer (TOOL-03).</summary>
[Tool(Main = true)]
public sealed class PlanStackUpdate(DeployDesk desk, StackStore stacks) : Service<UpdateInput, StackPlan>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);

    protected override async ValueTask<Result<StackPlan>> Run(Call<UpdateInput> c)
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
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { Preview = typeof(PlanStackUpdate) };
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<UpdateInput> c) => await desk.UpdateAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Version, false, c.Ct);
}

/// <summary>The guarded update: the app watches the new version and takes it back by itself.</summary>
[Tool(Main = true)]
public sealed class UpdateStackGuarded(DeployDesk desk) : Service<UpdateInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { Preview = typeof(PlanStackUpdate) };
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<UpdateInput> c) => await desk.GuardedAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Version, c.In.DumpTaken, false, c.Ct);
}

/// <summary>Puts the version before the one that runs back, under a guard.</summary>
[Tool]
public sealed class RollbackStack(DeployDesk desk) : Service<StackInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<StackInput> c) => await desk.RollbackAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, false, c.Ct);
}

/// <summary>How a guarded update stands.</summary>
[Tool(Main = true)]
public sealed class DeployStatus(DeployDesk desk) : Service<JobInput, DeployState>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(JobInput input) => input.Job is null || input.Job.Length == 32 && input.Job.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.Invalid("invalid", "That is not a job id.");
    protected override ValueTask<Result<DeployState>> Run(Call<JobInput> c) => ValueTask.FromResult(desk.Status(c.In.Job));
}

/// <summary>Starts one container.</summary>
[Tool]
public sealed class StartContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "start");
}

/// <summary>Stops one container. Its own tool, so the owner can free the restart and keep this one on "ask first".</summary>
[Tool]
public sealed class StopContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "stop");
}

/// <summary>Restarts one container.</summary>
[Tool]
public sealed class RestartContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "restart");
}

/// <summary>Pauses one running container (decision 88). Nothing is lost and unpause_container is the way back, so it is routine like stop (no Undo mark: the base wants an id, a container has its name).</summary>
[Tool]
public sealed class PauseContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "pause");
}

/// <summary>Lets one paused container go on.</summary>
[Tool]
public sealed class UnpauseContainer(DeployDesk desk) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(ContainerInput input) => Checks.Container(input.Name);
    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c) => await ContainerCalls.Run(desk, c, "unpause");
}

/// <summary>The last lines of one container's log.</summary>
[Tool]
public sealed class ContainerLogs(DeployDesk desk) : Service<LogsInput, LogLines>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(LogsInput input) => Checks.Container(input.Name) ?? (input.Lines is >= 1 and <= 200 ? null : Error.Invalid("invalid", "Lines are 1 to 200."));
    protected override async ValueTask<Result<LogLines>> Run(Call<LogsInput> c) => await desk.LogsAsync(c.In.Name, c.In.Lines, c.Ct);
}

internal static class ContainerCalls
{
    public static async ValueTask<Result<ActionId>> Run(DeployDesk desk, Call<ContainerInput> c, string verb)
    {
        var (id, error) = await desk.ContainerAsync(Actor.Of(c.Caller), c.Client.Address, verb, c.In.Name, c.Ct);
        return id is not null ? new ActionId(id) : error!;
    }
}

internal static class Checks
{
    public static Error? Stack(string? s) => s is { Length: > 0 and <= 63 } && s[0] is >= 'a' and <= 'z' or >= '0' and <= '9' && s.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-') ? null : Error.Invalid("invalid", "That is not a stack name.");
    public static Error? Version(int? v) => v is null or >= 1 ? null : Error.Invalid("invalid", "That is not a version.");
    public static Error? Container(string? s) => EngineNames.IsPlain(s) ? null : Error.Invalid("invalid", "That is not a container name.");
}
