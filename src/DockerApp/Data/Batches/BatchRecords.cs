using DockerApp.Actions;
using DockerApp.Copies;

namespace DockerApp.Batches;

/// <summary>
/// The same thing done to several things (slice 3b, decision 70): the scope (<c>project</c>, <c>container</c>, <c>image</c> or <c>volume</c>), the verb and the names (an image by its id without <c>sha256:</c>). At most 50, no name twice, each
/// one passes the pattern of a name.
/// </summary>
public sealed record BatchInput(string Scope, string Verb, IReadOnlyList<string> Targets);

/// <summary>One target of a batch: what it is called, how far it has come, the fixed code it ended with (null while it runs and when it worked) and the job that did it (its page shows the steps).</summary>
public sealed record BatchItem(string Target, string Label, StepState State, string? Code, string? JobId);

/// <summary>A batch as its page shows it (from memory; nothing here asks Docker).</summary>
public sealed record BatchView(string Id, string Scope, string Verb, string Person, IReadOnlyList<BatchItem> Items, DateTimeOffset Started, DateTimeOffset? Finished)
{
    public bool Done => Finished is not null;
    public int Ended => Items.Count(i => i.State is StepState.Done or StepState.Failed);
    public int Worked => Items.Count(i => i.State == StepState.Done);
    public int Failed => Items.Count(i => i.State == StepState.Failed);
    public int Percent => Items.Count == 0 ? 100 : (int)Math.Clamp(100.0 * Ended / Items.Count, 0, 100);
}

/// <summary>One target on the question before a batch: its name, its words, why it is left out (a fixed code) and its size (-1: none or not known).</summary>
public sealed record BulkTarget(string Target, string Label, string? Refusal, long Size = -1);

/// <summary>What the question before a batch shows: every target with its refusal, and for copies the room in the backup folder and how many days a copy is kept.</summary>
public sealed record BulkAsk(string Scope, string Verb, IReadOnlyList<BulkTarget> Targets, BackupSpace Space, int KeepDays)
{
    public IReadOnlyList<BulkTarget> Allowed => [.. Targets.Where(t => t.Refusal is null)];
    public long AllowedBytes => Allowed.Where(t => t.Size > 0).Sum(t => t.Size);
}
