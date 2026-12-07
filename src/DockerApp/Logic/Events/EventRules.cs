using System.Globalization;
using DockerApp.Machine;

namespace DockerApp.Events;

/// <summary>
/// The rules of the events, pure (slice 7, decision 75): the words of the kinds, the settings and their limits, and what is open. Nothing here reads a clock, a socket or the database.
/// </summary>
public static class EventRules
{
    public const string PushCrashKey = "events.push.crash", PushOomKey = "events.push.oom", PushUnhealthyKey = "events.push.unhealthy", PushLoopKey = "events.push.restartloop",
        RepeatMinutesKey = "events.repeat.minutes", LoopRestartsKey = "events.loop.restarts", LoopMinutesKey = "events.loop.minutes";

    public const int DefaultRepeat = 10, MaxRepeat = 1440, DefaultLoopRestarts = 3, MinLoopRestarts = 2, MaxLoopRestarts = 20, DefaultLoopMinutes = 10, MaxLoopMinutes = 120;

    /// <summary>How long an unseen event stays in "needs a look": a week; an older one is in the history only.</summary>
    public static readonly TimeSpan OpenFor = TimeSpan.FromDays(7);

    /// <summary>The history line's action for a kind.</summary>
    public static string Action(EventKind kind) => "event." + Word(kind);

    public static string Word(EventKind kind) => kind switch { EventKind.Crash => "crash", EventKind.Oom => "oom", EventKind.Unhealthy => "unhealthy", _ => "restart_loop" };

    /// <summary>The result of the history line: a fixed word that has a text (and counts as a failure on the page "History").</summary>
    public static string Result(EventKind kind) => kind switch { EventKind.Crash => "crashed", EventKind.Oom => "oom", EventKind.Unhealthy => "unhealthy", _ => "restart_loop" };

    public static EventKind? KindOf(string action) => action switch
    {
        "event.crash" => EventKind.Crash, "event.oom" => EventKind.Oom, "event.unhealthy" => EventKind.Unhealthy, "event.restart_loop" => EventKind.RestartLoop, _ => null,
    };

    /// <summary>Whether a line of the history is an event of Docker.</summary>
    public static bool IsEvent(string action) => KindOf(action) is not null;

    /// <summary>How bad a kind is: an unhealthy check and a crash are red, the others amber.</summary>
    public static string Severity(EventKind kind) => kind is EventKind.Crash or EventKind.Unhealthy ? "danger" : "warn";

    /// <summary>The worst first, then the newest.</summary>
    public static int Order(EventKind kind) => kind switch { EventKind.Unhealthy => 0, EventKind.Crash => 1, EventKind.Oom => 2, _ => 3 };

    /// <summary>The settings from the stored installation settings (JSON by key); anything missing or unreadable is the default, a wrong number is clamped. Every kind pushes by default.</summary>
    public static EventSettings Read(IReadOnlyDictionary<string, string> stored)
    {
        bool Flag(string key) => !stored.TryGetValue(key, out var json) || json.Trim() != "false";
        return new EventSettings(Flag(PushCrashKey), Flag(PushOomKey), Flag(PushUnhealthyKey), Flag(PushLoopKey), Int(stored, RepeatMinutesKey, 1, MaxRepeat, DefaultRepeat),
            Int(stored, LoopRestartsKey, MinLoopRestarts, MaxLoopRestarts, DefaultLoopRestarts), Int(stored, LoopMinutesKey, 1, MaxLoopMinutes, DefaultLoopMinutes));
    }

    private static int Int(IReadOnlyDictionary<string, string> stored, string key, int min, int max, int fallback) =>
        stored.TryGetValue(key, out var json) && int.TryParse(json, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, min, max) : fallback;

    /// <summary>
    /// The open events to show next to what the live look already says: an event of a container that is in the live list is left out (the live row says the same and is the one to look at); it stays open and comes back when the container is in order.
    /// </summary>
    public static IReadOnlyList<NeedEvent> Shown(IReadOnlyList<NeedEvent> open, IReadOnlyList<LookItem> look)
    {
        var live = look.Select(l => l.Container.Name).ToHashSet(StringComparer.Ordinal);
        return [.. open.Where(e => !live.Contains(e.Container)).OrderBy(e => Order(e.Kind)).ThenByDescending(e => e.At)];
    }
}
