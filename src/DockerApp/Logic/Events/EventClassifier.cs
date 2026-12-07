using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp.Events;

/// <summary>
/// What an event of the engine means (slice 7, decision 75), pure but for the little it remembers of each container (when it was last killed, last out of memory, and when it last ended): feed it the events in order and it says what is worth a line.
/// <list type="bullet">
/// <item>A <c>die</c> with an exit code other than 0 is a <b>crash</b>, unless somebody sent the container a signal just before (a <c>kill</c> event comes before the <c>die</c> of every stop, restart and kill, whoever asked: a person, Compose, this app), or the memory ran out just before (that is the out-of-memory line), or one of this app's own jobs works on the container's stack (<paramref name="ownWork"/>).</item>
/// <item>An <c>oom</c> event is always <b>out of memory</b>: an own job does not make the kernel kill a program.</item>
/// <item>A <c>health_status: unhealthy</c> is <b>unhealthy</b>, unless an own job works on the stack (a deploy waits for the check itself and takes a bad update back).</item>
/// <item>A restart loop is <paramref name="settings"/>.LoopRestarts or more endings that nobody asked for (not signalled, not own work) within LoopMinutes.</item>
/// </list>
/// Only containers the app shows (a Compose project or the family's label) count; a helper container of a copy never does.
/// </summary>
public sealed class EventClassifier
{
    public static readonly TimeSpan KillGrace = TimeSpan.FromSeconds(30), OomGrace = TimeSpan.FromSeconds(10);
    private const int MaxContainers = 2000;

    private sealed class Memory
    {
        public DateTimeOffset? Kill, Oom;
        public readonly Queue<DateTimeOffset> Ends = new();
        public DateTimeOffset Touched;
    }

    private readonly Dictionary<string, Memory> _seen = new(StringComparer.Ordinal);

    public IReadOnlyList<FoundEvent> Judge(EngineEvent e, bool ownWork, EventSettings settings)
    {
        if (e.Type != "container" || e.Name is not { } name || e.Project is null && e.App is null) return [];
        var stack = e.Project;
        if (e.Action == "destroy") { _seen.Remove(name); return []; }
        var m = Of(name, e.At);
        switch (e.Action)
        {
            case "kill":
                m.Kill = e.At;
                return [];
            case "oom":
                m.Oom = e.At;
                return [new FoundEvent(EventKind.Oom, name, stack, null, e.At)];
            case "health_status: unhealthy":
                return ownWork ? [] : [new FoundEvent(EventKind.Unhealthy, name, stack, null, e.At)];
            case "die":
                break;
            default:
                return [];
        }
        // a die that somebody asked for, or that is the work of this app, is no crash and no step of a loop
        if (ownWork || m.Kill is { } kill && Near(e.At, kill, KillGrace)) return [];
        var found = new List<FoundEvent>();
        var memory = m.Oom is { } oom && Near(e.At, oom, OomGrace);
        if (e.ExitCode is { } code && code != 0 && !memory) found.Add(new FoundEvent(EventKind.Crash, name, stack, code, e.At));
        m.Ends.Enqueue(e.At);
        while (m.Ends.Count > 0 && e.At - m.Ends.Peek() > TimeSpan.FromMinutes(settings.LoopMinutes)) m.Ends.Dequeue();
        if (m.Ends.Count >= settings.LoopRestarts) found.Add(new FoundEvent(EventKind.RestartLoop, name, stack, null, e.At));
        return found;
    }

    /// <summary>The moment <paramref name="then"/> was shortly before <paramref name="now"/> (a second ahead is the same second of a clock that counts whole seconds).</summary>
    private static bool Near(DateTimeOffset now, DateTimeOffset then, TimeSpan within) => now - then <= within && then - now <= TimeSpan.FromSeconds(1);

    private Memory Of(string name, DateTimeOffset at)
    {
        if (!_seen.TryGetValue(name, out var m))
        {
            if (_seen.Count >= MaxContainers) foreach (var old in _seen.OrderBy(p => p.Value.Touched).Take(MaxContainers / 4).Select(p => p.Key).ToList()) _seen.Remove(old);
            _seen[name] = m = new Memory();
        }
        m.Touched = at;
        return m;
    }
}
