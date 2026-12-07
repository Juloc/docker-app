using Base.Core;
using Base.Service;
using DockerApp.Docker;
using DockerApp.Stacks;

namespace DockerApp.Machine;

/// <summary>The filter of the stack list: a kind (family, foreign, core) and a word in the name. Both come from the address, so the page works without script.</summary>
public sealed record StackFilter(string? Kind = null, string? Query = null);

/// <summary>
/// The first page and the page of the stacks in one read: the last look at the machine and at the load (from memory), the app's own table of stacks (one read of the request's connection) and the protected list of the machine. Nothing
/// here asks Docker. A page that shows the load says so, and the worker then looks every 5 seconds (DECISIONS 35).
/// </summary>
[NoTool("it only feeds the pages")]
public sealed class ReadOverview(MachineSnapshot machine, LoadSnapshot load, StackStore stacks, DockerAccess docker) : Service<StackFilter, OverviewView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(StackFilter input) => input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : null;

    protected override async ValueTask<Result<OverviewView>> Run(Call<StackFilter> c)
    {
        load.Touch();
        var view = machine.Current;
        return OverviewBuild.Overview(view, load.Current, await stacks.ListAsync(c.Sql, c.Ct), docker.Shielded(view), OverviewBuild.ParseKind(c.In.Kind), c.In.Query);
    }
}

/// <summary>The name of a stack.</summary>
public sealed record StackName(string Name);

/// <summary>One stack with its containers, their load, its volumes and its row of the app's table; not found when no container of it is shown.</summary>
[NoTool("it only feeds the page of a stack")]
public sealed class ReadStackDetail(MachineSnapshot machine, LoadSnapshot load, StackStore stacks, DockerAccess docker) : Service<StackName, StackDetail>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(StackName input) => EngineNames.IsPlain(input.Name) ? null : Error.NotFound();

    protected override async ValueTask<Result<StackDetail>> Run(Call<StackName> c)
    {
        load.Touch();
        var view = machine.Current;
        if (StackMath.Find(view, c.In.Name) is not { } stack) return Error.NotFound();
        var rows = await stacks.ListAsync(c.Sql, c.Ct);
        var now = load.Current;
        return new StackDetail(view.Error, OverviewBuild.Line(stack, now, rows, docker.Shielded(view)), stack, now.Containers, now.Host, OverviewBuild.VolumesOf(stack.Name, view.Storage), rows.FirstOrDefault(r => r.Name == stack.Name));
    }
}
