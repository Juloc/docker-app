namespace DockerApp.Deploy;

/// <summary>One stack of the stack repository, as the deploy tools list it: whether it is protected (no tool changes it), whether a health row is set (then only the guarded update changes it), and what runs of it.</summary>
public sealed record StackRow(string Name, bool Protected, bool HasHealth, int Containers, bool Healthy);

/// <summary>The stacks of the repository at one commit.</summary>
public sealed record StackList(string Commit, IReadOnlyList<StackRow> Stacks);

/// <summary>One service whose image reference changes: the references only, never an environment value, a mount or a command.</summary>
public sealed record ImageChange(string Service, string Old, string New);

/// <summary>What an update of a stack would change.</summary>
public sealed record StackPlan(string Commit, IReadOnlyList<ImageChange> Changes, bool Baseline);

/// <summary>The input of the tools that take one stack.</summary>
public sealed record StackInput(string Stack);

/// <summary>The input of an update: the stack, optionally a commit of the repository (the head when left out), and for a stack with a database that a dump has been taken.</summary>
public sealed record UpdateInput(string Stack, string? Commit = null, bool DumpTaken = false);

/// <summary>What an update did, or (guarded) what it started: the job to ask about, the commit and the changes.</summary>
public sealed record DeployStarted(string Job, string Stack, string Commit, bool Guarded, IReadOnlyList<ImageChange> Changes);

/// <summary>The job to ask about; left out, the last job of this app since it started.</summary>
public sealed record JobInput(string? Job = null);

/// <summary>A guarded update as it stands: running, ok, rolled_back, rollback_failed or guard_error, and the last lines of the guard (cut, no colour codes).</summary>
public sealed record DeployState(string Job, string Stack, string State, IReadOnlyList<string> Log);

/// <summary>The input of the container tools.</summary>
public sealed record ContainerInput(string Name);

/// <summary>The input of the log tool.</summary>
public sealed record LogsInput(string Name, int Lines = 50);

/// <summary>The last lines of a container's log.</summary>
public sealed record LogLines(IReadOnlyList<string> Lines);
