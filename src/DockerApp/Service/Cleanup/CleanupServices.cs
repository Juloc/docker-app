using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Stacks;

namespace DockerApp.Cleanup;

/// <summary>
/// The preview of the clean-up (slice 3b, decision 70): what would go, with sizes, from a fresh count of Docker's disk. It removes nothing, so it is a read, but Docker is asked for a disk count, which is slow: a tool that is not a main one. The names of the stacks
/// the app keeps come from the page (which read them from the table); a tool gives none and they are read here.
/// </summary>
[Tool]
public sealed class ReadCleanup(CleanupDesk desk, StackStore stacks) : Service<CleanupIn, CleanupView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(CleanupIn input) => input.Adopted is null || input.Adopted is { Count: <= 500 } && input.Adopted.All(DockerApp.Machine.EngineNames.IsPlain) ? null : Error.Invalid("invalid", "That is not a list of stacks.");

    protected override async ValueTask<Result<CleanupView>> Run(Call<CleanupIn> c)
    {
        var adopted = c.In.Adopted is { } given ? given.ToHashSet() : (await stacks.ListAsync(c.Sql, c.Ct)).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        return await desk.PreviewAsync(adopted, c.Ct);
    }
}

/// <summary>
/// Cleans up what the groups chosen hold (slice 3b): the unused images, the stopped containers (those of a stack the app keeps only when asked: <c>stacked</c>) and the build cache. A job like the others (its page shows the steps and, at the end, what
/// was freed); a line of the history for it. Never a volume: nothing here can name one. Permission <c>docker.write</c>; not a tool (a model has run_cleanup, which the door asks the person about once).
/// </summary>
[NoTool("a person's page; a model has run_cleanup, which the door asks the person about once")]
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

/// <summary>
/// Cleans up what the groups chosen hold (decision 202): the unused images, the stopped containers (those of a stack the app keeps only with <c>stacked</c>) and the build cache. It removes things for good, so it is Dangerous: the door asks the person once and
/// that is the only question (the tool has no confirm input). Never a volume. Same job as the page's: the answer is its id, and read_action shows the steps and what was freed. read_cleanup shows first what would go.
/// </summary>
[Tool]
public sealed class RunCleanup(ActionRunner runner) : Service<CleanupStart, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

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
