using Base.Core;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Copies;

// Slice 3a (decision 69): what takes things away. Every one is a job of the ActionRunner (its page shows the steps) with a line in the history (TOOL-05). A person's click is the proof; the copy comes first (decision 52, concept A.2): the tool that
// deletes a volume has no way to go without it, and the one that may (a person's choice) is no tool.

internal static class Jobs
{
    /// <summary>The error a job that did not start answers with, from the code the runner gave.</summary>
    public static Error Refused(string? code) => code switch
    {
        "busy" => Error.Conflict("action_busy", "Another action is running."),
        "not_found" => Error.NotFound(),
        "audit" => Error.Conflict("action_audit", "The note of this action could not be written, so it did not start."),
        _ => Error.Invalid("invalid", "That cannot be done."),
    };

    public static async ValueTask<Result<VolumeJob>> Start<T>(ActionRunner runner, Call<T> c, Guid copyId, string verb, string target, bool copy)
    {
        var (id, code) = await runner.StartAsync(Actor.Of(c.Caller), c.Client.Address, new JobSpec(verb == "restore" ? "copy" : "volume", verb, target, copy, copyId), c.Ct);
        return id is not null ? new VolumeJob(copyId, id) : Refused(code);
    }
}

/// <summary>
/// Removes one stopped container (never a running one, never a protected one). Nothing is copied: a container of a stack is made again from the stack's file; a loose one is lost, and the question says so. It has no copy and no undo, so
/// it is DANGEROUS (SVC-02, TOOL-03, slice 8, decision 76): it is never freed and never covered by a chat's yes; it runs only when the person approves this very call (the hub's statement with the fresh second factor).
/// </summary>
[Tool(Main = true)]
public sealed class RemoveContainer(ActionRunner runner) : Service<ContainerInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(ContainerInput input) => EngineNames.IsPlain(input.Name) ? null : Error.Invalid("invalid", "That is not a container name.");

    protected override async ValueTask<Result<ActionId>> Run(Call<ContainerInput> c)
    {
        var (id, code) = await runner.StartAsync(Actor.Of(c.Caller), c.Client.Address, new JobSpec("container", "remove", c.In.Name), c.Ct);
        return id is not null ? new ActionId(id) : Jobs.Refused(code);
    }
}

/// <summary>
/// Deletes a volume AFTER a copy of it was made (kept seven days, decision 62). The copy cannot be skipped through this tool: it has no field for it, and the answer names the copy so <see cref="RestoreVolumeCopy"/> can put it back. A volume
/// that a container uses is refused (<c>in_use</c>), and so is one of the core or of the app itself.
/// </summary>
[Tool(Main = true)]
public sealed class DeleteVolume(ActionRunner runner) : Service<VolumeName, VolumeJob>
{
    // Dangerous (deleting data, one short confirm at the door). A service with an Undo must be Routine (base check), so the link is not named here: the copy is always made first and restore_volume_copy brings the volume back for 7 days.
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(VolumeName input) => input.Check();

    protected override ValueTask<Result<VolumeJob>> Run(Call<VolumeName> c) => Jobs.Start(runner, c, Ids.New(), "delete", c.In.Name, copy: true);
}

/// <summary>
/// The same deletion as a person's click on the question page, where the tick box "Make a copy first" may be taken away (only a person may: concept A.2). A caller that is not the person in the browser and asks to go without the copy is refused
/// (<c>copy_required</c>). Not a tool: an AI has <see cref="DeleteVolume"/>.
/// </summary>
[NoTool("only a person in the browser may take the copy away (concept A.2); an AI deletes with DeleteVolume, which always copies")]
public sealed class DeleteVolumeByPerson(ActionRunner runner) : Service<DeleteVolumeInput, VolumeJob>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(DeleteVolumeInput input) => input.Check();

    protected override ValueTask<Result<VolumeJob>> Run(Call<DeleteVolumeInput> c)
    {
        if (!c.In.Copy && c.Caller.Via != Via.Browser) return ValueTask.FromResult<Result<VolumeJob>>(Error.Forbidden("copy_required", "Only a person can go without the copy."));
        return Jobs.Start(runner, c, Ids.New(), "delete", c.In.Name, c.In.Copy);
    }
}

/// <summary>
/// Makes a copy of one volume that stays (slice 3b): nothing is deleted. The file is kept for the days of the setting (decision 62) and the answer names the copy. Refused when the backup folder is not set or has no room. Routine: it only adds a file.
/// </summary>
[Tool(Main = true)]
public sealed class CopyVolume(ActionRunner runner) : Service<VolumeName, VolumeJob>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(VolumeName input) => input.Check();

    protected override ValueTask<Result<VolumeJob>> Run(Call<VolumeName> c) => Jobs.Start(runner, c, Ids.New(), "copy", c.In.Name, copy: true);
}

/// <summary>Puts a copy back as the volume it was (the undo of <see cref="DeleteVolume"/>): the copy must still be kept and the name free. The id is the copy's. A copy that leaves a database's folder out (made by an update or a restore of a volume a database shares) is refused as copy_partial.</summary>
[Tool(Main = true)]
public sealed class RestoreVolumeCopy(ActionRunner runner) : Service<Guid, VolumeJob>
{
    // stays Routine: it only fills a free name, so it overwrites nothing
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(Guid input) => input == Guid.Empty ? Error.NotFound() : null;

    protected override ValueTask<Result<VolumeJob>> Run(Call<Guid> c) => Jobs.Start(runner, c, c.In, "restore", c.In.ToString("N"), copy: true);
}

/// <summary>
/// What the question before a deletion shows: the volume, its size, who uses it, whether it may go (a code when not), the room in the backup folder and how long a copy is kept. From the last look at the machine and the stored settings; Docker is
/// asked again when the job runs, so a stale look can refuse nothing wrongly and allow nothing it should not.
/// </summary>
[NoTool("it only feeds the question page")]
public sealed class ReadVolumeAsk(MachineSnapshot machine, DockerApp.Docker.DockerAccess docker, VolumeCopies copies, SettingRules rules) : Service<VolumeName, VolumeAsk>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(VolumeName input) => input.Check();

    protected override async ValueTask<Result<VolumeAsk>> Run(Call<VolumeName> c)
    {
        var view = machine.Current;
        var line = ListBuild.Volumes(view, null).Lines.FirstOrDefault(l => l.Volume.Name == c.In.Name);
        if (line is null) return Error.NotFound();
        var space = copies.Space();
        var days = CopyRules.KeepDays(await c.Sql.InstanceAsync(rules, c.Ct));
        var shielded = DockerApp.Machine.Protection.Covers(docker.Shielded(view), line.Volume.Name, line.Stack);
        var refusal = shielded ? "protected" : line.UsedBy.Count > 0 ? "in_use" : null;
        return new VolumeAsk(line.Volume.Name, line.Volume.Size, line.Stack, [.. line.UsedBy.Select(u => u.Container)], refusal, space, days, space.Configured && CopyRules.Fits(line.Volume.Size, space.Free));
    }
}

/// <summary>A copy as the question before its restore shows it.</summary>
[NoTool("it only feeds the question page")]
public sealed class ReadCopy(CopyStore store, MachineSnapshot machine, TimeProvider time) : Service<Guid, CopyView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(Guid input) => input == Guid.Empty ? Error.NotFound() : null;

    protected override async ValueTask<Result<CopyView>> Run(Call<Guid> c)
    {
        if (await store.FindAsync(c.Sql, c.In, c.Ct) is not { } copy) return Error.NotFound();
        var exists = machine.Current.Storage?.Volumes.Any(v => v.Name == copy.Target) == true;
        return new CopyView(copy.Id, copy.Target, copy.SizeBytes, copy.CreatedAt, copy.ExpiresAt, copy.Usable(time.GetUtcNow()), exists);
    }
}
