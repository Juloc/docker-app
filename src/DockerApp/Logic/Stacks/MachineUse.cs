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
/// What a stack already asks for, from every version of it that ran and from its containers: nothing in here is new, so the rules of decision 209 let it stay. A word on a network is a name or address the stack has there,
/// whichever service carried it (a renamed service keeps its host name); a service's own name too, which says that it is on that network.
/// </summary>
public sealed class Declared
{
    private readonly HashSet<string> _all = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _everything;

    public Declared() { }

    private Declared(bool everything) => _everything = everything;

    /// <summary>For the way back after a bad update: nothing counts as new, so only what hits a protected stack is left.</summary>
    public static Declared Everything() => new(true);

    private static string Key(params string[] parts) => string.Join('\n', parts);

    private bool Has(params string[] parts) => _everything || _all.Contains(Key(parts));

    public void Word(string service, string network, string word)
    {
        _all.Add(Key("word", network, word));
        _all.Add(Key("joins", service, network));
    }

    public void ContainerName(string name) => _all.Add(Key("container", name));

    public void Volume(string name) => _all.Add(Key("volume", name));

    public void Network(string name) => _all.Add(Key("network", name));

    public bool HasWord(string network, string word) => Has("word", network, word);

    /// <summary>Whether the service is on the network of this name already.</summary>
    public bool Joins(string service, string network) => Has("joins", service, network);

    public bool HasContainerName(string name) => Has("container", name);

    public bool HasVolume(string name) => Has("volume", name);

    public bool HasNetwork(string name) => Has("network", name);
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
