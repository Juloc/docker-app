namespace DockerApp.Actions;

/// <summary>How far a step of an action has come.</summary>
public enum StepState { Wait, Run, Done, Failed, Skipped }

/// <summary>One step of an action ("stop", "start" or "health"), its state, and the names of the containers it has reached so far (data, written as text).</summary>
public sealed record StepView(string Key, StepState State, string Detail);

/// <summary>One line of what Docker reported, for the little log of the action: when, which phase, which container, what happened.</summary>
public sealed record ActionLine(DateTimeOffset At, string Phase, string Name, string State);

/// <summary>
/// An action as the page shows it (running or finished). <see cref="Outcome"/> is null while it runs, then "ok" or a fixed word ("failed", "unhealthy", or a fixed code: "protected", "busy", "unreachable", ...). Nothing in it is text of
/// a caller except the target and the container names, which passed the pattern for a name (<c>EngineNames</c>).
/// </summary>
public sealed record ActionView(string Id, string Scope, string Verb, string Target, string Person, IReadOnlyList<string> Names, IReadOnlyList<StepView> Steps, IReadOnlyList<ActionLine> Log,
    DateTimeOffset Started, DateTimeOffset? Finished, string? Outcome, Guid? CopyId = null, long? Freed = null, string? Label = null, long? HistoryId = null)
{
    /// <summary>The time of the pre-update point this job made (decision 187), and the time of the point whose data it put back.</summary>
    public DateTimeOffset? PointAt { get; init; }
    public DateTimeOffset? BackAt { get; init; }

    /// <summary>The copies that hold the data from before the update, when a way back did not work (decision 223): file names.</summary>
    public string? Kept { get; init; }

    /// <summary>A person's job whose backup point failed: the page offers to go on without it (decision 189).</summary>
    public bool WithoutBackup { get; init; }

    public bool Done => Outcome is not null;
    public bool Succeeded => Outcome == "ok";
    public int Seconds => (int)Math.Round(((Finished ?? Started) - Started).TotalSeconds);
    public int Percent => ActionPlan.Percent(Steps, Done);
}

/// <summary>
/// What a job is asked to do: the scope (<c>container</c>, <c>project</c>, <c>volume</c>, <c>copy</c>, <c>image</c> (the target is its id without <c>sha256:</c>), <c>network</c> (the target is its name; <c>create</c> or <c>remove</c>) or <c>cleanup</c> (the target is <c>all</c>, the groups chosen are <see cref="Groups"/>)), the verb, the name it is about (a copy's id for a restore) and, for deleting a volume, whether a copy is made first. Only a person's click may say
/// <c>Copy = false</c> (decision 69, concept A.2); <see cref="CopyId"/> is the id the copy of a deletion will have (a tool is told it up front) or the copy a restore uses.
/// </summary>
public sealed record JobSpec(string Scope, string Verb, string Target, bool Copy = true, Guid? CopyId = null, IReadOnlyList<string>? Groups = null)
{
    /// <summary>For creating a network: it has no way out (decision 87).</summary>
    public bool Internal { get; init; }

    /// <summary>Started by a batch (the multi-select window): the job is not a person's click, so the guard asks it as a tool and a core stack is answered <c>protected</c> instead of a question nobody can answer (decision 100). The history still names the person who started the batch.</summary>
    public bool Batch { get; init; }

    /// <summary>A person said yes to the question of the guard (<c>confirm_core</c>, decision 100). Only a person's click can carry it; for any other actor it is ignored.</summary>
    public bool Confirmed { get; init; }
}
