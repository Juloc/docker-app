using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DockerApp.Adopt;
using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>
/// The Docker Engine API over its unix socket (<c>DOCKER_SOCKET</c>, default <c>/var/run/docker.sock</c>): the one door the app has to Docker (DECISIONS 51 and 65). Typed methods, one answer type
/// (<see cref="EngineReply{T}"/>); nothing throws outward, a failure is a fixed code. No text of a person or of Docker becomes a path or a query unchecked: a name must match <see cref="EngineNames"/> and is escaped, a query
/// value is escaped, and every answer is read with a size cap (<see cref="MaxAnswer"/>) and a time limit.
/// <para>
/// The API version is pinned (<see cref="Api"/>): every request carries <c>/v1.47</c> (Docker 27.0), the oldest version whose answers hold every field the app reads, so an engine that is newer keeps answering the same way
/// (Docker serves its old API versions on purpose, and a client that asks for a newer one than the engine knows is refused). The engine's own API is asked once, with the unversioned <c>/version</c> that every engine answers;
/// when it is lower than the pin every call answers <c>api_too_old</c> and a warning is logged, because fields would be missing or different (DECISIONS 65).
/// </para>
/// The filter that stood between the app and the socket is gone: this class has no policy of its own (what is shown and what is protected is in <see cref="DockerAccess"/> and <see cref="Protection"/>), only the safety of the
/// call itself, the log limits (1 to 200 lines, a cache of 3 seconds, 20 uncached reads in 10 seconds) and the wire.
/// </summary>
public sealed partial class DockerEngine : IDisposable
{
    /// <summary>The pinned API version, without the <c>v</c>.</summary>
    public const string Api = "1.47";
    public const int MaxEventLine = 64 * 1024, MaxAnswer = 4 * 1024 * 1024, MaxLogLines = 200, MaxLogBytes = 256 * 1024, MaxDownloadLines = 10000, MaxDownloadBytes = 8 * 1024 * 1024, StopGraceSeconds = 10;
    public static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(15), WriteLimit = TimeSpan.FromSeconds(40), LogLimit = TimeSpan.FromSeconds(10), FollowLimit = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan LogCache = TimeSpan.FromSeconds(3), LogRateWindow = TimeSpan.FromSeconds(10);
    private const int LogRate = 20, LogCacheEntries = 64;

    private readonly HttpClient _http;
    private readonly string _socket;
    private readonly ILogger<DockerEngine>? _log;
    private readonly TimeProvider _time;
    private readonly object _logGate = new();
    private readonly Dictionary<(string, int), (long At, LogTail Tail)> _logCache = [];
    private readonly List<long> _logReads = [];
    private volatile int _compatible;                           // 0 not asked yet, 1 the engine speaks the pinned API or newer, -1 it is older

    public DockerEngine(IConfiguration configuration, ILogger<DockerEngine>? log = null, TimeProvider? time = null)
    {
        _socket = configuration["DOCKER_SOCKET"] is { Length: > 0 } p ? p : "/var/run/docker.sock";
        _log = log;
        _time = time ?? TimeProvider.System;
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(_socket), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            },
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        _http = new HttpClient(handler, disposeHandler: true) { BaseAddress = new Uri("http://docker/"), Timeout = Timeout.InfiniteTimeSpan };
    }

    public string SocketPath => _socket;

    public void Dispose() => _http.Dispose();

    // ---- the wire

    private sealed record Raw(string Code, int Status, byte[] Body, bool Cut = false);

    private static string Query(params (string Name, string Value)[] pairs) =>
        pairs.Length == 0 ? "" : "?" + string.Join('&', pairs.Select(p => Uri.EscapeDataString(p.Name) + "=" + Uri.EscapeDataString(p.Value)));

    /// <summary>The address of a call with the pinned version in front. Only the version and the ping are asked without it: every engine answers those, whatever its version.</summary>
    private static string Target(string path, string query = "") => path is "/version" or "/_ping" ? path + query : "/v" + Api + path + query;

    /// <summary>
    /// One request: the status and the body up to <paramref name="cap"/>, or a code for a socket that does not answer. A body that is longer is <c>bad_answer</c>, except where <paramref name="cutIsOk"/> says a log may be longer
    /// than is read: then the first part comes back and <see cref="Raw.Cut"/> is set.
    /// </summary>
    private async Task<Raw> SendAsync(HttpMethod method, string path, string query, TimeSpan limit, int cap, CancellationToken ct, bool cutIsOk = false, string? json = null)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(limit);
        try
        {
            using var request = new HttpRequestMessage(method, Target(path, query));
            if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timer.Token);
            await using var body = await response.Content.ReadAsStreamAsync(timer.Token);
            using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int n;
            while ((n = await body.ReadAsync(buffer, timer.Token)) > 0)
            {
                if (memory.Length + n > cap)
                {
                    if (!cutIsOk) return new Raw("bad_answer", (int)response.StatusCode, []);
                    memory.Write(buffer, 0, (int)(cap - memory.Length));
                    return new Raw("ok", (int)response.StatusCode, memory.ToArray(), Cut: true);
                }
                memory.Write(buffer, 0, n);
            }
            return new Raw("ok", (int)response.StatusCode, memory.ToArray());
        }
        catch (Exception e) when (e is HttpRequestException or SocketException or IOException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (ct.IsCancellationRequested) throw;
            return new Raw("unreachable", 0, []);
        }
    }

    /// <summary>The code for a status Docker answered with; "ok" for the successes.</summary>
    private static string Judge(int status) => status switch { 200 or 201 or 204 => "ok", 404 => "not_found", _ => "refused" };

    /// <summary>The engine speaks the pinned API or newer: asked once, and again after a failure to ask. An engine that is older is flagged (a warning, and <c>api_too_old</c> on every call).</summary>
    private async Task<string?> GateAsync(CancellationToken ct)
    {
        if (_compatible > 0) return null;
        if (_compatible < 0) return "api_too_old";
        var raw = await SendAsync(HttpMethod.Get, "/version", "", ReadLimit, MaxAnswer, ct);
        if (raw.Code != "ok") return raw.Code;
        if (raw.Status != 200) return Judge(raw.Status);
        try
        {
            using var doc = JsonDocument.Parse(raw.Body);
            return Flag(EngineParse.Version(doc.RootElement).ApiVersion);
        }
        catch (JsonException) { return "bad_answer"; }
    }

    private string? Flag(string? engineApi)
    {
        if (engineApi is not null && AtLeast(engineApi, Api)) { _compatible = 1; return null; }
        _compatible = -1;
        _log?.LogWarning("The Docker engine speaks API {Engine}, the app needs {Needed} or newer: it asks the engine nothing else until it is restarted", engineApi ?? "?", Api);
        return "api_too_old";
    }

    /// <summary>Whether API version <paramref name="have"/> ("1.52") is at least <paramref name="need"/> ("1.47"), compared as numbers.</summary>
    public static bool AtLeast(string have, string need)
    {
        static (int, int) Split(string v) { var p = v.Split('.'); return (p.Length > 0 && int.TryParse(p[0], out var a) ? a : 0, p.Length > 1 && int.TryParse(p[1], out var b) ? b : 0); }
        return Split(have).CompareTo(Split(need)) >= 0;
    }

    /// <summary>A JSON answer parsed by <paramref name="read"/>, or a code. The parse sees one document; anything that is not JSON, or that <paramref name="read"/> refuses by throwing, is <c>bad_answer</c>.</summary>
    private async Task<EngineReply<T>> GetAsync<T>(string path, string query, TimeSpan limit, Func<JsonElement, T?> read, CancellationToken ct) where T : class
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<T>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Get, path, query, limit, MaxAnswer, ct);
        if (raw.Code != "ok") return EngineReply<T>.Failed(raw.Code);
        if (Judge(raw.Status) is not "ok" and var code) return EngineReply<T>.Failed(code);
        try
        {
            using var doc = JsonDocument.Parse(raw.Body);
            return read(doc.RootElement) is { } value ? EngineReply<T>.Done(value) : EngineReply<T>.Failed("bad_answer");
        }
        catch (JsonException) { return EngineReply<T>.Failed("bad_answer"); }
    }

    // ---- reads

    /// <summary>Whether the engine answers its ping with "OK".</summary>
    public async Task<EngineReply<bool>> PingAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "/_ping", "", ReadLimit, 1024, ct);
        return raw.Code != "ok" ? EngineReply<bool>.Failed(raw.Code) : raw.Status == 200 && Encoding.ASCII.GetString(raw.Body).Trim() == "OK" ? EngineReply<bool>.Done(true) : EngineReply<bool>.Failed("bad_answer");
    }

    /// <summary>The engine's version. Asked without the compatibility gate: this is how the gate is shown to a person.</summary>
    public async Task<EngineReply<EngineVersion>> VersionAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "/version", "", ReadLimit, MaxAnswer, ct);
        if (raw.Code != "ok") return EngineReply<EngineVersion>.Failed(raw.Code);
        if (Judge(raw.Status) is not "ok" and var code) return EngineReply<EngineVersion>.Failed(code);
        try
        {
            using var doc = JsonDocument.Parse(raw.Body);
            return EngineReply<EngineVersion>.Done(EngineParse.Version(doc.RootElement));
        }
        catch (JsonException) { return EngineReply<EngineVersion>.Failed("bad_answer"); }
    }

    public Task<EngineReply<EngineHost>> InfoAsync(CancellationToken ct) => GetAsync("/info", "", ReadLimit, EngineParse.Host, ct);

    /// <summary>The containers (<paramref name="all"/>: the stopped ones too), with their Compose and family labels.</summary>
    public Task<EngineReply<IReadOnlyList<ContainerSummary>>> ListContainersAsync(bool all, CancellationToken ct) =>
        GetAsync<IReadOnlyList<ContainerSummary>>("/containers/json", all ? Query(("all", "1")) : "", ReadLimit, j => j.ValueKind == JsonValueKind.Array ? EngineParse.Summaries(j) : null, ct);

    /// <summary>One container by its name or id (a name must be a plain name).</summary>
    public Task<EngineReply<ContainerFacts>> InspectContainerAsync(string nameOrId, CancellationToken ct) =>
        EngineNames.IsPlain(nameOrId) ? GetAsync("/containers/" + Uri.EscapeDataString(nameOrId) + "/json", "", ReadLimit, EngineParse.Container, ct) : Task.FromResult(EngineReply<ContainerFacts>.Failed("bad_value"));

    /// <summary>What a connect needs of one container: its mounts and its <c>BASE_DATA</c> (see <see cref="EngineParse.Running"/>).</summary>
    public Task<EngineReply<RunningFacts>> InspectRunningAsync(string nameOrId, CancellationToken ct) =>
        EngineNames.IsPlain(nameOrId) ? GetAsync("/containers/" + Uri.EscapeDataString(nameOrId) + "/json", "", ReadLimit, j => j.ValueKind == JsonValueKind.Object ? EngineParse.Running(j) : null, ct) : Task.FromResult(EngineReply<RunningFacts>.Failed("bad_value"));

    /// <summary>The settings of one container (the environment as names only, see <see cref="EngineParse.Details"/>).</summary>
    public Task<EngineReply<ContainerDetails>> InspectDetailsAsync(string nameOrId, CancellationToken ct) =>
        EngineNames.IsPlain(nameOrId) ? GetAsync("/containers/" + Uri.EscapeDataString(nameOrId) + "/json", "", ReadLimit, j => j.ValueKind == JsonValueKind.Object ? EngineParse.Details(j) : null, ct) : Task.FromResult(EngineReply<ContainerDetails>.Failed("bad_value"));

    /// <summary>One container by its name or id, with what a rebuilt Compose file needs of it and of its image (see <see cref="EngineParse.Rebuild"/>; no value of the environment is kept). A missing image is not a failure: nothing is then taken for the image's own.</summary>
    public async Task<EngineReply<RebuildService>> InspectRebuildAsync(string nameOrId, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(nameOrId)) return EngineReply<RebuildService>.Failed("bad_value");
        var one = await GetAsync("/containers/" + Uri.EscapeDataString(nameOrId) + "/json", "", ReadLimit, j => j.ValueKind == JsonValueKind.Object ? new JsonBox(j.Clone()) : null, ct);
        return one.Ok ? await RebuildFromAsync(one.Value!.Json, ct) : one.Carry<RebuildService>();
    }

    private sealed record JsonBox(JsonElement Json);

    private async Task<EngineReply<RebuildService>> RebuildFromAsync(JsonElement container, CancellationToken ct)
    {
        JsonElement image = default;
        if (container.TryGetProperty("Image", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { } imageId && EngineParse.ImageId().IsMatch(imageId))
        {
            var got = await GetAsync("/images/" + Uri.EscapeDataString(imageId) + "/json", "", ReadLimit, j => j.ValueKind == JsonValueKind.Object ? new JsonBox(j.Clone()) : null, ct);
            if (got.Ok) image = got.Value!.Json;
            else if (got.Code is not ("not_found" or "refused" or "bad_answer")) return got.Carry<RebuildService>();
        }
        return EngineParse.Rebuild(container, image) is { } found ? EngineReply<RebuildService>.Done(found) : EngineReply<RebuildService>.Failed("bad_answer");
    }

    /// <summary>One image by its id (<c>sha256:</c> and 64 hex characters).</summary>
    public Task<EngineReply<ImageFacts>> InspectImageAsync(string imageId, CancellationToken ct) =>
        EngineParse.ImageId().IsMatch(imageId) ? GetAsync("/images/" + Uri.EscapeDataString(imageId) + "/json", "", ReadLimit, j => EngineParse.Image(j, imageId), ct) : Task.FromResult(EngineReply<ImageFacts>.Failed("bad_value"));

    public Task<EngineReply<IReadOnlyList<ImageFacts>>> ListImagesAsync(CancellationToken ct) =>
        GetAsync<IReadOnlyList<ImageFacts>>("/images/json", "", ReadLimit, j => j.ValueKind == JsonValueKind.Array ? EngineParse.Images(j) : null, ct);

    /// <summary>The volumes with their sizes, from <c>/system/df</c> (Docker counts the sizes there; the plain list has none). That call can be slow on a machine with many volumes.</summary>
    public Task<EngineReply<IReadOnlyList<VolumeSummary>>> ListVolumesAsync(CancellationToken ct) =>
        GetAsync<IReadOnlyList<VolumeSummary>>("/system/df", "", TimeSpan.FromSeconds(60), j => j.ValueKind == JsonValueKind.Object ? EngineParse.Volumes(j) : null, ct);

    /// <summary>The volumes with their sizes and the two other sizes of the machine's disk (the containers' own layers, the build cache), all from one <c>/system/df</c>.</summary>
    public Task<EngineReply<StoreCount>> ListStoresAsync(CancellationToken ct) =>
        GetAsync("/system/df", "", TimeSpan.FromSeconds(60), j => j.ValueKind == JsonValueKind.Object ? EngineParse.Stores(j) : null, ct);

    /// <summary>The load of one running container: one sample with the engine's own previous one, so the CPU is a change (this takes the engine about a second).</summary>
    public Task<EngineReply<RawLoad>> StatsAsync(string nameOrId, CancellationToken ct) =>
        EngineNames.IsPlain(nameOrId)
            ? GetAsync("/containers/" + Uri.EscapeDataString(nameOrId) + "/stats", Query(("stream", "false"), ("one-shot", "false")), ReadLimit, j => j.ValueKind == JsonValueKind.Object ? EngineParse.Stats(j, nameOrId) : null, ct)
            : Task.FromResult(EngineReply<RawLoad>.Failed("bad_value"));

    // ---- logs

    /// <summary>
    /// The last <paramref name="lines"/> (1 to 200) of a log: at most 256 KiB read and 10 seconds; kept for 3 seconds; at most 20 reads that are not from the cache in 10 seconds, all containers together (then <c>busy</c>).
    /// A cut stream ends in the middle of a line: that line is left out and <see cref="LogTail.Truncated"/> says so.
    /// </summary>
    public Task<EngineReply<LogTail>> LogsAsync(string nameOrId, int lines, CancellationToken ct) => ReadLogsAsync(nameOrId, lines, MaxLogLines, MaxLogBytes, LogLimit, true, ct);

    /// <summary>
    /// The recent log for a file the person downloads: up to <see cref="MaxDownloadLines"/> lines, at most 8 MiB read and 30 seconds; never kept, but counted in the same rate as every log read (then <c>busy</c>).
    /// </summary>
    public Task<EngineReply<LogTail>> RecentLogsAsync(string nameOrId, int lines, CancellationToken ct) => ReadLogsAsync(nameOrId, lines, MaxDownloadLines, MaxDownloadBytes, TimeSpan.FromSeconds(30), false, ct);

    private const int MaxLogAttempts = 5;

    private async Task<EngineReply<LogTail>> ReadLogsAsync(string nameOrId, int lines, int maxLines, int maxBytes, TimeSpan limit, bool cached, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(nameOrId) || lines < 1 || lines > maxLines) return EngineReply<LogTail>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<LogTail>.Failed(gate);
        var now = _time.GetTimestamp();
        lock (_logGate)
        {
            if (cached && _logCache.TryGetValue((nameOrId, lines), out var kept) && _time.GetElapsedTime(kept.At, now) < LogCache) return EngineReply<LogTail>.Done(kept.Tail);
            _logReads.RemoveAll(t => _time.GetElapsedTime(t, now) >= LogRateWindow);
            if (_logReads.Count >= LogRate) return EngineReply<LogTail>.Failed("busy");
            _logReads.Add(now);
        }
        // Docker sends the requested lines oldest first, and a read over the byte cap keeps the first bytes: those are the oldest lines. So when the answer is cut, ask again for fewer lines
        // (a little less than the lines that fitted) until the newest lines fit; the answer then says it is shortened (Cut) and holds fewer lines than were asked for.
        var found = new List<LogLine>();
        var cut = false;
        for (int ask = lines, attempt = 1; ; ask = Math.Max(1, found.Count * 9 / 10), attempt++)
        {
            var query = Query(("stdout", "1"), ("stderr", "1"), ("tail", ask.ToString()), ("timestamps", "1"));
            var raw = await SendAsync(HttpMethod.Get, "/containers/" + Uri.EscapeDataString(nameOrId) + "/logs", query, limit, maxBytes, ct, cutIsOk: true);
            if (raw.Code != "ok") return EngineReply<LogTail>.Failed(raw.Code);
            if (Judge(raw.Status) is not "ok" and var code) return EngineReply<LogTail>.Failed(code);
            found = [];
            var decoder = new LogDecoder(found.Add);
            try
            {
                decoder.Feed(raw.Body);
                if (!raw.Cut) decoder.Finish();
            }
            catch (InvalidDataException) { return EngineReply<LogTail>.Failed("bad_answer"); }
            if (!raw.Cut) break;
            cut = true;
            if (ask == 1 || attempt == MaxLogAttempts) break;
        }
        var tail = new LogTail(found.Count > lines ? found[^lines..] : found, cut);
        if (cached)
            lock (_logGate)
            {
                if (_logCache.Count >= LogCacheEntries) _logCache.Clear();
                _logCache[(nameOrId, lines)] = (_time.GetTimestamp(), tail);
            }
        return EngineReply<LogTail>.Done(tail);
    }

    /// <summary>
    /// A log as it grows: <paramref name="onLine"/> gets each line until the engine ends the stream, <see cref="FollowLimit"/> (two minutes) has passed (that is the normal end: the answer is "ok" and the caller asks again), or
    /// the token is cancelled (the answer is <c>cancelled</c>). The last <paramref name="tail"/> lines (0 to 200) come first.
    /// </summary>
    public async Task<EngineReply<bool>> FollowLogsAsync(string nameOrId, int tail, Action<LogLine> onLine, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(nameOrId) || tail is < 0 or > MaxLogLines) return EngineReply<bool>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(FollowLimit);
        try
        {
            var query = Query(("stdout", "1"), ("stderr", "1"), ("follow", "1"), ("tail", tail.ToString()), ("timestamps", "1"));
            using var request = new HttpRequestMessage(HttpMethod.Get, Target("/containers/" + Uri.EscapeDataString(nameOrId) + "/logs", query));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (Judge((int)response.StatusCode) is not "ok" and var code) return EngineReply<bool>.Failed(code);
            await using var body = await response.Content.ReadAsStreamAsync(deadline.Token);
            var decoder = new LogDecoder(onLine);
            var buffer = new byte[16 * 1024];
            int n;
            while ((n = await body.ReadAsync(buffer, deadline.Token)) > 0) decoder.Feed(buffer.AsSpan(0, n));
            decoder.Finish();
            return EngineReply<bool>.Done(true);
        }
        catch (InvalidDataException) { return EngineReply<bool>.Failed("bad_answer"); }
        catch (OperationCanceledException) { return ct.IsCancellationRequested ? EngineReply<bool>.Failed("cancelled") : EngineReply<bool>.Done(true); }
        catch (Exception e) when (e is HttpRequestException or SocketException or IOException or InvalidOperationException) { return EngineReply<bool>.Failed("unreachable"); }
    }

    // ---- writes: start, stop, restart of one container

    /// <summary>Starts a container: true when it was started, false when it was running already (Docker's 304).</summary>
    public Task<EngineReply<bool>> StartAsync(string nameOrId, CancellationToken ct) => ActAsync(nameOrId, "start", "", ct);

    /// <summary>Stops a container: Docker waits <see cref="StopGraceSeconds"/> for it, then kills it. True when it was stopped, false when it was stopped already.</summary>
    public Task<EngineReply<bool>> StopAsync(string nameOrId, CancellationToken ct) => ActAsync(nameOrId, "stop", Query(("t", StopGraceSeconds.ToString())), ct);

    /// <summary>Freezes the processes of a container (the engine's pause): true when it was paused. A container that does not run is refused (409).</summary>
    public Task<EngineReply<bool>> PauseAsync(string nameOrId, CancellationToken ct) => ActAsync(nameOrId, "pause", "", ct);

    /// <summary>Lets a paused container go on.</summary>
    public Task<EngineReply<bool>> UnpauseAsync(string nameOrId, CancellationToken ct) => ActAsync(nameOrId, "unpause", "", ct);

    public Task<EngineReply<bool>> RestartAsync(string nameOrId, CancellationToken ct) => ActAsync(nameOrId, "restart", Query(("t", StopGraceSeconds.ToString())), ct);

    private async Task<EngineReply<bool>> ActAsync(string nameOrId, string verb, string query, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(nameOrId)) return EngineReply<bool>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/containers/" + Uri.EscapeDataString(nameOrId) + "/" + verb, query, WriteLimit, 64 * 1024, ct);
        if (raw.Code != "ok") return EngineReply<bool>.Failed(raw.Code);
        return raw.Status switch { 204 or 200 => EngineReply<bool>.Done(true), 304 => EngineReply<bool>.Done(false), 404 => EngineReply<bool>.Failed("not_found"), _ => EngineReply<bool>.Failed("refused") };
    }

    // ---- writes: remove a container or a volume, and the helper container of a copy (decision 69)

    /// <summary>The longest a helper container may take (a copy of a big volume), and the time to pull its image.</summary>
    public static readonly TimeSpan HelperLimit = TimeSpan.FromHours(6), PullLimit = TimeSpan.FromMinutes(10);

    /// <summary>One volume by its name: the Compose project Docker recorded on it. A volume that is gone is <c>not_found</c>.</summary>
    public Task<EngineReply<VolumeFacts>> InspectVolumeAsync(string name, CancellationToken ct) =>
        EngineNames.IsPlain(name) ? GetAsync("/volumes/" + Uri.EscapeDataString(name), "", ReadLimit, EngineParse.Volume, ct) : Task.FromResult(EngineReply<VolumeFacts>.Failed("bad_value"));

    private async Task<EngineReply<bool>> DeleteAsync(string path, string query, CancellationToken ct)
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Delete, path, query, WriteLimit, 64 * 1024, ct);
        if (raw.Code != "ok") return EngineReply<bool>.Failed(raw.Code);
        return raw.Status switch { 204 or 200 => EngineReply<bool>.Done(true), 404 => EngineReply<bool>.Failed("not_found"), 409 => EngineReply<bool>.Failed("conflict"), _ => EngineReply<bool>.Failed("refused") };
    }

    /// <summary>Removes a container that is not running (Docker says <c>conflict</c> for one that is, unless <paramref name="force"/>), without its anonymous volumes: what is kept in a volume is not lost with the container.</summary>
    public Task<EngineReply<bool>> RemoveContainerAsync(string nameOrId, bool force, CancellationToken ct) =>
        EngineNames.IsPlain(nameOrId) ? DeleteAsync("/containers/" + Uri.EscapeDataString(nameOrId), Query(("v", "0"), ("force", force ? "1" : "0")), ct) : Task.FromResult(EngineReply<bool>.Failed("bad_value"));

    /// <summary>Removes a volume. Docker answers <c>conflict</c> for one that a container uses (a stopped one too).</summary>
    public Task<EngineReply<bool>> RemoveVolumeAsync(string name, CancellationToken ct) =>
        EngineNames.IsPlain(name) ? DeleteAsync("/volumes/" + Uri.EscapeDataString(name), "", ct) : Task.FromResult(EngineReply<bool>.Failed("bad_value"));

    /// <summary>Makes a volume of the default driver; <paramref name="labels"/> are the labels Compose puts on its own volumes, so a volume made ahead of the first start is one Compose takes as its own.</summary>
    public async Task<EngineReply<bool>> CreateVolumeAsync(string name, CancellationToken ct, IReadOnlyDictionary<string, string>? labels = null)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<bool>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/volumes/create", "", WriteLimit, 64 * 1024, ct, json: JsonSerializer.Serialize(new { Name = name, Labels = labels ?? new Dictionary<string, string>() }));
        if (raw.Code != "ok") return EngineReply<bool>.Failed(raw.Code);
        return raw.Status is 200 or 201 ? EngineReply<bool>.Done(true) : EngineReply<bool>.Failed("refused");
    }

    /// <summary>Whether an image reference (a name with a tag or a fingerprint) is on this machine.</summary>
    public async Task<EngineReply<bool>> HasImageAsync(string reference, CancellationToken ct)
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Get, "/images/" + Uri.EscapeDataString(reference) + "/json", "", ReadLimit, MaxAnswer, ct);
        return raw.Code != "ok" ? EngineReply<bool>.Failed(raw.Code) : raw.Status switch { 200 => EngineReply<bool>.Done(true), 404 => EngineReply<bool>.Done(false), _ => EngineReply<bool>.Failed("refused") };
    }

    /// <summary>The environment and working folder an image brings (<c>Config.Env</c>, <c>Config.WorkingDir</c>); <c>not_found</c> when the image is not on this machine.</summary>
    public Task<EngineReply<ImageConfig>> ImageConfigAsync(string reference, CancellationToken ct) =>
        EngineParse.IsReference(reference) ? GetAsync("/images/" + Uri.EscapeDataString(reference) + "/json", "", ReadLimit, EngineParse.ImageConfigOf, ct) : Task.FromResult(EngineReply<ImageConfig>.Failed("bad_value"));

    /// <summary>Pulls an image (<paramref name="reference"/> is the name, <paramref name="tag"/> a tag or a <c>sha256:</c> fingerprint). The progress Docker streams is read and dropped; an error in it is <c>refused</c>.</summary>
    public async Task<EngineReply<bool>> PullImageAsync(string reference, string tag, CancellationToken ct)
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/images/create", Query(("fromImage", reference), ("tag", tag)), PullLimit, 2 * 1024 * 1024, ct, cutIsOk: true);
        if (raw.Code != "ok") return EngineReply<bool>.Failed(raw.Code);
        if (raw.Status != 200 || Encoding.UTF8.GetString(raw.Body).Contains("\"errorDetail\"", StringComparison.Ordinal)) return EngineReply<bool>.Failed("refused");
        return EngineReply<bool>.Done(true);
    }

    /// <summary>
    /// Pulls an image and tells <paramref name="onLayer"/> each time a layer changes what it says (<c>Pulling fs layer</c>, <c>Download complete</c>, <c>Pull complete</c>, ...): the layer's short id (checked) and Docker's status word (checked). Docker's progress bars are
    /// read and dropped, so a big pull is a handful of lines, not thousands. An <c>errorDetail</c> in the stream is <c>refused</c>; the time limit is <see cref="PullLimit"/>.
    /// </summary>
    public async Task<EngineReply<bool>> PullImageStreamAsync(string reference, string tag, Action<string, string> onLayer, CancellationToken ct)
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(PullLimit);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Target("/images/create", Query(("fromImage", reference), ("tag", tag))));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (Judge((int)response.StatusCode) is not "ok" and var code) return EngineReply<bool>.Failed(code == "not_found" ? "not_found" : "refused");
            await using var body = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var reader = new StreamReader(body, Encoding.UTF8);
            var last = new Dictionary<string, string>();
            string? line;
            var failed = false;
            while ((line = await reader.ReadLineAsync(deadline.Token)) is not null)
            {
                if (line.Length is 0 or > 16 * 1024) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) continue;
                    if (root.TryGetProperty("errorDetail", out _) || root.TryGetProperty("error", out _)) { failed = true; continue; }
                    var id = root.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
                    var status = root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
                    if (id is null || status is null || id.Length > 64 || !EngineNames.IsPlain(id) || status.Length > 40) continue;
                    if (last.TryGetValue(id, out var before) && before == status) continue;
                    last[id] = status;
                    onLayer(id, status);
                }
                catch (JsonException) { }
            }
            return failed ? EngineReply<bool>.Failed("refused") : EngineReply<bool>.Done(true);
        }
        catch (OperationCanceledException) { if (ct.IsCancellationRequested) throw; return EngineReply<bool>.Failed("timeout"); }
        catch (Exception e) when (e is HttpRequestException or SocketException or IOException or InvalidOperationException) { return EngineReply<bool>.Failed("unreachable"); }
    }

    /// <summary>
    /// Removes an image by its <c>sha256:</c> id, or one tag of it (<paramref name="reference"/>). Never forced: Docker answers <c>conflict</c> for an image a container uses (a stopped one too) and for an id that several tags name. The reference
    /// is checked as the references of the engine's own list are.
    /// </summary>
    public Task<EngineReply<bool>> RemoveImageAsync(string reference, CancellationToken ct) =>
        EngineParse.ImageId().IsMatch(reference) || EngineParse.IsReference(reference)
            ? DeleteAsync("/images/" + string.Join('/', reference.Split('/').Select(Uri.EscapeDataString)).Replace("%3A", ":"), Query(("force", "0"), ("noprune", "0")), ct)
            : Task.FromResult(EngineReply<bool>.Failed("bad_value"));

    /// <summary>The disk count for the clean-up (<c>/system/df</c>): slow on a big machine, so a longer time limit.</summary>
    public Task<EngineReply<DiskUsage>> DiskUsageAsync(CancellationToken ct) =>
        GetAsync("/system/df", "", TimeSpan.FromSeconds(60), EngineParse.Usage, ct);

    /// <summary>Removes the build cache that no build uses now (every kind, not only the old); the answer is the space Docker says it gave back.</summary>
    public async Task<EngineReply<long>> PruneBuildCacheAsync(CancellationToken ct)
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<long>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/build/prune", Query(("all", "1")), HelperLimit, 1024 * 1024, ct);
        if (raw.Code != "ok") return EngineReply<long>.Failed(raw.Code);
        if (raw.Status != 200) return EngineReply<long>.Failed("refused");
        try { using var doc = JsonDocument.Parse(raw.Body); return EngineReply<long>.Done(EngineParse.Reclaimed(doc.RootElement)); }
        catch (JsonException) { return EngineReply<long>.Failed("bad_answer"); }
    }

    /// <summary>Makes (does not start) the helper container of a copy: no network, a root file system that cannot be written, no new rights, and only the mounts of <paramref name="spec"/>. Returns its id.</summary>
    public async Task<EngineReply<string>> CreateHelperAsync(string name, HelperSpec spec, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<string>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<string>.Failed(gate);
        var host = new Dictionary<string, object>
        {
            ["NetworkMode"] = "none",
            ["ReadonlyRootfs"] = true,
            ["SecurityOpt"] = new[] { "no-new-privileges" },
            ["Mounts"] = spec.Mounts.Select(m => m.Type == "volume"
                ? (object)new { Type = m.Type, Source = m.Source, Target = m.Target, ReadOnly = m.ReadOnly, VolumeOptions = new { NoCopy = true } }
                : m.Type == "tmpfs" ? new { Type = m.Type, Source = "", Target = m.Target, ReadOnly = false, TmpfsOptions = new { SizeBytes = m.SizeBytes } }
                : new { Type = m.Type, Source = m.Source, Target = m.Target, ReadOnly = m.ReadOnly }).ToArray(),
        };
        if (spec.MemoryBytes > 0) { host["Memory"] = spec.MemoryBytes; host["MemorySwap"] = spec.MemoryBytes; }
        if (spec.PidsLimit > 0) host["PidsLimit"] = spec.PidsLimit;
        var body = new
        {
            Image = spec.Image,
            Cmd = spec.Cmd,
            Labels = spec.Labels ?? new Dictionary<string, string>(),
            NetworkDisabled = true,
            HostConfig = host,
        };
        var raw = await SendAsync(HttpMethod.Post, "/containers/create", Query(("name", name)), WriteLimit, 64 * 1024, ct, json: JsonSerializer.Serialize(body));
        if (raw.Code != "ok") return EngineReply<string>.Failed(raw.Code);
        if (raw.Status != 201) return EngineReply<string>.Failed(raw.Status == 404 ? "not_found" : "refused");
        try
        {
            using var doc = JsonDocument.Parse(raw.Body);
            return doc.RootElement.TryGetProperty("Id", out var id) && id.GetString() is { } text && EngineParse.ContainerId().IsMatch(text) ? EngineReply<string>.Done(text) : EngineReply<string>.Failed("bad_answer");
        }
        catch (JsonException) { return EngineReply<string>.Failed("bad_answer"); }
    }

    /// <summary>Waits until a container has ended and gives its exit code. The wait has the limit <see cref="HelperLimit"/>.</summary>
    public async Task<EngineReply<int>> WaitAsync(string id, CancellationToken ct)
    {
        if (!EngineParse.ContainerId().IsMatch(id)) return EngineReply<int>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<int>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/containers/" + id + "/wait", Query(("condition", "not-running")), HelperLimit, 64 * 1024, ct);
        if (raw.Code != "ok") return EngineReply<int>.Failed(raw.Code);
        if (raw.Status != 200) return EngineReply<int>.Failed(raw.Status == 404 ? "not_found" : "refused");
        try
        {
            using var doc = JsonDocument.Parse(raw.Body);
            return doc.RootElement.TryGetProperty("StatusCode", out var code) && code.TryGetInt32(out var n) ? EngineReply<int>.Done(n) : EngineReply<int>.Failed("bad_answer");
        }
        catch (JsonException) { return EngineReply<int>.Failed("bad_answer"); }
    }

    // ---- events

    /// <summary>
    /// The engine's events as they happen (restarts, crashes, out-of-memory kills, health changes): <paramref name="onEvent"/> gets each one until the token is cancelled or the engine closes the stream. Nothing here keeps a
    /// position: the caller passes <paramref name="since"/> after a gap. The answer is "ok" when the stream ended by itself, <c>cancelled</c> when the token did.
    /// </summary>
    public async Task<EngineReply<bool>> StreamEventsAsync(DateTimeOffset? since, Action<EngineEvent> onEvent, CancellationToken ct)
    {
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        try
        {
            const string containers = "{\"type\":[\"container\"]}";
            var query = since is { } s ? Query(("since", s.ToUnixTimeSeconds().ToString()), ("filters", containers)) : Query(("filters", containers));
            using var request = new HttpRequestMessage(HttpMethod.Get, Target("/events", query));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (Judge((int)response.StatusCode) is not "ok" and var code) return EngineReply<bool>.Failed(code);
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            var lines = new BoundedLines(body, MaxEventLine);
            while (await lines.ReadAsync(ct) is { } line)
            {
                if (line.Length == 0) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (EngineParse.Event(doc.RootElement) is { } e) onEvent(e);
                }
                catch (JsonException) { return EngineReply<bool>.Failed("bad_answer"); }
            }
            if (lines.TooLong) return EngineReply<bool>.Failed("bad_answer");
            return EngineReply<bool>.Done(true);
        }
        catch (OperationCanceledException) { return EngineReply<bool>.Failed("cancelled"); }
        catch (Exception e) when (e is HttpRequestException or SocketException or IOException or InvalidOperationException) { return EngineReply<bool>.Failed("unreachable"); }
    }
}
