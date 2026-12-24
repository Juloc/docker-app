using Base.Core;
using Base.Service;
using DockerApp.Deploy;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Machine;

/// <summary>
/// The load of every running container and of the machine: the last look from memory, with the ten minutes of CPU behind it. A page that asks says so, and the worker then looks every 5 seconds (DECISIONS 35). Nothing here asks Docker.
/// </summary>
[Tool]
public sealed class ReadLoad(LoadSnapshot snapshot) : Service<None, LoadView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override ValueTask<Result<LoadView>> Run(Call<None> c)
    {
        snapshot.Touch();
        return ValueTask.FromResult<Result<LoadView>>(snapshot.Current);
    }
}

/// <summary>The container, and whether the person may also read the logs of protected ones (they may write: the owner and the administrator).</summary>
public sealed record LogsIn(string Name, bool Trusted = false);

/// <summary>Several containers' logs as one (decision 90): the names (2 to <see cref="LogMerge.MaxContainers"/>).</summary>
public sealed record MergedLogsIn(IReadOnlyList<string> Names, bool Trusted = false);

/// <summary>
/// The last lines of a container's log, followed live while the page is open. A log may hold what a program printed (a token, an address), so this is a read that shows secrets: it needs <c>docker.read</c> like every page here, and it is
/// never a tool for a model (TOOL-04). The name must be a plain name; the logs of the containers that are shown only.
/// </summary>
[NoTool("a log may hold a secret that a program printed")]
public sealed class ReadLogs(LogFeed feed) : Service<LogsIn, LogsView>
{
    // Docker is asked (a socket call), so this is not a database read
    public override ServiceInfo Info => new(Op.Execute, "docker.read") { Secret = true };

    protected override Error? Validate(LogsIn input) => EngineNames.IsPlain(input.Name) ? null : Error.Invalid("invalid", "That is not the name of a container.");

    protected override async ValueTask<Result<LogsView>> Run(Call<LogsIn> c) => await feed.OpenAsync(c.In.Name, c.In.Trusted, c.Ct);
}

/// <summary>The last lines of several containers merged by time, each line with its container's name in front (decision 90). Not followed live. The page's: a person who may write also reads the protected logs, and the lines are as the containers printed them.</summary>
[NoTool("a log may hold a secret that a program printed; a model has read_merged_logs, which hides secrets and never opens a protected log")]
public sealed class ReadMergedLogsByPerson(LogFeed feed) : Service<MergedLogsIn, LogsView>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.read") { Secret = true };

    protected override Error? Validate(MergedLogsIn input) =>
        input.Names.Count is >= 2 and <= LogMerge.MaxContainers && input.Names.All(EngineNames.IsPlain) ? null : Error.Invalid("invalid", "That is not a list of containers.");

    protected override async ValueTask<Result<LogsView>> Run(Call<MergedLogsIn> c) => await feed.MergedAsync(c.In.Names, c.In.Trusted, c.Ct);
}

/// <summary>The containers to read together (2 to <see cref="LogMerge.MaxContainers"/>). A tool never reads a protected container's log.</summary>
public sealed record MergedLogsToolInput(IReadOnlyList<string> Names);

/// <summary>
/// The last lines of several containers merged by time, each line with its container's name in front, as container_logs hides what a program printed: the values of the stack's own settings and of its secret-looking compose keys, and anything shaped like a password,
/// token, key or sign-in header, are shown as <c>***</c>; the answer says how many. A protected container's log is left out, as for container_logs. Docker's log reads are limited per minute.
/// </summary>
[Tool]
public sealed class ReadMergedLogs(LogFeed feed, MachineSnapshot machine, StackStore stacks) : Service<MergedLogsToolInput, LogLines>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(MergedLogsToolInput input) =>
        input.Names is { Count: >= 2 and <= LogMerge.MaxContainers } && input.Names.All(EngineNames.IsPlain) ? null : Error.Invalid("invalid", "That is not a list of 2 to " + LogMerge.MaxContainers + " containers.");

    protected override async ValueTask<Result<LogLines>> Run(Call<MergedLogsToolInput> c)
    {
        var view = await feed.MergedAsync(c.In.Names, false, c.Ct);
        if (view.Error is { } code)
            return code switch
            {
                "not_found" => Error.NotFound(),
                "protected" => Error.Conflict("protected", "The log of a protected container is closed to tools."),
                "busy" => Error.Conflict("action_busy", "Docker is busy. Try again."),
                _ => Error.Conflict("deploy_failed", "The log cannot be read now."),
            };
        // each line is hidden with what its own container's stack holds secret (decision 179); the name stands before the bar
        var stackOf = machine.Current.Stacks.SelectMany(x => x.Containers).Where(x => c.In.Names.Contains(x.Name)).ToDictionary(x => x.Name, x => x.Stack, StringComparer.Ordinal);
        var masks = new Dictionary<string, SecretMask>(StringComparer.Ordinal);
        foreach (var name in c.In.Names.Distinct(StringComparer.Ordinal)) masks[name] = await MaskSources.ForStackAsync(stacks, c.Sql, stackOf.GetValueOrDefault(name), c.Ct);
        var (lines, count) = (new List<string>(), 0);
        foreach (var line in view.Lines)
        {
            var bar = line.Text.IndexOf(LogMerge.Bar, StringComparison.Ordinal);
            var mask = bar > 0 && masks.TryGetValue(line.Text[..bar], out var m) ? m : SecretMask.Shapes;
            var hidden = mask.Apply(line.Text);
            lines.Add(hidden.Text);
            count += hidden.Count;
        }
        return new LogLines(lines, count);
    }
}
