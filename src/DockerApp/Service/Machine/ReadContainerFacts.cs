using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Docker;
using DockerApp.Deploy;

namespace DockerApp.Machine;

/// <summary>
/// One container for a model: state, health, image, ports, mounts, restarts, its load and its settings. It is the page of the container without its log and without its environment (<see cref="ReadContainer"/> is secret because of the log). Docker is asked for the
/// settings, but nothing is changed, so it is a read.
/// </summary>
[Tool]
public sealed class ReadContainerFacts(MachineSnapshot machine, LoadSnapshot load, DockerAccess docker) : Service<ContainerInput, ContainerFactsView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(ContainerInput input) => EngineNames.IsPlain(input.Name) ? null : Error.NotFound();

    protected override async ValueTask<Result<ContainerFactsView>> Run(Call<ContainerInput> c)
    {
        var view = machine.Current;
        if (ListBuild.Container(view, load.Current, docker.Shielded(view), c.In.Name) is not { } page) return Error.NotFound();
        var details = await docker.DetailsAsync(c.In.Name, c.Ct);
        var d = details.Ok ? details.Value : null;
        var settings = d is null ? null : new ContainerSettings(d.CreatedAt, d.RestartPolicy, d.NetworkMode, d.User, d.Privileged, d.CapAdd, d.CapDrop, d.Networks, d.Ports, d.Mounts, d.Health);
        return new ContainerFactsView(page.Error, page.Row, page.Stack, page.Load, page.Volumes, settings, details.Ok ? null : details.Code);
    }
}
