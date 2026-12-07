using DockerApp.Stacks;

namespace DockerApp.Versions;

/// <summary>A stack and optionally one of its versions (the one that runs when left out).</summary>
public sealed record StackVersionIn(string Stack, int? Version = null);

/// <summary>One version in the list: who made it and why, and whether it runs now. Never its settings.</summary>
public sealed record VersionRow(int Version, DateTimeOffset At, string AuthorKind, string AuthorId, string Note, bool Current, string? Image);

/// <summary>The versions of a stack, newest first.</summary>
public sealed record VersionList(string Stack, int? Current, string Kind, IReadOnlyList<VersionRow> Rows, bool Guarded);

/// <summary>One version's file against the one that runs, as hunks of a difference.</summary>
public sealed record VersionView(string Stack, VersionRow Row, string Compose, int? Current, IReadOnlyList<DiffLine> Diff, int Added, int Removed, bool Guarded);

/// <summary>The file a stack is edited from: its text, who made it, and the form of it (the services, or why the form cannot be offered: the text view always can).</summary>
public sealed record StackFile(string Stack, string Kind, VersionRow Row, string Compose, string? Why, IReadOnlyList<ServiceModel> Services, bool Guarded);

/// <summary>What the form sends: the version the edit starts from and, for each service, what it wants (a field left null is not touched).</summary>
public sealed record StackFormInput(string Stack, int? BaseVersion, IReadOnlyList<ServiceEdit> Edits);
