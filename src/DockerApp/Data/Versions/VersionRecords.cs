using DockerApp.Deploy;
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

// ---- the settings of a stack (decisions 89, 264)

/// <summary>A stack and the one secret whose value may be shown (<c>service/NAME</c>, <c>/NAME</c> for a variable of no service; every other secret stays masked).</summary>
public sealed record StackSettingsIn(string Stack, string? Show = null, string? Service = null, string? Name = null);

/// <summary>The settings of the version that runs (<see cref="Version"/> null: a stack the app does not keep yet). <see cref="Why"/>: the file can only be read as text; <see cref="EnvWhy"/>: the .env cannot be changed here.</summary>
public sealed record StackSettingsView(string Stack, int? Version, string? Why, string? EnvWhy, StackSettings Settings, bool Guarded)
{
    /// <summary>With a variable asked: the places of the file that would still name it after it is removed (decision 258).</summary>
    public IReadOnlyList<EnvPlace> Places { get; init; } = [];
}

/// <summary>One change from a window, started from <see cref="BaseVersion"/>; <see cref="Sure"/> answers the question about what would be lost.</summary>
public sealed record SettingSaveInput(string Stack, SettingChange Change, int? BaseVersion, bool Sure = false);

/// <summary>What a change came to: saved; or refused by the check; or a question first (what would be lost as <c>service word</c>, or an older image would start).</summary>
public sealed record SettingSaved(SaveResult? Saved, IReadOnlyList<Finding> Refusals, IReadOnlyList<string> Loses, bool Older)
{
    /// <summary>How the roll-out ended while the save waited for it (<c>ok</c>, <c>failed</c> and the other ends of a job); null: it still runs, or there was none.</summary>
    public string? End { get; init; }
}
