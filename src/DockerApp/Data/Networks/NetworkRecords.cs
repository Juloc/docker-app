using Base.Core;
using DockerApp.Machine;

namespace DockerApp.Networks;

/// <summary>A container that is on a network, and its address there.</summary>
public sealed record NetworkMember(string Name, string? Address);

/// <summary>
/// A network as <c>docker network inspect</c> says it (slice N, decision 87): the checked name and id, the driver, the first address range, whether it is internal (no way out), the Compose project that made it, and the
/// containers on it. Every field is read by name and checked against a pattern where the answer is read (<see cref="DockerApp.Docker.EngineParse.Network"/>).
/// </summary>
public sealed record NetworkFacts(string Id, string Name, string? Driver, string? Subnet, bool Internal, string? Stack, IReadOnlyList<NetworkMember> Members, string? IpRange = null);

/// <summary>A container of a network row: whether the app shows it (then its name is a link to its page).</summary>
public sealed record NetworkUser(string Name, string? Address, bool Shown);

/// <summary>A row of the networks list: the network, who is on it, whether it is one of Docker's own and whether a person may delete it now.</summary>
public sealed record NetworkLine(NetworkFacts Network, IReadOnlyList<NetworkUser> Users, bool Predefined, bool CanDelete);

/// <summary>What the networks page and a network's page show. <see cref="Error"/> is a fixed code when Docker did not answer.</summary>
public sealed record NetworksView(IReadOnlyList<NetworkLine> Lines, string? Error, DateTimeOffset At)
{
    public static readonly NetworksView NotRead = new([], null, default);
}

/// <summary>The input of the networks read: a word to look for in the name (the list), or one network's name (its page).</summary>
public sealed record NetworkFilter(string? Query, string? Name = null);

/// <summary>The name of a network (a service input; checked as a name that may go to Docker).</summary>
public sealed record NetworkName(string Name)
{
    public Error? Check()
    {
        var v = new Validator();
        if (!EngineNames.IsPlain(Name)) v.Fail("name", Validator.NotValid);
        return v.Error;
    }
}

/// <summary>A new network: its name, and whether it has no way out (<c>internal</c>).</summary>
public sealed record NewNetwork(string Name, bool Internal)
{
    public Error? Check()
    {
        var v = new Validator();
        if (!NetworkRules.ValidName(Name)) v.Fail("name", Validator.NotValid);
        return v.Error;
    }
}

/// <summary>The lean list a tool gives: nothing a model should not see (no id, no address of a container).</summary>
public sealed record NetworkSummary(string Name, string? Driver, string? Subnet, bool Internal, bool Predefined, IReadOnlyList<string> Containers);

/// <summary>What the list_networks tool answers.</summary>
public sealed record NetworkList(IReadOnlyList<NetworkSummary> Networks);
