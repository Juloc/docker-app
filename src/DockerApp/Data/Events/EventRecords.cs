namespace DockerApp.Events;

/// <summary>What Docker told that a person should know of (slice 7, decision 75): the four kinds, by the word that is the history line's action after <c>event.</c> and the word of its result.</summary>
public enum EventKind { Crash, Oom, Unhealthy, RestartLoop }

/// <summary>The settings of the events (OPS-03), read from the stored installation settings: which kinds push a message, how long a repeat is one line, and what a restart loop is.</summary>
public sealed record EventSettings(bool PushCrash, bool PushOom, bool PushUnhealthy, bool PushLoop, int RepeatMinutes, int LoopRestarts, int LoopMinutes)
{
    public bool Pushes(EventKind kind) => kind switch { EventKind.Crash => PushCrash, EventKind.Oom => PushOom, EventKind.Unhealthy => PushUnhealthy, _ => PushLoop };
}

/// <summary>One thing the classifier found: its kind, the container and its stack (null for the family's loose containers), the exit code of a crash, and when Docker said it.</summary>
public sealed record FoundEvent(EventKind Kind, string Container, string? Stack, int? ExitCode, DateTimeOffset At);

/// <summary>What writing a found event did to the history: the line, how often it has now happened, and whether it opened a new line (a repeat of one inside the window only counts).</summary>
public sealed record RecordedEvent(long Id, int Times, bool IsNew);

/// <summary>One open event of "needs a look": a line of the history that nobody has marked as seen.</summary>
public sealed record NeedEvent(long Id, EventKind Kind, string Container, string? Stack, int Times, DateTimeOffset At);

/// <summary>A failed update that the window still holds back (slice 6): the stack, the fixed code it ended with and when.</summary>
public sealed record NeedUpdate(string Stack, string Result, DateTimeOffset At);

/// <summary>Everything besides the live state that needs a look: the open events and the held failed updates.</summary>
public sealed record NeedList(IReadOnlyList<NeedEvent> Events, IReadOnlyList<NeedUpdate> Updates)
{
    public static readonly NeedList Empty = new([], []);

    public int Count => Events.Count + Updates.Count;

    /// <summary>The part of one stack.</summary>
    public NeedList Of(string? stack) => new([.. Events.Where(e => e.Stack == stack)], [.. Updates.Where(u => u.Stack == stack)]);
}

/// <summary>A message waiting for JulOS (the outbox): what happened as a code, which container, where to look.</summary>
public sealed record OutboxMessage(long Id, DateTimeOffset At, string What, string Subject, string? Stack, string Severity, string Link, int Attempts);

/// <summary>What the outbox holds, for the settings page.</summary>
public sealed record OutboxState(int Waiting, DateTimeOffset? Oldest, bool SenderConnected);

/// <summary>The id of an event line (the page that marks it as seen).</summary>
public sealed record EventId(long Id);
