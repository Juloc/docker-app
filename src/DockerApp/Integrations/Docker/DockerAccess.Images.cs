using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>
/// The writes of slice 3b on images and the build cache (decision 70), under the rules of every write (<see cref="ActAsync"/>): one writing step at a time (<c>busy</c>), names checked before anything is sent. What is pulled is a tag the engine itself listed
/// (the caller takes it from the last look, never from a person's text); what is removed is never forced.
/// </summary>
public sealed partial class DockerAccess
{
    /// <summary>The name and the tag of a reference <c>host:5000/team/app:1.2</c>: the tag is what follows the last colon when no slash follows it. A reference with a fingerprint or no tag has no tag to pull.</summary>
    public static (string Name, string Tag)? SplitTag(string reference)
    {
        if (reference.Contains('@')) return null;
        var colon = reference.LastIndexOf(':');
        if (colon <= 0 || colon < reference.LastIndexOf('/') || colon == reference.Length - 1) return null;
        return (reference[..colon], reference[(colon + 1)..]);
    }

    /// <summary>Pulls the newest image of a tag. Each layer that starts or ends is told to <paramref name="onProgress"/> (phase <c>layer</c>), and the step <c>pull</c> begins and ends around it.</summary>
    public async Task<EngineReply<bool>> PullImageAsync(string reference, string shortId, Action<ActionProgress> onProgress, CancellationToken ct)
    {
        if (SplitTag(reference) is not { } split || !EngineParse.IsReference(reference)) return EngineReply<bool>.Failed("bad_value");
        if (!await _write.WaitAsync(0, CancellationToken.None)) return EngineReply<bool>.Failed("busy");
        try
        {
            onProgress(new("pull", shortId, "begin"));
            var reply = await _engine.PullImageStreamAsync(split.Name, split.Tag, (layer, status) =>
            {
                var state = status.Contains("complete", StringComparison.OrdinalIgnoreCase) || status.Equals("Already exists", StringComparison.OrdinalIgnoreCase) ? "done" : status.StartsWith("Pulling fs layer", StringComparison.OrdinalIgnoreCase) ? "begin" : null;
                if (state is not null) onProgress(new("layer", layer, state));
            }, ct);
            onProgress(new("pull", shortId, reply.Ok ? "done" : "failed"));
            return reply;
        }
        finally { _write.Release(); }
    }

    /// <summary>
    /// Removes an image: <c>in_use</c> when any container of the machine (a stopped one, and one the app does not show, too) was made from it; otherwise removed by its id, or, when several tags name it, one tag after the other (the last one removes the image). The tags are those the image has now, not only those the caller saw.
    /// </summary>
    public async Task<EngineReply<bool>> RemoveImageAsync(string imageId, IReadOnlyList<string> tags, string shortId, Action<ActionProgress> onProgress, CancellationToken ct)
    {
        if (!EngineParse.ImageId().IsMatch(imageId)) return EngineReply<bool>.Failed("bad_value");
        if (!await _write.WaitAsync(0, CancellationToken.None)) return EngineReply<bool>.Failed("busy");
        try
        {
            var all = await _engine.ListContainersAsync(true, ct);
            if (!all.Ok) return all.Carry<bool>();
            if (all.Value!.Any(c => c.ImageId == imageId)) return EngineReply<bool>.Failed("in_use");
            onProgress(new("remove", shortId, "begin"));
            var gone = await _engine.RemoveImageAsync(imageId, ct);
            if (gone.Code == "conflict" && tags.Count > 1)
            {
                // The caller's tags may be minutes old (a pull can have moved a tag to another image since): only a tag the image still carries is taken off.
                var current = await _engine.InspectImageAsync(imageId, ct);
                var mine = current.Ok ? tags.Intersect(current.Value!.Tags).ToList() : [];
                if (!current.Ok) gone = current.Carry<bool>();
                else if (mine.Count > 0) gone = EngineReply<bool>.Done(true);
                foreach (var tag in mine)
                {
                    gone = await _engine.RemoveImageAsync(tag, ct);
                    if (!gone.Ok && gone.Code != "not_found") break;
                }
            }
            if (gone.Code == "conflict") gone = EngineReply<bool>.Failed("in_use");
            onProgress(new("remove", shortId, gone.Ok ? "done" : "failed"));
            return gone;
        }
        finally { _write.Release(); }
    }

    /// <summary>Docker's disk count for the clean-up: every image and container, the layers' size and the build cache.</summary>
    public Task<EngineReply<DiskUsage>> DiskUsageAsync(CancellationToken ct) => _engine.DiskUsageAsync(ct);

    /// <summary>Removes the unused build cache; the answer is what Docker says it gave back.</summary>
    public async Task<EngineReply<long>> PruneBuildCacheAsync(CancellationToken ct)
    {
        if (!await _write.WaitAsync(0, CancellationToken.None)) return EngineReply<long>.Failed("busy");
        try { return await _engine.PruneBuildCacheAsync(ct); }
        finally { _write.Release(); }
    }
}
