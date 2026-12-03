using Base.Core;
using Base.Service;

namespace DockerApp.Machine;

/// <summary>
/// The load of every running container and of the machine: the last look from memory, with the ten minutes of CPU behind it. A page that asks says so, and the worker then looks every 5 seconds (DECISIONS 35). Nothing here asks Docker.
/// </summary>
[NoTool("it only feeds the live numbers of a page")]
public sealed class ReadLoad(LoadSnapshot snapshot) : Service<None, LoadView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override ValueTask<Result<LoadView>> Run(Call<None> c)
    {
        snapshot.Touch();
        return ValueTask.FromResult<Result<LoadView>>(snapshot.Current);
    }
}

/// <summary>The container, and whether the person may also read the logs of protected ones (they may write: the owner and the administrator).</summary>
public sealed record LogsIn(string Name, bool Trusted = false);

/// <summary>
/// The last lines of a container's log, followed live while the page is open. A log may hold what a program printed (a token, an address), so this is a read that shows secrets: it needs <c>docker.read</c> like every page here, and it is
/// never a tool for a model (TOOL-04). The name must be a plain name; the filter shows the logs of the containers it may show only.
/// </summary>
[NoTool("a log may hold a secret that a program printed")]
public sealed class ReadLogs(LogFeed feed) : Service<LogsIn, LogsView>
{
    // the filter is asked (a network call), so this is not a database read
    public override ServiceInfo Info => new(Op.Execute, "docker.read") { Secret = true };

    protected override Error? Validate(LogsIn input) => FilterClient.NamePattern().IsMatch(input.Name ?? "") ? null : Error.Invalid("invalid", "That is not the name of a container.");

    protected override async ValueTask<Result<LogsView>> Run(Call<LogsIn> c) => await feed.OpenAsync(c.In.Name, c.In.Trusted, c.Ct);
}
