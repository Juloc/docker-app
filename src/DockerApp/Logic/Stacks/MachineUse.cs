namespace DockerApp.Stacks;

/// <summary>
/// Another stack's container on one network (null stack: a container made by hand): every name it answers to there (<see cref="Names"/>), and of those the ones that are its own (container name, host name, alias) rather than the
/// service name that many stacks share (<see cref="OwnNames"/>). Compared without case.
/// </summary>
public sealed record Neighbor(string? Stack, IReadOnlySet<string> Names, IReadOnlySet<string> OwnNames);

/// <summary>
/// What the machine says of one volume or network that exists: the Compose project Docker recorded on it and the stacks whose containers use it. A network also has the other stacks' containers on it (<see cref="Neighbors"/>);
/// a volume has the folder where it lies (<see cref="Path"/>).
/// </summary>
public sealed record ResourceUse(string? Project, IReadOnlySet<string> Users, string? Path = null, IReadOnlyList<Neighbor>? Neighbors = null)
{
    /// <summary>It belongs to another stack: it carries that stack's project label, or only other stacks' containers use it. One that carries no label and that nobody uses belongs to nobody.</summary>
    public bool ForeignTo(string stack) => Project != stack && !Users.Contains(stack) && (Project is not null || Users.Count > 0);

    /// <summary>
    /// A network that is another stack's, so that names on it are not this stack's to give: another stack uses it, or it carries another project's label and this stack is not on it (<paramref name="mine"/>: it asks for it already).
    /// A network only this stack uses is its own, whatever older project name is on it.
    /// </summary>
    public bool OfAnother(string stack, bool mine) => Project != stack && (UsedByOthers(stack) || Project is not null && !mine && !Users.Contains(stack));

    public bool UsedByOthers(string stack) => Users.Any(u => u != stack);
}

/// <summary>
/// What a stack already asks for, from the version that runs and from its containers: nothing in here is new, so the rules of decision 209 let it stay. A word on a network is a name or address a service has there (its own
/// service name too, which says that it is on that network).
/// </summary>
public sealed class Declared
{
    private readonly HashSet<string> _all = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(params string[] parts) => string.Join('\n', parts);

    public void Word(string service, string network, string word) => _all.Add(Key("word", service, network, word));

    public void ContainerName(string service, string name) => _all.Add(Key("container", service, name));

    public void Volume(string name) => _all.Add(Key("volume", name));

    public void Network(string name) => _all.Add(Key("network", name));

    public bool HasWord(string service, string network, string word) => _all.Contains(Key("word", service, network, word));

    /// <summary>Whether the service is on the network of this name already.</summary>
    public bool Joins(string service, string network) => HasWord(service, network, service);

    public bool HasContainerName(string service, string name) => _all.Contains(Key("container", service, name));

    public bool HasVolume(string name) => _all.Contains(Key("volume", name));

    public bool HasNetwork(string name) => _all.Contains(Key("network", name));
}

/// <summary>
/// What the check (<see cref="ComposeCheck"/>) is told of the machine: the volumes and networks a file names that exist, by their real names, the other stacks' names, and what the stack already asks for. One that does not exist is
/// not listed.
/// </summary>
public sealed record MachineUse(IReadOnlyDictionary<string, ResourceUse> Volumes, IReadOnlyDictionary<string, ResourceUse> Networks, IReadOnlySet<string>? Stacks = null)
{
    public Declared Before { get; init; } = new();
}

/// <summary>The real names a rendered file asks for: the named volumes its services mount and the networks it declares.</summary>
public sealed record NamedResources(IReadOnlySet<string> Volumes, IReadOnlySet<string> Networks);
