using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Networks;

/// <summary>
/// The networks of the machine for the pages (decision 87): each with the containers on it (and whether the app shows each, so its name is a link), whether it is one of Docker's own and whether a person may delete it now. Docker is
/// asked (one list and one look at each network), so this is an Execute read, not a database one. A word cuts the list by name, address range or container; a name gives that one network.
/// </summary>
[NoTool("it only feeds the pages; a model has list_networks")]
public sealed class ReadNetworks(DockerAccess docker, MachineSnapshot machine, TimeProvider time) : Service<NetworkFilter, NetworksView>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.read");

    protected override Error? Validate(NetworkFilter input) =>
        input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : input.Name is not null && !EngineNames.IsPlain(input.Name) ? Error.NotFound() : null;

    protected override async ValueTask<Result<NetworksView>> Run(Call<NetworkFilter> c)
    {
        var all = await docker.NetworksAsync(c.Ct);
        if (!all.Ok) return new NetworksView([], all.Code, default);
        var view = machine.Current;
        var shown = view.Stacks.SelectMany(s => s.Containers.Select(x => x.Name)).ToHashSet(StringComparer.Ordinal);
        var shielded = docker.Shielded(view);
        var lines = all.Value!.Select(n => new NetworkLine(n, [.. n.Members.Select(m => new NetworkUser(m.Name, m.Address, shown.Contains(m.Name)))], NetworkRules.IsPredefined(n.Name),
            NetworkRules.CanDelete(n, Protection.Covers(shielded, n.Name, n.Stack)))).ToList();
        if (c.In.Name is not null) return lines.FirstOrDefault(l => l.Network.Name == c.In.Name) is { } one ? new NetworksView([one], null, time.GetUtcNow()) : Error.NotFound();
        if (c.In.Query is { Length: > 0 } q)
            lines = [.. lines.Where(l => l.Network.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || l.Network.Subnet?.Contains(q, StringComparison.OrdinalIgnoreCase) == true || l.Users.Any(u => u.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))];
        return new NetworksView(lines, null, time.GetUtcNow());
    }
}

/// <summary>
/// The networks for a model: name, driver, address range, whether it is internal or one of Docker's own, and the names of the containers on it. Read only; no id and no address of a container is in the answer (the same facts as the page,
/// less than it).
/// </summary>
[Tool(Main = true)]
public sealed class ListNetworks(DockerAccess docker) : Service<None, NetworkList>
{
    // Op.Read: a model is told "read only" for it (the other read tools, container_logs too, are Reads); it asks Docker and uses no row
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override async ValueTask<Result<NetworkList>> Run(Call<None> c)
    {
        var all = await docker.NetworksAsync(c.Ct);
        if (!all.Ok) return Error.Conflict("docker_unreachable", "Docker does not answer.");
        return new NetworkList([.. all.Value!.Select(n => new NetworkSummary(n.Name, n.Driver, n.Subnet, n.Internal, NetworkRules.IsPredefined(n.Name), [.. n.Members.Select(m => m.Name)]))]);
    }
}

/// <summary>
/// Makes a network of the bridge driver, with no way out when <c>internal</c> is set (decision 87). It changes nothing that exists and a network is removed again with one click, so it is routine. A job of the <see cref="ActionRunner"/>:
/// its page shows the step, the security history and the history of the app get a line.
/// </summary>
[Tool(Main = true)]
public sealed class CreateNetwork(ActionRunner runner) : Service<NewNetwork, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(NewNetwork input) => input.Check();

    protected override async ValueTask<Result<ActionId>> Run(Call<NewNetwork> c)
    {
        var (id, code) = await runner.StartAsync(Actor.Of(c.Caller), c.Client.Address, new JobSpec("network", "create", c.In.Name) { Internal = c.In.Internal }, c.Ct);
        return id is not null ? new ActionId(id) : Jobs.Refused(code);
    }
}

/// <summary>
/// Removes a network that no container is on. Refused for Docker's own networks (bridge, host, none), for one a container is on and for one of a protected project. A network holds no data and is made again with create_network, but a
/// stack that expects it fails to start until it is, so it is DANGEROUS (SVC-02, TOOL-03): never freed, run only when the person approves this very call.
/// </summary>
[Tool(Main = true)]
public sealed class RemoveNetwork(ActionRunner runner) : Service<NetworkName, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(NetworkName input) => input.Check();

    protected override async ValueTask<Result<ActionId>> Run(Call<NetworkName> c)
    {
        var (id, code) = await runner.StartAsync(Actor.Of(c.Caller), c.Client.Address, new JobSpec("network", "remove", c.In.Name), c.Ct);
        return id is not null ? new ActionId(id) : Jobs.Refused(code);
    }
}
