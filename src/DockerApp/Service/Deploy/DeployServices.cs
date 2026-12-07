using Base.Core;
using Base.Service;
using DockerApp.Machine;
using DockerApp.Actions;

namespace DockerApp.Deploy;

// The deploy tools (docs/DEPLOY-TOOLS.md 4). Every one is a tool for a model (TOOL-01) and none has a step-up (TOOL-04): they are Routine or read, so the owner can free the writes for the chief's key (TOOL-03), and the guards
// are in the deployer, in the limits of DeployDesk and in the access layer to Docker. The page action (StartAction) keeps its step-up. The person is the one the key belongs to (TOOL-02).

/// <summary>The stacks of the stack repository.</summary>
[Tool]
public sealed class ListStacks(DeployDesk desk) : Service<None, StackList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override async ValueTask<Result<StackList>> Run(Call<None> c) => await desk.ListAsync(c.Caller.Name, c.Ct);
}

/// <summary>What an update of one stack would change (image references only) and why a real update might be refused.</summary>
[Tool(Main = true)]
public sealed class PlanStackUpdate(DeployDesk desk) : Service<StackInput, StackPlan>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<StackPlan>> Run(Call<StackInput> c) => await desk.PlanAsync(c.Caller.Name, c.In.Stack, c.Ct);
}

/// <summary>The plain update of a stack.</summary>
[Tool(Main = true)]
public sealed class UpdateStack(DeployDesk desk) : Service<UpdateInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Commit(input.Commit);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<UpdateInput> c) => await desk.UpdateAsync(c.Caller.Name, c.Client.Address, c.In.Stack, c.In.Commit, c.Ct);
}

/// <summary>The guarded update: a guard container watches the new version and takes it back by itself.</summary>
[Tool(Main = true)]
public sealed class UpdateStackGuarded(DeployDesk desk) : Service<UpdateInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(UpdateInput input) => Checks.Stack(input.Stack) ?? Checks.Commit(input.Commit);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<UpdateInput> c) => await desk.GuardedAsync(c.Caller.Name, c.Client.Address, c.In.Stack, c.In.Commit, c.In.DumpTaken, c.Ct);
}

/// <summary>Puts the previous version of a stack back, under a guard.</summary>
[Tool]
public sealed class RollbackStack(DeployDesk desk) : Service<StackInput, DeployStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackInput input) => Checks.Stack(input.Stack);
    protected override async ValueTask<Result<DeployStarted>> Run(Call<StackInput> c) => await desk.RollbackAsync(c.Caller.Name, c.Client.Address, c.In.Stack, c.Ct);
}

/// <summary>How a guarded update stands.</summary>
[Tool(Main = true)]
public sealed class DeployStatus(DeployDesk desk) : Service<JobInput, DeployState>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(JobInput input) => input.Job is null || input.Job.Length == 32 && input.Job.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.Invalid("invalid", "That is not a job id.");
    protected override async ValueTask<Result<DeployState>> Run(Call<JobInput> c) => await desk.StatusAsync(c.Caller.Name, c.Client.Address, c.In.Job, c.Ct);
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
        var (id, error) = await desk.ContainerAsync(c.Caller.Name, c.Client.Address, verb, c.In.Name, c.Ct);
        return id is not null ? new ActionId(id) : error!;
    }
}

internal static class Checks
{
    public static Error? Stack(string? s) => s is { Length: > 0 and <= 63 } && s[0] is >= 'a' and <= 'z' or >= '0' and <= '9' && s.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-') ? null : Error.Invalid("invalid", "That is not a stack name.");
    public static Error? Commit(string? s) => s is null || s.Length == 40 && s.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.Invalid("invalid", "That is not a commit.");
    public static Error? Container(string? s) => EngineNames.IsPlain(s) ? null : Error.Invalid("invalid", "That is not a container name.");
}
