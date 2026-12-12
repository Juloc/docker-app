using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>An exec that is attached: its id, the container's full id, the checked name and project, and the two directions of its terminal.</summary>
public sealed record OpenedExec(string ExecId, string ContainerId, string Name, string? Stack, ExecStream Stream);

/// <summary>
/// The terminal of slice 9 (decision 77), under the rules of the guard (decision 100): only a shown container that RUNS, never the app's own (<c>protected</c>), the core's only for a person's click (an AI gets <c>protected</c>:
/// a terminal is a way to change anything in a container), and an app that does not know which container is its own opens nothing (<c>self_unknown</c>).
/// </summary>
public sealed partial class DockerAccess
{
    /// <summary>Makes a shell in a container and attaches to it. Failures: <c>bad_value</c>, <c>not_found</c>, <c>not_running</c>, <c>protected</c>, <c>self_unknown</c>, and the engine's own codes (<c>unreachable</c>, ...).</summary>
    public async Task<EngineReply<OpenedExec>> OpenTerminalAsync(string name, CancellationToken ct, bool person = false)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<OpenedExec>.Failed("bad_value");
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return shown.Carry<OpenedExec>();
        if (shown.Value!.FirstOrDefault(c => c.Name == name) is not { } found) return EngineReply<OpenedExec>.Failed("not_found");
        if (await OwnAsync(ct) is not { } own) return EngineReply<OpenedExec>.Failed("self_unknown");
        var stack = StackOf(found.Labels);
        if (Guard.TerminalRefusal(Guard.StandingOf(Protected, own, found.Name, stack), person) is { } closed) return EngineReply<OpenedExec>.Failed(closed);
        if (found.State != "running") return EngineReply<OpenedExec>.Failed("not_running");
        var made = await _engine.CreateExecAsync(found.FullId, ct);
        if (!made.Ok) return made.Carry<OpenedExec>();
        var started = await _engine.StartExecAsync(made.Value!, ct);
        return started.Ok ? EngineReply<OpenedExec>.Done(new OpenedExec(made.Value!, found.FullId, found.Name, stack, started.Value!)) : started.Carry<OpenedExec>();
    }

    /// <summary>Whether a container may have a terminal, from the last look (no call to Docker): the page's first answer. Null when it may; else the code (<c>protected</c>, <c>not_running</c>, <c>not_found</c>).</summary>
    public string? TerminalRefusal(MachineView view, string name, bool person = false)
    {
        var row = view.Stacks.SelectMany(s => s.Containers).FirstOrDefault(c => c.Name == name);
        if (row is null) return "not_found";
        if (Guard.TerminalRefusal(Guard.StandingOf(Protected, OwnOf(view), row.Name, row.Stack), person) is { } closed) return closed;
        return row.Running ? null : "not_running";
    }

    /// <summary>Makes the exec's terminal as big as the person's screen.</summary>
    public Task<EngineReply<bool>> ResizeTerminalAsync(string execId, int rows, int cols, CancellationToken ct) => _engine.ResizeExecAsync(execId, rows, cols, ct);

    /// <summary>How an exec ended, for the line of the history.</summary>
    public Task<EngineReply<ExecState>> ExecStateAsync(string execId, CancellationToken ct) => _engine.InspectExecAsync(execId, ct);
}
