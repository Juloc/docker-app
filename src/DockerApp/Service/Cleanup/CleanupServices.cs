using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Stacks;

namespace DockerApp.Cleanup;

/// <summary>
/// The preview of the clean-up (slice 3b, decision 70): what would go, with sizes, from a fresh count of Docker's disk. Docker is asked, so this is an Execute read; it removes nothing. The names of the stacks the app keeps come from the page (which read
/// them from the table), so the service needs no database of its own.
/// </summary>
[NoTool("it asks Docker for a disk count, which is slow; the clean-up is a person's page")]
public sealed class ReadCleanup(CleanupDesk desk) : Service<CleanupIn, CleanupView>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.read");

    protected override Error? Validate(CleanupIn input) => input.Adopted is { Count: <= 500 } && input.Adopted.All(DockerApp.Machine.EngineNames.IsPlain) ? null : Error.Invalid("invalid", "That is not a list of stacks.");

    protected override async ValueTask<Result<CleanupView>> Run(Call<CleanupIn> c) => await desk.PreviewAsync(c.In.Adopted.ToHashSet(), c.Ct);
}

/// <summary>
/// Cleans up what the groups chosen hold (slice 3b): the unused images, the stopped containers (those of a stack the app keeps only when asked: <c>stacked</c>) and the build cache. A job like the others (its page shows the steps and, at the end, what
/// was freed); a line of the history for it. Never a volume: nothing here can name one. Permission <c>docker.write</c>; not a tool (a model has no clean-up).
/// </summary>
[NoTool("a clean-up removes many things at once; it is a person's page for now")]
public sealed class StartCleanup(ActionRunner runner) : Service<CleanupStart, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(CleanupStart input)
    {
        var v = new Validator();
        if (!CleanupPlan.ValidGroups(input.Groups)) v.Fail("groups", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ActionId>> Run(Call<CleanupStart> c)
    {
        var (id, code) = await runner.StartAsync(Actor.Of(c.Caller), c.Client.Address, new JobSpec("cleanup", "run", "all", Groups: c.In.Groups), c.Ct);
        return id is not null ? new ActionId(id) : Jobs.Refused(code);
    }
}
