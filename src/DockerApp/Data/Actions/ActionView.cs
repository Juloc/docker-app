namespace DockerApp.Actions;

/// <summary>How far a step of an action has come.</summary>
public enum StepState { Wait, Run, Done, Failed }

/// <summary>One step of an action ("stop", "start" or "health"), its state, and the names of the containers it has reached so far (data, written as text).</summary>
public sealed record StepView(string Key, StepState State, string Detail);

/// <summary>One line of what Docker reported, for the little log of the action: when, which phase, which container, what happened.</summary>
public sealed record ActionLine(DateTimeOffset At, string Phase, string Name, string State);

/// <summary>
/// An action as the page shows it (running or finished). <see cref="Outcome"/> is null while it runs, then "ok" or a fixed word ("failed", "unhealthy", or a fixed code: "protected", "busy", "unreachable", ...). Nothing in it is text of
/// a caller except the target and the container names, which passed the pattern for a name (<c>EngineNames</c>).
/// </summary>
public sealed record ActionView(string Id, string Scope, string Verb, string Target, string Person, IReadOnlyList<string> Names, IReadOnlyList<StepView> Steps, IReadOnlyList<ActionLine> Log,
    DateTimeOffset Started, DateTimeOffset? Finished, string? Outcome)
{
    public bool Done => Outcome is not null;
    public bool Succeeded => Outcome == "ok";
    public int Seconds => (int)Math.Round(((Finished ?? Started) - Started).TotalSeconds);
    public int Percent => ActionPlan.Percent(Steps, Done);
}
