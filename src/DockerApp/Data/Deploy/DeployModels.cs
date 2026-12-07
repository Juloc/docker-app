namespace DockerApp.Deploy;

/// <summary>One stack, as the deploy tools list it: its kind, whether it is protected (no tool changes it), whether a health row is set (then only the guarded update changes it), the version that runs, and what runs of it.</summary>
public sealed record StackSummary(string Name, string Kind, bool Protected, bool HasHealth, int? Version, int Containers, bool Healthy);

/// <summary>The stacks the app keeps.</summary>
public sealed record StackList(IReadOnlyList<StackSummary> Stacks);

/// <summary>One service whose image reference changes: the references only, never an environment value, a mount or a command.</summary>
public sealed record ImageChange(string Service, string Old, string New);

/// <summary>What deploying a version of a stack would change, and whether a version runs now.</summary>
public sealed record StackPlan(int Version, IReadOnlyList<ImageChange> Changes, bool Baseline);

/// <summary>The input of the tools that take one stack (the way back).</summary>
public sealed record StackInput(string Stack);

/// <summary>The input of the plan: the stack, optionally a version (the one that runs when left out).</summary>
public sealed record PlanInput(string Stack, int? Version = null);

/// <summary>The input of an update: the stack, optionally a version of it (the one that runs when left out), and for a stack with a database that a dump has been taken.</summary>
public sealed record UpdateInput(string Stack, int? Version = null, bool DumpTaken = false);

/// <summary>What an update did, or (guarded) what it started: the job to ask about, the version and the changes.</summary>
public sealed record DeployStarted(string Job, string Stack, int Version, bool Guarded, IReadOnlyList<ImageChange> Changes);

/// <summary>The job to ask about; left out, the last job of this app since it started.</summary>
public sealed record JobInput(string? Job = null);

/// <summary>A guarded update as it stands: running, ok, rolled_back, rollback_failed or guard_error, and the last lines of the watch (cut, no colour codes).</summary>
public sealed record DeployState(string Job, string Stack, string State, IReadOnlyList<string> Log);

/// <summary>The input of the container tools.</summary>
public sealed record ContainerInput(string Name);

/// <summary>The input of the log tool.</summary>
public sealed record LogsInput(string Name, int Lines = 50);

/// <summary>The last lines of a container's log.</summary>
public sealed record LogLines(IReadOnlyList<string> Lines);
