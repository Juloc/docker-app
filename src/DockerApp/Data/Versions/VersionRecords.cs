using DockerApp.Stacks;

namespace DockerApp.Versions;

/// <summary>A stack and optionally one of its versions (the one that runs when left out).</summary>
public sealed record StackVersionIn(string Stack, int? Version = null);

/// <summary>One version in the list: who made it and why, and whether it runs now. Never its settings.</summary>
public sealed record VersionRow(int Version, DateTimeOffset At, string AuthorKind, string AuthorId, string Note, bool Current, string? Image, bool Point = false);

/// <summary>The versions of a stack, newest first.</summary>
public sealed record VersionList(string Stack, int? Current, string Kind, IReadOnlyList<VersionRow> Rows, bool Guarded, string? Address = null, string? Reach = null);

/// <summary>One version's file against the one that runs, as hunks of a difference.</summary>
public sealed record VersionView(string Stack, VersionRow Row, string Compose, int? Current, IReadOnlyList<DiffLine> Diff, int Added, int Removed, bool Guarded, DateTimeOffset? PointAt = null);

/// <summary>The file a stack is edited from: its text, who made it, and the form of it (the services, or why the form cannot be offered: the text view always can).</summary>
public sealed record StackFile(string Stack, string Kind, VersionRow Row, string Compose, string? Why, IReadOnlyList<ServiceModel> Services, bool Guarded, bool Kept = true, bool Rebuilt = false);

/// <summary>The file of a live stack that the app does not keep (F32): what runs now, read from its file (reach in place) or rebuilt from the containers. It is the basis of a first edit, which takes the stack over (decision 103).</summary>
public sealed record Unkept(string Compose, string Env, string Kind, bool Rebuilt);

/// <summary>What the form sends: the version the edit starts from and, for each service, what it wants (a field left null is not touched).</summary>
public sealed record StackFormInput(string Stack, int? BaseVersion, IReadOnlyList<ServiceEdit> Edits);

/// <summary>The text the form made, with its new values for .env still sealed; <see cref="Note"/> is read by the save only.</summary>
public sealed record StackSealedInput(string Stack, string Compose, string Note, int? BaseVersion, string Sealed);

// ---- the settings of a stack (decision 89)

/// <summary>A stack, the variable whose value may be shown (the one named in the address; every other secret stays masked) and, for the page of one variable, its name.</summary>
public sealed record StackEnvIn(string Stack, string? Show = null, string? Name = null);

/// <summary>
/// A variable as the page shows it. <see cref="Value"/> is null for one that looks like a secret (the name has PASSWORD, SECRET, KEY, TOKEN and the like in it) unless the person asked to see exactly this one: the service never hands a secret's value to
/// a page that did not ask. <see cref="Secret"/> says it is masked or could be.
/// </summary>
public sealed record EnvRow(string Name, string? Value, bool Secret, bool Shown);

/// <summary>The settings of the version that runs: whether there is a file at all, why it cannot be edited here (<c>multiline</c>), and its variables.</summary>
public sealed record EnvView(string Stack, int Version, bool Exists, string? Why, IReadOnlyList<EnvRow> Rows, bool Guarded)
{
    /// <summary>The services of the file, for the choice of a new variable; empty when the file cannot be read by the form.</summary>
    public IReadOnlyList<string> Services { get; init; } = [];

    /// <summary>With a name asked: removing it also takes the line <c>NAME: ${NAME}</c> out of the file.</summary>
    public bool Listed { get; init; }

    /// <summary>With a name asked: the places of the file that would still name it after it is removed.</summary>
    public IReadOnlyList<EnvPlace> Places { get; init; } = [];
}

/// <summary>
/// One change of the settings: <c>add</c> a new variable, <c>set</c> a value of one that exists, <c>remove</c> one. The value is never kept anywhere but in the sealed version. <see cref="Service"/> is, for <c>add</c>, the service that gets
/// <c>NAME: ${NAME}</c> in the file (<see cref="EveryService"/>: each of them; null: the only one).
/// </summary>
public sealed record EnvSaveInput(string Stack, string Op, string Name, string? Value, int? BaseVersion, string? Service = null)
{
    public static readonly string[] Ops = ["add", "set", "remove"];
    public const string EveryService = "*";
}
