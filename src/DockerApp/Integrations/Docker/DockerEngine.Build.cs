using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>What the builder says while it builds: a piece of its output, a status of a layer it pulls, an error, or the id of the finished image.</summary>
public sealed record BuildMessage(string? Stream = null, string? Status = null, string? Layer = null, string? Error = null, string? ImageId = null);

/// <summary>What the engine can limit: the machine's memory, and whether it can hold a memory limit at all (a rootless engine without cgroups cannot).</summary>
public sealed record EngineLimits(long Memory, bool CanLimitMemory);

/// <summary>A container as the tag rules of a build see it: the reference it was started with and the image it runs.</summary>
public sealed record ContainerImage(string Id, string? Image, string? ImageId, string State, string? Project);

/// <summary>An image by its reference: its id and size.</summary>
public sealed record ImageFound(string Id, long Size);

/// <summary>
/// The calls of an image build (decision 208). The build is the engine's CLASSIC builder (<c>POST /build?version=1</c> with a tar as the context): the app's container has no buildx, and BuildKit ignores the memory and CPU limits of this call, the classic
/// builder gives them to every container of the build. No build argument is ever sent and no registry login (<c>X-Registry-Config</c>): a build sees only public images.
/// </summary>
public sealed partial class DockerEngine
{
    private const int MaxBuildLine = 512 * 1024;

    public Task<EngineReply<EngineLimits>> LimitsAsync(CancellationToken ct) =>
        GetAsync("/info", "", ReadLimit, j => j.ValueKind == JsonValueKind.Object && j.TryGetProperty("MemTotal", out var total) && total.TryGetInt64(out var memory)
            ? new EngineLimits(memory, j.TryGetProperty("MemoryLimit", out var limit) && limit.ValueKind == JsonValueKind.True) : null, ct);

    private static string Label(long build) => JsonSerializer.Serialize(new Dictionary<string, string[]> { ["label"] = ["io.juloc.docker.build=" + build.ToString(System.Globalization.CultureInfo.InvariantCulture)] });

    private static string? Text(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    public Task<EngineReply<IReadOnlyList<ContainerImage>>> ContainerImagesAsync(CancellationToken ct) =>
        GetAsync<IReadOnlyList<ContainerImage>>("/containers/json", Query(("all", "1")), ReadLimit, j => j.ValueKind != JsonValueKind.Array ? null : [.. j.EnumerateArray().Select(c => new ContainerImage(
            Text(c, "Id") ?? "", Text(c, "Image"), Text(c, "ImageID"), Text(c, "State") ?? "",
            c.TryGetProperty("Labels", out var l) ? Text(l, "com.docker.compose.project") : null))], ct);

    /// <summary>The image a reference names; <c>not_found</c> when there is none.</summary>
    public Task<EngineReply<ImageFound>> FindImageAsync(string reference, CancellationToken ct) =>
        EngineParse.IsReference(reference)
            ? GetAsync("/images/" + Uri.EscapeDataString(reference) + "/json", "", ReadLimit, j => Text(j, "Id") is { } id && EngineParse.ImageId().IsMatch(id)
                ? new ImageFound(id, j.TryGetProperty("Size", out var s) && s.TryGetInt64(out var size) ? size : 0) : null, ct)
            : Task.FromResult(EngineReply<ImageFound>.Failed("bad_value"));

    public async Task<EngineReply<bool>> TagImageAsync(string imageId, string name, string tag, CancellationToken ct)
    {
        if (!EngineParse.ImageId().IsMatch(imageId)) return EngineReply<bool>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/images/" + Uri.EscapeDataString(imageId) + "/tag", Query(("repo", name), ("tag", tag)), WriteLimit, 64 * 1024, ct);
        return raw.Code != "ok" ? EngineReply<bool>.Failed(raw.Code) : raw.Status is 200 or 201 ? EngineReply<bool>.Done(true) : EngineReply<bool>.Failed("refused");
    }

    /// <summary>
    /// Builds the tar in <paramref name="context"/> (its <c>Dockerfile</c> at the root) and hands every message to <paramref name="onMessage"/>. The image is not tagged. Intermediate containers are removed by the builder, also after a failure. Cancelling
    /// <paramref name="ct"/> closes the connection, which stops the build in the engine. No time limit of its own: the caller's token carries it. Codes: <c>refused</c> (the engine said no), <c>unreachable</c>, <c>bad_answer</c>.
    /// </summary>
    public async Task<EngineReply<bool>> BuildImageAsync(Stream context, long memory, int cpuShares, Func<BuildMessage, Task> onMessage, CancellationToken ct)
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var bytes = memory.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var query = Query(("version", "1"), ("dockerfile", "Dockerfile"), ("rm", "1"), ("forcerm", "1"), ("nocache", "1"), ("memory", bytes), ("memswap", bytes),
            ("cpushares", cpuShares.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("networkmode", "bridge"));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Target("/build", query)) { Content = new StreamContent(context) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-tar");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            var lines = new BoundedLines(body, MaxBuildLine);
            var ok = (int)response.StatusCode == 200;
            while (await lines.ReadAsync(ct) is { } line)
            {
                if (line.Length == 0) continue;
                BuildMessage message;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var error = Text(root, "error") ?? (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errorDetail", out var d) ? Text(d, "message") : null) ?? (ok ? null : Text(root, "message"));
                    var image = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("aux", out var aux) ? Text(aux, "ID") : null;
                    message = new BuildMessage(Text(root, "stream"), Text(root, "status"), Text(root, "id"), error, image is not null && EngineParse.ImageId().IsMatch(image) ? image : null);
                }
                catch (JsonException) { return EngineReply<bool>.Failed("bad_answer"); }
                await onMessage(message);
                if (message.Error is not null) ok = false;
            }
            if (lines.TooLong) return EngineReply<bool>.Failed("bad_answer");
            return ok ? EngineReply<bool>.Done(true) : EngineReply<bool>.Failed("refused");
        }
        catch (Exception e) when (e is HttpRequestException or SocketException or IOException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            return EngineReply<bool>.Failed("unreachable");
        }
    }

    /// <summary>Removes an image that has no name any more, never forced: true when it went. One with a tag stays, and so does one a container (running or not) was made from or another image stands on.</summary>
    public async Task<bool> RemoveUntaggedAsync(string imageId, CancellationToken ct)
    {
        if (!EngineParse.ImageId().IsMatch(imageId)) return false;
        var found = await GetAsync<object>("/images/" + Uri.EscapeDataString(imageId) + "/json", "", ReadLimit, j => Text(j, "Id") != imageId ? null
            : !j.TryGetProperty("RepoTags", out var tags) || tags.ValueKind != JsonValueKind.Array || tags.EnumerateArray().All(t => t.GetString() == "<none>:<none>"), ct);
        return found.Value is true && (await DeleteAsync("/images/" + Uri.EscapeDataString(imageId), "", ct)).Ok;
    }

    /// <summary>
    /// Removes what a build left that did not finish well, or beside its image: every container and every untagged image with the build's label, except <paramref name="keep"/>. Never forced for an image; a layer another image stands on stays.
    /// Returns how many things are still there.
    /// </summary>
    public async Task<int> SweepBuildAsync(long build, string? keep, CancellationToken ct)
    {
        if (await GateAsync(ct) is not null) return 0;
        var containers = await GetAsync<IReadOnlyList<string>>("/containers/json", Query(("all", "1"), ("filters", Label(build))), ReadLimit,
            j => j.ValueKind != JsonValueKind.Array ? null : [.. j.EnumerateArray().Select(c => Text(c, "Id")).OfType<string>().Where(i => EngineParse.ContainerId().IsMatch(i))], ct);
        var left = 0;
        foreach (var id in containers.Value ?? [])
            if ((await DeleteAsync("/containers/" + id, Query(("v", "1"), ("force", "1")), ct)) is { Ok: false, Code: not "not_found" }) left++;
        // a child goes before its parent, so it is asked again while something still goes
        for (var pass = 0; pass < 20; pass++)
        {
            var images = await GetAsync<IReadOnlyList<string>>("/images/json", Query(("all", "1"), ("filters", Label(build))), ReadLimit, j => j.ValueKind != JsonValueKind.Array ? null : [.. j.EnumerateArray()
                .Where(i => !i.TryGetProperty("RepoTags", out var tags) || tags.ValueKind != JsonValueKind.Array || tags.EnumerateArray().All(t => t.GetString() == "<none>:<none>"))
                .Select(i => Text(i, "Id")).OfType<string>().Where(i => EngineParse.ImageId().IsMatch(i))], ct);
            var removed = 0;
            var candidates = (images.Value ?? []).Where(i => i != keep).ToList();
            foreach (var id in candidates)
                if ((await DeleteAsync("/images/" + Uri.EscapeDataString(id), "", ct)).Ok) removed++;
            if (removed == 0) return left + candidates.Count;
        }
        return left;
    }
}
