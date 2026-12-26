namespace Base.Accounts;

// Groups of people (decision 906).

/// <summary>A group of people, a household for example.</summary>
public sealed record PersonGroup(Guid Id, string Name);

/// <summary>A person of one of the own groups as the directory shows them: the id and the display name, and nothing else (no mail, state or sign-in).</summary>
public sealed record OwnPerson(Guid Id, string Name);
