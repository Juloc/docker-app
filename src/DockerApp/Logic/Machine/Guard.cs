using DockerApp.Stacks;

namespace DockerApp.Machine;

/// <summary>What a name stands for in the guard: an ordinary stack or container, a part of the machine's core (<see cref="Core.Names"/> and <c>DOCKER_PROTECTED</c>), or the app itself (its own container and project). The app itself wins over the core.</summary>
public enum Standing { Other = 0, Core = 1, Self = 2 }

/// <summary>
/// Who asks for a change: a person's click (<see cref="Person"/>). Everything that is not a person's click (a tool of a model, a schedule, a batch) is <see cref="Tool"/>. The default value is the tool, so a caller that says nothing is the strict one.
/// <see cref="Confirmed"/> is kept for the questions that remain outside the guard (deleting data); the guard itself asks nothing any more (decision 165).
/// </summary>
public readonly record struct Asker(bool Person, bool Confirmed = false)
{
    public static readonly Asker Tool = default;

    /// <summary>A person's click; <paramref name="confirmed"/> is true after the question page was answered with yes.</summary>
    public static Asker Click(bool confirmed) => new(true, confirmed);
}

/// <summary>
/// The guard (decision 100, changed by 165), as pure functions: who may do what to the app itself, the core and other stacks. The rules:
/// <list type="bullet">
/// <item>The app's own stack and containers (<see cref="Standing.Self"/>): a person may start, restart and pull, and read the logs; stop, down, pause, remove, forget, take over and update by Compose are refused (<c>self_stop</c>; the update keeps its own
/// code <c>self_update_by_core_program</c>), because the app cannot bring itself back.</item>
/// <item>A core stack (<see cref="Standing.Core"/>) and every other stack: a person's click does the action at once, with no question (decision 165, owner 2026-12-15: a confirmation only where data is deleted for good).</item>
/// <item>A tool (not a person's click) keeps today's rule: core and self are refused (<c>protected</c>), and no tool takes a stack down, forgets it or takes it into the store.</item>
/// </list>
/// Whether the app can tell which container is its own is not decided here: that stays fail closed in the access layer (<c>self_unknown</c>).
/// </summary>
public static class Guard
{
    /// <summary>The verbs of the guard: the ones of an action (<c>start</c>, <c>stop</c>, <c>restart</c>, <c>pause</c>, <c>unpause</c>) and of the stack calls (<c>pull</c>, <c>update</c>, <c>down</c>, <c>remove</c>).</summary>
    public static readonly string[] Verbs = ["start", "stop", "restart", "pause", "unpause", "pull", "update", "down", "remove", "forget", "take_over"];

    private static readonly string[] PersonOnly = ["down", "forget", "take_over"];
    private static readonly string[] SelfRefuses = ["stop", "down", "pause", "remove", "forget", "take_over"];

    /// <summary>The standing of a container (its name and its Compose project) given the protected names and the names of the app's own container and project (null: not known).</summary>
    public static Standing StandingOf(IReadOnlySet<string> protectedNames, IReadOnlySet<string>? own, string name, string? stack) =>
        own is not null && Protection.Covers(own, name, stack) ? Standing.Self
        : Protection.Covers(protectedNames, name, stack) || stack is not null && Core.Names.Contains(stack) || Core.Names.Contains(name) ? Standing.Core
        : Standing.Other;

    /// <summary>The standing of a stack by its name only (a Compose project that is not shown as containers): the app's own project and the core names.</summary>
    public static Standing StandingOfStack(IReadOnlySet<string> protectedNames, string stack) =>
        stack == ComposeContext.SelfStack ? Standing.Self : protectedNames.Contains(stack) || Core.Names.Contains(stack) ? Standing.Core : Standing.Other;

    /// <summary>The code that refuses <paramref name="verb"/> on something of this <paramref name="standing"/> for this <paramref name="by"/>, or null when it may go on.</summary>
    public static string? Refusal(Standing standing, string verb, Asker by)
    {
        if (standing != Standing.Other && !by.Person) return "protected";
        switch (standing)
        {
            case Standing.Self:
                if (verb == "update") return "self_update_by_core_program";
                return SelfRefuses.Contains(verb) ? "self_stop" : null;
            case Standing.Core:
                return null;                                                                                  // a person's click is the yes (decision 165): no question for the core either
            default:
                return PersonOnly.Contains(verb) && !by.Person ? "protected" : null;                          // a tool never takes a stack down, forgets it or takes it into the store
        }
    }

    /// <summary>The code that closes a log: the log of the core and of the app itself may hold setup codes, so only a caller who may write reads it (<paramref name="trusted"/>).</summary>
    public static string? LogRefusal(Standing standing, bool trusted) => standing != Standing.Other && !trusted ? "protected" : null;

    /// <summary>The code that closes a terminal: never the app's own (it could stop itself from there), the core's only for a person.</summary>
    public static string? TerminalRefusal(Standing standing, bool person) => standing == Standing.Self || standing == Standing.Core && !person ? "protected" : null;

}
