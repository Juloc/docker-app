using Base.Core;
using Base.Service;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Stacks;

namespace DockerApp.Machine;

/// <summary>
/// The list of the containers: every container that is shown (those of stacks that are not taken over, and the family's loose ones, too), cut by a state and a word from the address. From the last look at the machine and at the load, in memory;
/// nothing here asks Docker. A page that shows the load says so, and the worker then looks every 5 seconds (DECISIONS 35).
/// </summary>
[Tool(Main = true)]
public sealed class ReadContainers(MachineSnapshot machine, LoadSnapshot load, DockerAccess docker, StackStore stacks) : Service<ContainerFilter, ContainersView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(ContainerFilter input) => input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : null;

    protected override async ValueTask<Result<ContainersView>> Run(Call<ContainerFilter> c)
    {
        load.Touch();
        var view = machine.Current;
        // the stacks the app keeps: only their stack can be edited (one read of the request's connection)
        var adopted = (await stacks.ListAsync(c.Sql, c.Ct)).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        return ListBuild.Containers(view, load.Current, docker.Shielded(view), ListBuild.ParseState(c.In.State), c.In.Query, adopted);
    }
}

/// <summary>
/// One container's page: its row and load from memory, and by tab what only Docker can say: its settings (the names of its environment, never a value) for the tabs Overview and Settings, its log (the last lines, followed live) for the tab Logs.
/// Docker is asked, so this is an Execute read, not a database one; a log may hold a secret that a program printed, so it is never a tool for a model (TOOL-04).
/// </summary>
[NoTool("a log may hold a secret that a program printed")]
public sealed class ReadContainer(MachineSnapshot machine, LoadSnapshot load, DockerAccess docker, LogFeed feed) : Service<ContainerIn, ContainerPageView>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.read") { Secret = true };

    protected override Error? Validate(ContainerIn input) => !EngineNames.IsPlain(input.Name) ? Error.NotFound() : input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : null;

    protected override async ValueTask<Result<ContainerPageView>> Run(Call<ContainerIn> c)
    {
        load.Touch();
        var view = machine.Current;
        if (ListBuild.Container(view, load.Current, docker.Shielded(view), c.In.Name) is not { } page) return Error.NotFound();
        if (c.In.Tab is "overview" or "settings")
        {
            var details = await docker.DetailsAsync(c.In.Name, c.Ct);
            page = details.Ok ? page with { Details = details.Value } : page with { DetailsError = details.Code };
        }
        else if (c.In.Tab == "logs")
            page = page with { Logs = Filter(await feed.OpenAsync(c.In.Name, c.In.Trusted, c.Ct), c.In.Query) };
        return page;
    }

    /// <summary>The lines of a log that hold the word searched (without regard to case); all of them for no word.</summary>
    public static LogsView Filter(LogsView logs, string? query) =>
        string.IsNullOrWhiteSpace(query) ? logs : logs with { Lines = [.. logs.Lines.Where(l => l.Text.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))] };
}

/// <summary>The list of the images, from the last count (every five minutes), who uses each, cut by a word.</summary>
[Tool]
public sealed class ReadImages(MachineSnapshot machine) : Service<ImageFilter, ImagesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(ImageFilter input) => input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : null;

    protected override ValueTask<Result<ImagesView>> Run(Call<ImageFilter> c) => ValueTask.FromResult<Result<ImagesView>>(ListBuild.Images(machine.Current, c.In.Query));
}

/// <summary>The list of the volumes with their sizes, from the last count (every five minutes), the stack of each, the containers that use it and the moment of its newest copy (one statement), and the room in the backup folder, cut by a word.</summary>
[Tool]
public sealed class ReadVolumes(MachineSnapshot machine, DockerAccess docker, CopyStore copies, VolumeCopies space) : Service<VolumeFilter, VolumesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(VolumeFilter input) => input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : null;

    protected override async ValueTask<Result<VolumesView>> Run(Call<VolumeFilter> c)
    {
        var view = machine.Current;
        var list = ListBuild.Volumes(view, c.In.Query);
        if (list.Lines.Count == 0) return list with { Space = space.Space() };
        var last = await copies.LastOfVolumesAsync(c.Sql, c.Ct);
        var shielded = docker.Shielded(view);
        return list with
        {
            Space = space.Space(),
            Lines = [.. list.Lines.Select(l => l with { LastCopy = last.TryGetValue(l.Volume.Name, out var at) ? at : null, CanDelete = l.UsedBy.Count == 0 && !Protection.Covers(shielded, l.Volume.Name, l.Stack) })],
        };
    }
}
