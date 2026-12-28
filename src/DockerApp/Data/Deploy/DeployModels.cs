namespace DockerApp.Deploy;

/// <summary>
/// One Compose project or kept stack, as the deploy tools list it: its kind (core, family, foreign), whether it is protected (no tool changes it), whether a health row is set (then only the guarded update changes it), the version that runs (a kept stack),
/// and what runs of it. <c>Kept</c> says whether the app keeps its file; <c>State</c> is running, partial, stopped or absent; <c>Running</c> of <c>Total</c> containers; <c>ConfigFiles</c> are the files it was started with (at most ten); <c>Reach</c> is
/// <c>kept</c>, <c>in_place</c> (the app reads its files where they are) or <c>engine_only</c> (only pull and down by the engine; no update).
/// </summary>
public sealed record StackSummary(string Name, string Kind, bool Protected, bool HasHealth, int? Version, int Containers, bool Healthy,
    bool Kept = true, string State = "absent", int Running = 0, int Total = 0, IReadOnlyList<string>? ConfigFiles = null, string Reach = "kept");

/// <summary>Every Compose project of the machine and every stack the app keeps (at most 200).</summary>
public sealed record StackList(IReadOnlyList<StackSummary> Stacks);

/// <summary>One service whose image reference changes: the references only, never an environment value, a mount or a command.</summary>
public sealed record ImageChange(string Service, string Old, string New);

/// <summary>What deploying a version of a stack would change, and whether a version runs now.</summary>
public sealed record StackPlan(int Version, IReadOnlyList<ImageChange> Changes, bool Baseline);

/// <summary>What a pull or a down did: the stack, the verb, how far the app reached it (<c>kept</c>, <c>in_place</c>, <c>engine_only</c>) and how many containers or images it worked on.</summary>
public sealed record StackDone(string Stack, string Verb, string Reach, int Count, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] Guid Id = default);

/// <summary>The input of a person's pull, update or down: the stack, and the yes to the guard's question (<c>confirm_core</c>, <c>confirm_down</c>).</summary>
public sealed record StackCallInput(string Stack, bool Confirmed = false, bool SkipBackup = false);

/// <summary>The input of the tools that take one stack (the way back).</summary>
public sealed record StackInput(string Stack);

/// <summary>The input of an update: the stack, optionally a version of it (the one that runs when left out). A <c>dump_taken</c> that an old caller still sends is ignored (decision 164).</summary>
public sealed record UpdateInput(string Stack, int? Version = null);

/// <summary>What an update did, or (guarded) what it started: the job to ask about, the version and the changes.</summary>
public sealed record DeployStarted(string Job, string Stack, int Version, bool Guarded, IReadOnlyList<ImageChange> Changes, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] Guid Id = default);

/// <summary>The job to ask about; left out, the last job of this app since it started.</summary>
public sealed record JobInput(string? Job = null);

/// <summary>A deploy as it stands: running, ok, failed (with the code why), rolled_back, rollback_failed or guard_error, its steps and the last lines of the watch (cut, no colour codes).</summary>
public sealed record DeployState(string Job, string Stack, string State, IReadOnlyList<string> Log, IReadOnlyList<DeployStep> Steps, string? Code);

/// <summary>One step of a deploy: <c>pull</c>, <c>up</c> or <c>wait</c>, and its state: <c>wait</c>, <c>running</c> (a pull that goes on), <c>done</c> or <c>failed</c>.</summary>
public sealed record DeployStep(string Step, string State);

/// <summary>The input of the container tools.</summary>
public sealed record ContainerInput(string Name);

/// <summary>The input of the log tool.</summary>
public sealed record LogsInput(string Name, int Lines = 50);

/// <summary>The last lines of a container's log; for an AI the secrets are hidden as <c>***</c> and <c>Masked</c> says how many values (decision 179).</summary>
public sealed record LogLines(IReadOnlyList<string> Lines, int? Masked = null);

// ---- slice 4: editing a stack and its versions (decision 72)

/// <summary>A new text of a stack's Compose file to be looked at, from the version it starts from (the one that runs when left out).</summary>
public sealed record StackTextInput(string Stack, string Compose, int? BaseVersion = null);

/// <summary>A new text to save as the next version and roll out: <c>BaseVersion</c> is the version the edit started from (a newer one since is refused: <c>stale_base</c>).</summary>
public sealed record StackSaveInput(string Stack, string Compose, string? Note = null, int? BaseVersion = null);

/// <summary>A version to put back as a NEW version (history is never deleted).</summary>
public sealed record RestoreInput(string Stack, int Version, bool WithData = false, bool SkipBackup = false);

/// <summary>What a new text would come to: the text itself, what the check says (refusals, warnings, what an exception allows), the images that would change, the difference to the version it starts from. <c>Masked</c> (an AI's answer only) is how many secret values were hidden as <c>***</c> in the text and the difference.</summary>
public sealed record EditPreview(string Compose, int BaseVersion, IReadOnlyList<DockerApp.Stacks.Finding> Refusals, IReadOnlyList<DockerApp.Stacks.Finding> Warnings, IReadOnlyList<DockerApp.Stacks.Finding> Allowed,
    IReadOnlyList<ImageChange> Changes, IReadOnlyList<DockerApp.Stacks.DiffLine> Diff, int Added, int Removed, bool Guarded, int? Masked = null)
{
    public bool Ok => Refusals.Count == 0;

    /// <summary>The form's new values for .env, sealed (only the pages' own services open it); null when there are none.</summary>
    public string? Sealed { get; init; }
}

/// <summary>
/// What was saved: the number of the version, and the job of its roll-out (it is started and answers at once; <c>deploy_status</c> follows it) or why it did not start (the version stays saved). <see cref="Outcome"/> is null for a new version; <c>nothing_changed</c> when the text
/// and the settings equal the newest version and it already runs (nothing is saved or rolled out); <c>existing_version</c> when they equal a newest version that has not run: nothing new is saved, that version is rolled out (a retry after a timeout is safe).
/// </summary>
public sealed record SaveResult(int Version, DeployStarted? Deploy, string? DeployError, string? Outcome = null, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] Guid Id = default);

/// <summary>
/// What the undo of a change did (decision 205): the stack, what was put back (<c>version</c> or <c>down</c>), the version that is rolled out again (a way back of versions) and the job to ask about (<c>deploy_status</c>).
/// </summary>
public sealed record UndoDone(string Stack, string What, int? Version, string? Job);
