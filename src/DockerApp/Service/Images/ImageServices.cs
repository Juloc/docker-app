using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Cleanup;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Images;

/// <summary>
/// Pulls the newest image of an image's first tag (slice 3b, decision 70): the tag is taken from the machine's own list, so a model names an image that is there and cannot make the app fetch anything else. The pull streams its layers into the job's log.
/// Changes nothing that exists: a container keeps the image it runs; the new one is used at its next start. Routine: nothing is lost.
/// </summary>
[Tool(Main = true)]
public sealed class PullImage(ActionRunner runner) : Service<ImageIdInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(ImageIdInput input) => input.Check();

    protected override async ValueTask<Result<ActionId>> Run(Call<ImageIdInput> c)
    {
        var (id, code) = await runner.StartAsync(Actor.Of(c.Caller), c.Client.Address, new JobSpec("image", "pull", c.In.Id), c.Ct);
        return id is not null ? new ActionId(id) : Jobs.Refused(code);
    }
}

/// <summary>
/// Removes an image (slice 3b). Refused while a container (a stopped one too) was made from it. Nothing is copied: an image comes back by a pull (the question says so). There is no undo to call; pulling the same tag again is the way back, and that
/// only works while the registry still has it, so it is DANGEROUS (SVC-02, TOOL-03, slice 8, decision 76): never freed, never covered by a chat's yes, run only when the person approves this very call.
/// </summary>
[Tool(Main = true)]
public sealed class RemoveImage(ActionRunner runner) : Service<ImageIdInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(ImageIdInput input) => input.Check();

    protected override async ValueTask<Result<ActionId>> Run(Call<ImageIdInput> c)
    {
        var (id, code) = await runner.StartAsync(Actor.Of(c.Caller), c.Client.Address, new JobSpec("image", "remove", c.In.Id), c.Ct);
        return id is not null ? new ActionId(id) : Jobs.Refused(code);
    }
}

/// <summary>What the question before a pull or a removal shows, from the last look at the machine (Docker is asked again when the job runs).</summary>
[NoTool("it only feeds the question page")]
public sealed class ReadImageAsk(MachineSnapshot machine) : Service<ImageIdInput, ImageAsk>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(ImageIdInput input) => input.Check();

    protected override ValueTask<Result<ImageAsk>> Run(Call<ImageIdInput> c)
    {
        var view = machine.Current;
        if (view.Storage?.ImageList?.FirstOrDefault(i => i.Id == "sha256:" + c.In.Id) is not { } image) return ValueTask.FromResult<Result<ImageAsk>>(Error.NotFound());
        var users = view.Stacks.SelectMany(s => s.Containers.Where(x => x.ImageId == image.Id).Select(x => x.Name)).Order(StringComparer.Ordinal).ToList();
        return ValueTask.FromResult<Result<ImageAsk>>(new ImageAsk(image.Id.Replace("sha256:", ""), image.Tags, image.Size, users));
    }
}
