namespace DockerApp.Machine;

/// <summary>Why a container needs a look, from a closed set (the page chooses its words from it).</summary>
public enum LookReason { Unhealthy, Crashed, OutOfMemory, Restarting, Paused, Other }

/// <summary>A container that needs a look, and the stack it is in.</summary>
public sealed record LookItem(string Stack, ContainerRow Container, LookReason Reason);

/// <summary>What a stack's state tag says: its kind (<c>ok</c>, <c>warn</c>, <c>danger</c>, <c>off</c>), the text key, the icon, and a count (how often it was restarted) when the words have one.</summary>
public sealed record StackTag(string Kind, string TextKey, string Icon, int Count = 0);

/// <summary>
/// The rule of "needs a look" and the tag of a stack (pure). A container needs a look when it is not in order (<see cref="ContainerRow.Fine"/>): an unhealthy check, a crash, an out-of-memory kill, a restart loop, a pause. A newer image is
/// not a reason to look (it is a hint of its own).
/// </summary>
public static class Attention
{
    public static LookReason? ReasonOf(ContainerRow c)
    {
        if (c.Fine) return null;
        if (c.Health == "unhealthy") return LookReason.Unhealthy;
        if (c.OomKilled) return LookReason.OutOfMemory;
        if (c.State == "exited" && c.ExitCode != 0) return LookReason.Crashed;
        return c.State switch { "restarting" => LookReason.Restarting, "paused" => LookReason.Paused, _ => LookReason.Other };
    }

    private static int Severity(LookReason r) => r switch { LookReason.Unhealthy => 0, LookReason.Crashed => 1, LookReason.OutOfMemory => 2, LookReason.Restarting => 3, LookReason.Paused => 4, _ => 5 };

    /// <summary>Every container that needs a look, the worst first, then by stack and name.</summary>
    public static IReadOnlyList<LookItem> Of(MachineView view) =>
        [.. view.Stacks.SelectMany(s => s.Containers.Select(c => (s, c, r: ReasonOf(c)))).Where(x => x.r is not null)
            .Select(x => new LookItem(x.s.Name, x.c, x.r!.Value))
            .OrderBy(i => Severity(i.Reason)).ThenBy(i => i.Stack, StringComparer.Ordinal).ThenBy(i => i.Container.Name, StringComparer.Ordinal)];

    private static StackTag ForReason(LookReason reason, int restarts) => reason switch
    {
        LookReason.Unhealthy => new("danger", "state.tag.unhealthy", "alert"),
        LookReason.Crashed => new("danger", "state.tag.crashed", "alert"),
        LookReason.OutOfMemory => new("warn", "state.tag.oom", "memory"),
        LookReason.Restarting => new("warn", "state.tag.restarting", "refresh", restarts),
        LookReason.Paused => new("warn", "state.tag.paused", "pause"),
        _ => new("warn", "state.tag.other", "alert"),
    };

    /// <summary>The tag of one container: what is wrong with it, else stopped, else running.</summary>
    public static StackTag TagOf(ContainerRow c) =>
        ReasonOf(c) is { } r ? ForReason(r, c.Restarts) : c.Running ? new("ok", "state.tag.running", "check-circle") : c.Finished ? new("off", "state.tag.finished", "check") : new("off", "state.tag.stopped", "pause");

    /// <summary>The tag of a stack: its worst container decides; nothing runs: off; some stopped on purpose: a warning; else in order.</summary>
    public static StackTag TagOf(StackView stack)
    {
        var items = stack.Containers.Select(c => (c, r: ReasonOf(c))).Where(x => x.r is not null).OrderBy(x => Severity(x.r!.Value)).ToList();
        if (items.Count > 0) return ForReason(items[0].r!.Value, stack.Containers.Sum(c => c.Restarts));
        if (stack.Containers.Count == 0 || stack.Containers.All(c => !c.Running)) return new("off", "state.tag.stopped", "pause");
        if (stack.Containers.Any(c => !c.Running && !c.Finished)) return new("warn", "state.tag.partly", "pause");
        return new("ok", "state.tag.running", "check-circle");
    }
}
