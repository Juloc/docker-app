using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>What a volume is and who uses it, as Docker says it now (not as the last count did): its name, the Compose project on it, the shown containers that mount it, and whether it belongs to what is protected.</summary>
public sealed record VolumeUse(string Name, string? Stack, IReadOnlyList<string> Users, bool Shielded);

/// <summary>
/// The writes of slice 3a that remove things and the throw-away helper container of a copy (decision 69), under the same rules as start and stop (<see cref="ActAsync"/>): a name that is no plain name is refused before anything is sent, the core's and the app's
/// own containers and volumes are not touched, an app that does not know which container is its own touches nothing (<c>self_unknown</c>), and one writing step runs at a time (<c>busy</c>).
/// </summary>
public sealed partial class DockerAccess
{
    /// <summary>Removes one stopped container (never one that runs: <c>container_running</c>), without its volumes. The guard decides for protected ones (<see cref="Guard.Refusal"/>, verb <c>remove</c>): a caller that is no person's click (the default) gets <c>protected</c>.</summary>
    public async Task<ActResult> RemoveContainerAsync(string name, Action<ActionProgress> onProgress, CancellationToken ct, Asker by = default)
    {
        if (!EngineNames.IsPlain(name)) return new ActResult("bad_value", []);
        if (!await _write.WaitAsync(0, CancellationToken.None)) return new ActResult("busy", []);
        try
        {
            var shown = await ContainersAsync(ct);
            if (!shown.Ok) return new ActResult(shown.Code, []);
            if (shown.Value!.FirstOrDefault(c => c.Name == name) is not { } row) return new ActResult("not_found", []);
            if (await OwnAsync(ct) is not { } own) return new ActResult("self_unknown", []);
            if (Guard.Refusal(Guard.StandingOf(Protected, own, row.Name, row.Stack), "remove", by) is { } refused) return new ActResult(refused, []);
            if (row.Running) return new ActResult("container_running", []);
            onProgress(new("remove", name, "begin"));
            var reply = await _engine.RemoveContainerAsync(row.FullId, force: false, ct);
            if (reply.Ok) { onProgress(new("remove", name, "done")); return new ActResult("ok", []); }
            onProgress(new("remove", name, "failed"));
            return new ActResult(reply.Code == "conflict" ? "container_running" : reply.Code, [name]);
        }
        finally { _write.Release(); }
    }

    /// <summary>The volume and who uses it. <c>not_found</c> when Docker has none of that name.</summary>
    public async Task<EngineReply<VolumeUse>> VolumeUseAsync(string name, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<VolumeUse>.Failed("bad_value");
        var volume = await _engine.InspectVolumeAsync(name, ct);
        if (!volume.Ok) return volume.Carry<VolumeUse>();
        var shown = await ContainersAsync(ct);
        if (!shown.Ok) return shown.Carry<VolumeUse>();
        var users = shown.Value!.Where(c => c.VolumeNames?.Contains(name) == true).Select(c => c.Name).Order(StringComparer.Ordinal).ToList();
        if (await OwnAsync(ct) is not { } own) return EngineReply<VolumeUse>.Failed("self_unknown");
        var shielded = Protection.Covers(Protected, name, volume.Value!.Stack) || Protection.Covers(own, name, volume.Value.Stack);
        return EngineReply<VolumeUse>.Done(new VolumeUse(name, volume.Value.Stack, users, shielded));
    }

    /// <summary>Removes a volume (Docker says <c>conflict</c>, here <c>in_use</c>, for one a container mounts).</summary>
    public async Task<EngineReply<bool>> RemoveVolumeAsync(string name, CancellationToken ct)
    {
        if (!await _write.WaitAsync(0, CancellationToken.None)) return EngineReply<bool>.Failed("busy");
        try
        {
            var reply = await _engine.RemoveVolumeAsync(name, ct);
            return reply.Code == "conflict" ? EngineReply<bool>.Failed("in_use") : reply;
        }
        finally { _write.Release(); }
    }

    /// <summary>The facts of one volume (its Compose project and volume key, when it has them).</summary>
    public Task<EngineReply<VolumeFacts>> InspectVolumeAsync(string name, CancellationToken ct) => _engine.InspectVolumeAsync(name, ct);

    /// <summary>
    /// The environment and working folder of an image given as <c>name@sha256:...</c>. An image that is not on this machine is pulled first by its fingerprint (the start would pull it anyway); the answer is the failure code of the read or the pull.
    /// </summary>
    public async Task<EngineReply<ImageConfig>> ImageConfigAsync(string reference, CancellationToken ct)
    {
        var read = await _engine.ImageConfigAsync(reference, ct);
        if (read.Ok || read.Code != "not_found") return read;
        var at = reference.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || !reference[(at + 1)..].StartsWith("sha256:", StringComparison.Ordinal)) return read;
        var pull = await _engine.PullImageAsync(reference[..at], reference[(at + 1)..], ct);
        return pull.Ok ? await _engine.ImageConfigAsync(reference, ct) : pull.Carry<ImageConfig>();
    }

    /// <summary>Whether Docker has a volume of this name.</summary>
    public async Task<EngineReply<bool>> VolumeExistsAsync(string name, CancellationToken ct)
    {
        var reply = await _engine.InspectVolumeAsync(name, ct);
        return reply.Ok ? EngineReply<bool>.Done(true) : reply.Code == "not_found" ? EngineReply<bool>.Done(false) : reply.Carry<bool>();
    }

    public Task<EngineReply<bool>> CreateVolumeAsync(string name, CancellationToken ct, IReadOnlyDictionary<string, string>? labels = null) => _engine.CreateVolumeAsync(name, ct, labels);

    /// <summary>
    /// Runs the throw-away helper container of a copy to its end: the image is pulled when this machine has none, the container is made from <paramref name="spec"/>, started, waited for, and removed again whatever happens. The answer is the
    /// exit code of its command, or a fixed code (<c>refused</c>, <c>unreachable</c>, ...) when it could not be run.
    /// </summary>
    public async Task<EngineReply<int>> RunHelperAsync(string name, string imageName, string imageTag, HelperSpec spec, CancellationToken ct)
    {
        var has = await _engine.HasImageAsync(spec.Image, ct);
        if (!has.Ok) return has.Carry<int>();
        if (!has.Value)
        {
            var pull = await _engine.PullImageAsync(imageName, imageTag, ct);
            if (!pull.Ok) return pull.Carry<int>();
            has = await _engine.HasImageAsync(spec.Image, ct);
            if (!has.Ok || !has.Value) return EngineReply<int>.Failed(has.Ok ? "refused" : has.Code);
        }
        var made = await _engine.CreateHelperAsync(name, spec, ct);
        if (!made.Ok) return made.Carry<int>();
        try
        {
            var started = await _engine.StartAsync(made.Value!, ct);
            if (!started.Ok) return started.Carry<int>();
            return await _engine.WaitAsync(made.Value!, ct);
        }
        finally
        {
            // removed whatever happened, also when the caller left: the helper holds a volume
            var gone = await _engine.RemoveContainerAsync(made.Value!, force: true, CancellationToken.None);
            if (!gone.Ok && gone.Code != "not_found") _log.LogWarning("A helper container of a copy could not be removed ({Code})", gone.Code);
        }
    }

    /// <summary>The path of the host that the app's own mount <paramref name="destination"/> comes from (the helper container needs the host's path, not the app's), asked of Docker about the app's own container; null when it cannot be found.</summary>
    public async Task<string?> OwnMountSourceAsync(string destination, CancellationToken ct)
    {
        if (_selfId.Value is not { } id) return null;
        var details = await _engine.InspectDetailsAsync(id, ct);
        return details.Ok ? details.Value!.Mounts.FirstOrDefault(m => m.Kind == "bind" && m.Target == destination)?.Source : null;
    }
}
