using Base.Core;
using Base.Service;
using DockerApp.Stacks;

namespace DockerApp.Updates;

/// <summary>Which stack's update to skip, or to show again.</summary>
public sealed record SkipInput(string Stack, bool Undo);

/// <summary>"Skip" and "Show it again" of the updates page (decision 257). Permission <c>docker.write</c>.</summary>
[NoTool("a person's choice on the updates page; no tool for it now")]
public sealed class SkipUpdate(UpdateDesk desk) : Service<SkipInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(SkipInput input) => StackNames.IsValid(input.Stack) ? null : Error.Invalid("invalid", "That is not a stack name.");

    protected override async ValueTask<Result<None>> Run(Call<SkipInput> c) =>
        await desk.SkipAsync(Actor.Of(c.Caller), c.In.Stack, c.In.Undo, c.Ct) ? default(None) : Error.Conflict("nothing_to_do", "There is no update of this stack to skip.");
}
