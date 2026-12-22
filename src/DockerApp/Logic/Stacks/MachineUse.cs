namespace DockerApp.Stacks;

/// <summary>
/// What the machine says of one volume or network that exists: the Compose project Docker recorded on it and the stacks whose containers use it. A network also has the names that other stacks' containers answer to on it
/// (<see cref="Names"/>: container, service and alias, compared without case); a volume has the folder where it lies (<see cref="Path"/>).
/// </summary>
public sealed record ResourceUse(string? Project, IReadOnlySet<string> Users, string? Path = null, IReadOnlySet<string>? Names = null)
{
    /// <summary>It belongs to another stack: it carries that stack's project label, or only other stacks' containers use it. One that carries no label and that nobody uses belongs to nobody.</summary>
    public bool ForeignTo(string stack) => Project != stack && !Users.Contains(stack) && (Project is not null || Users.Count > 0);

    /// <summary>A network that is another stack's, even when this stack is on it: names on it are not this stack's to give.</summary>
    public bool OfAnother(string stack) => Project is not null ? Project != stack : Users.Any(u => u != stack);

    public bool UsedByOthers(string stack) => Users.Any(u => u != stack);
}

/// <summary>The volumes and networks a file names that exist on this machine, by their real names. What the check (<see cref="ComposeCheck"/>) is told; one that does not exist is not listed.</summary>
public sealed record MachineUse(IReadOnlyDictionary<string, ResourceUse> Volumes, IReadOnlyDictionary<string, ResourceUse> Networks)
{
    /// <summary>The same, with <paramref name="stack"/> counted as a user of what it already asked for (the version that runs, while no container of it is there to say so).</summary>
    public MachineUse AlreadyUsed(string stack, NamedResources before)
    {
        ResourceUse With(ResourceUse use) => use with { Users = use.Users.Append(stack).ToHashSet(StringComparer.Ordinal) };
        return new(Volumes.ToDictionary(v => v.Key, v => before.Volumes.Contains(v.Key) ? With(v.Value) : v.Value, StringComparer.Ordinal),
            Networks.ToDictionary(n => n.Key, n => before.Joined.Contains(n.Key) ? With(n.Value) : n.Value, StringComparer.Ordinal));
    }
}

/// <summary>The real names a rendered file asks for: the named volumes its services mount and the networks it declares (and, apart, those its services join).</summary>
public sealed record NamedResources(IReadOnlySet<string> Volumes, IReadOnlySet<string> Networks, IReadOnlySet<string> Joined);
