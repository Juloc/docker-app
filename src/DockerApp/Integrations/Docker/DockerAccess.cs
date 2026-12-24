using DockerApp.Adopt;
using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>
/// What the app does with Docker, with the rules of what it may touch (the filter's job before DECISIONS 65, now in C#): it shows containers that carry a family label or a Compose project (<see cref="Protection.IsVisible"/>),
/// reads their load and logs, and starts and stops them under the rules of <see cref="Guard"/> (decision 100: a tool never touches a protected one (<see cref="Protection"/>); a person may, with a yes for the core, and never stops the app itself). The logs of protected containers are for a caller who says it may write (<c>trusted</c>; the
/// app says so only for a person with <c>docker.write</c>, and keeps their feed apart, DECISIONS 39). One writing action runs at a time (<c>busy</c>). The pages, the watchers and the tools use this class; only it uses
/// <see cref="DockerEngine"/> for them.
/// </summary>
public sealed partial class DockerAccess
{
    public const int MaxContainers = 200, MaxStats = 100, StatsAtOnce = 8;
    public static readonly TimeSpan WriteDeadline = TimeSpan.FromSeconds(150), StartDeadline = TimeSpan.FromSeconds(60);

    private readonly DockerEngine _engine;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DockerAccess> _log;
    private readonly SemaphoreSlim _write = new(1, 1);
    private volatile IReadOnlySet<string>? _own;

    public DockerAccess(DockerEngine engine, IConfiguration configuration, ILogger<DockerAccess> log)
    {
        _engine = engine;
        _configuration = configuration;
        _log = log;
        _selfId = new(() => Protection.SelfId(_configuration["DOCKER_SELF_ID"], _configuration["HOSTNAME"], Read("/proc/self/cgroup"), Read("/proc/self/mountinfo")));
        Protected = Protection.Parse(configuration["DOCKER_PROTECTED"], out var ignored);
        foreach (var name in ignored) _log.LogWarning("DOCKER_PROTECTED: the name {Name} is not a plain name and is ignored", name);
    }

    /// <summary>The names no start or stop may touch: <c>DOCKER_PROTECTED</c> (comma separated; the root-owned stack file of the machine sets it). The app's own project is protected by itself, on top of these.</summary>
    public IReadOnlySet<string> Protected { get; }

    public Task<EngineReply<EngineVersion>> VersionAsync(CancellationToken ct) => _engine.VersionAsync(ct);

    // ---- what is there

    private static string? StackOf(IReadOnlyDictionary<string, string> labels) => labels.TryGetValue("com.docker.compose.project", out var p) && EngineNames.IsPlain(p) ? p : null;

    /// <summary>The containers that are shown (running or not), as Docker lists them.</summary>
    private async Task<EngineReply<List<ContainerSummary>>> ShownAsync(bool all, CancellationToken ct)
    {
        var list = await _engine.ListContainersAsync(all, ct);
        return list.Ok ? EngineReply<List<ContainerSummary>>.Done([.. list.Value!.Where(c => Protection.IsVisible(c.Labels)).DistinctBy(c => c.FullId).Take(MaxContainers)]) : list.Carry<List<ContainerSummary>>();
    }

    /// <summary>What a look at one thing that went away, or that Docker answers oddly for, does: it is left out. Anything else (Docker away, a deadline) stops the whole look.</summary>
    private static bool LeftOut(string code) => code is "not_found" or "refused" or "bad_answer";

    /// <summary>
    /// The RUNNING containers the app does not show (no Compose project, no family label: made by hand). Only the machine backup reads them, to dump a plain database and to say what it cannot back up; nothing is changed on them.
    /// A container that goes away between the list and the look is left out.
    /// </summary>
    public async Task<EngineReply<IReadOnlyList<ContainerFacts>>> HiddenContainersAsync(CancellationToken ct)
    {
        var list = await _engine.ListContainersAsync(false, ct);
        if (!list.Ok) return list.Carry<IReadOnlyList<ContainerFacts>>();
        var rows = new List<ContainerFacts>();
        foreach (var s in list.Value!.Where(c => !Protection.IsVisible(c.Labels)).DistinctBy(c => c.FullId).Take(MaxContainers))
        {
            var one = await _engine.InspectContainerAsync(s.FullId, ct);
            if (!one.Ok) { if (LeftOut(one.Code)) continue; return one.Carry<IReadOnlyList<ContainerFacts>>(); }
            rows.Add(one.Value!);
        }
        return EngineReply<IReadOnlyList<ContainerFacts>>.Done(rows);
    }

    /// <summary>
    /// The shown containers with their state, health and image fingerprints: the list, one look at each container and one at each of their images. A container that goes away or loses its label between the requests is left out;
    /// an image that is gone leaves its container without a fingerprint.
    /// </summary>
    public async Task<EngineReply<IReadOnlyList<ContainerFacts>>> ContainersAsync(CancellationToken ct)
    {
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return shown.Carry<IReadOnlyList<ContainerFacts>>();
        var rows = new List<ContainerFacts>();
        foreach (var s in shown.Value!)
        {
            var one = await _engine.InspectContainerAsync(s.FullId, ct);
            if (!one.Ok) { if (LeftOut(one.Code)) continue; return one.Carry<IReadOnlyList<ContainerFacts>>(); }
            rows.Add(one.Value!);
        }
        var images = new Dictionary<string, ImageFacts?>();
        foreach (var id in rows.Select(r => r.ImageId).OfType<string>().Distinct())
        {
            var image = await _engine.InspectImageAsync(id, ct);
            if (!image.Ok && !LeftOut(image.Code)) return image.Carry<IReadOnlyList<ContainerFacts>>();
            images[id] = image.Ok ? image.Value : null;
        }
        return EngineReply<IReadOnlyList<ContainerFacts>>.Done([.. rows.Select(r => r.ImageId is { } id && images.GetValueOrDefault(id) is { } i ? r with { Fingerprints = i.Fingerprints, Version = i.Version } : r)]);
    }

    /// <summary>
    /// The Compose projects that are on the machine (running or not), as their containers' labels tell of them: the folder and the files they were started with, and their containers. Asks Docker once (the list); the file itself is not read here.
    /// </summary>
    public async Task<EngineReply<IReadOnlyList<FoundProject>>> ProjectsAsync(CancellationToken ct)
    {
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return shown.Carry<IReadOnlyList<FoundProject>>();
        var found = new List<FoundProject>();
        foreach (var group in shown.Value!.Where(c => StackOf(c.Labels) is not null).GroupBy(c => StackOf(c.Labels)!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var labels = group.Select(c => c.Labels).ToList();
            string? One(string key) => labels.Select(l => l.GetValueOrDefault(key)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
            var files = (One("com.docker.compose.project.config_files") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            found.Add(new FoundProject(group.Key, One("com.docker.compose.project.working_dir"), files, [.. group.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => new FoundContainer(c.Name, c.Labels.GetValueOrDefault("com.docker.compose.service"), c.State, c.State == "running"))],
                labels.Any(l => l.ContainsKey("io.julos.kind") || l.ContainsKey("io.julos.app"))));
        }
        return EngineReply<IReadOnlyList<FoundProject>>.Done(found);
    }

    /// <summary>What a rebuilt file needs of one shown container (see <see cref="EngineParse.Rebuild"/>; never a value of its environment).</summary>
    public async Task<EngineReply<RebuildService>> RebuildAsync(string name, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<RebuildService>.Failed("bad_value");
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return shown.Carry<RebuildService>();
        return shown.Value!.FirstOrDefault(c => c.Name == name) is { } found ? await _engine.InspectRebuildAsync(found.FullId, ct) : EngineReply<RebuildService>.Failed("not_found");
    }

    /// <summary>The disk Docker lives on (the one the data folder is on): its size and the room that is left; zeros when it cannot be read.</summary>
    public (long Total, long Free) Disk()
    {
        try
        {
            var disk = new DriveInfo(_configuration["DOCKER_DISK_PATH"] is { Length: > 0 } path ? path : "/data");
            return (disk.TotalSize, disk.AvailableFreeSpace);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return (0, 0); }
    }

    /// <summary>The load of every running shown container (at most 100), the machine's cores and memory, and the disk Docker lives on. The counters only grow; the caller makes rates from two looks.</summary>
    public async Task<EngineReply<LoadReading>> LoadAsync(CancellationToken ct)
    {
        var running = await ShownAsync(all: false, ct);
        if (!running.Ok) return running.Carry<LoadReading>();
        var rows = new List<RawLoad>();
        string? stop = null;
        await Parallel.ForEachAsync(running.Value!.Take(MaxStats), new ParallelOptions { MaxDegreeOfParallelism = StatsAtOnce, CancellationToken = ct }, async (c, token) =>
        {
            var one = await _engine.StatsAsync(c.Name, token);
            lock (rows)
            {
                if (one.Ok) rows.Add(one.Value!);
                else if (!LeftOut(one.Code)) stop ??= one.Code;
            }
        });
        if (stop is not null) return EngineReply<LoadReading>.Failed(stop);
        var info = await _engine.InfoAsync(ct);
        if (!info.Ok) return info.Carry<LoadReading>();
        var (total, free) = Disk();
        return EngineReply<LoadReading>.Done(new LoadReading(new HostLoad(info.Value!.Cpus, info.Value.MemTotal, total, free), [.. rows.OrderBy(r => r.Name, StringComparer.Ordinal)]));
    }

    /// <summary>The machine's name, the images (count and size) and the volumes with their sizes: the numbers of the status strip. Docker's disk count is slow, so the caller asks rarely.</summary>
    public async Task<EngineReply<StorageView>> StorageAsync(CancellationToken ct)
    {
        var images = await _engine.ListImagesAsync(ct);
        if (!images.Ok) return images.Carry<StorageView>();
        var stores = await _engine.ListStoresAsync(ct);
        if (!stores.Ok) return stores.Carry<StorageView>();
        var info = await _engine.InfoAsync(ct);
        return EngineReply<StorageView>.Done(new StorageView(info.Ok ? info.Value!.Name : null, images.Value!.Count, images.Value.Sum(i => i.Size), stores.Value!.Volumes, images.Value, null, stores.Value.ContainerBytes, stores.Value.CacheBytes));
    }

    /// <summary>The settings of one shown container (the names of its environment, never a value). Any caller who may read may see them: nothing in them is a secret.</summary>
    public async Task<EngineReply<ContainerDetails>> DetailsAsync(string name, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<ContainerDetails>.Failed("bad_value");
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return shown.Carry<ContainerDetails>();
        return shown.Value!.FirstOrDefault(c => c.Name == name) is { } found ? await _engine.InspectDetailsAsync(found.FullId, ct) : EngineReply<ContainerDetails>.Failed("not_found");
    }

    /// <summary>The mounts and <c>BASE_DATA</c> of one container of the last look, by its id (a connect, decision 174).</summary>
    public Task<EngineReply<RunningFacts>> RunningFactsAsync(string fullId, CancellationToken ct) => _engine.InspectRunningAsync(fullId, ct);

    // ---- who is protected

    private readonly Lazy<string?> _selfId;

    /// <summary>
    /// What the pages treat as shielded: the names and projects of <c>DOCKER_PROTECTED</c> and of the app's own container, found among the containers of the last look (no call to Docker; the id comes from the setting, the hostname or the control
    /// group). The pages leave out the buttons of these; the actions refuse them as before (<see cref="ActAsync"/>).
    /// </summary>
    public IReadOnlySet<string> Shielded(MachineView view)
    {
        var own = OwnOf(view);
        return own is null ? Protected : new HashSet<string>(Protected.Concat(own));
    }

    /// <summary>The names and the project of the app's own container among the containers of a look (no call to Docker); null when they cannot be told.</summary>
    public IReadOnlySet<string>? OwnOf(MachineView view) =>
        Protection.OwnNames(view.Stacks.SelectMany(s => s.Containers.Select(c => (c.Id, c.Name, c.Stack))), _selfId.Value);

    /// <summary>The names and the project of the app's own container (found once); null when the app cannot tell which container is its own: then nothing is started or stopped and no protected log is read (fail closed).</summary>
    private async Task<IReadOnlySet<string>?> OwnAsync(CancellationToken ct)
    {
        if (_own is { } known) return known;
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return null;
        var id = _selfId.Value;
        var own = Protection.OwnNames(shown.Value!.Select(c => (c.FullId, c.Name, StackOf(c.Labels))), id);
        if (own is null) _log.LogWarning("The app's own container was not found among the visible ones (DOCKER_SELF_ID, the hostname or the control group do not name one): no start or stop is allowed");
        return _own = own;
    }

    /// <summary>
    /// What a container has that nobody asked for it, as the engine of this machine is set up (decision 230): the daemon's logging driver with no options, and what the app's own container got for the settings its file says nothing of
    /// (<see cref="DockerApp.Drift.Traits.DaemonWords"/>: logging options, default limits, the runtime), so what the daemon gives every container is no setting of a stack.
    /// </summary>
    public async Task<IReadOnlyList<IReadOnlySet<string>>> EngineDefaultsAsync(CancellationToken ct)
    {
        var info = await _engine.InfoAsync(ct);
        var found = new List<IReadOnlySet<string>> { new HashSet<string>(StringComparer.Ordinal) { "logging\tdriver=" + ((info.Ok ? info.Value!.LogDriver : null) ?? "json-file") } };
        if (_selfId.Value is { } id && await ShownAsync(all: true, ct) is { Ok: true } shown && shown.Value!.FirstOrDefault(c => Protection.IsSelf(c.FullId, id)) is { } own
            && await _engine.InspectRebuildAsync(own.FullId, ct) is { Ok: true } mine)
            foreach (var word in DockerApp.Drift.Traits.DaemonWords)
                found.Add((mine.Value!.Traits ?? new HashSet<string>()).Where(i => DockerApp.Drift.Traits.Word(i) == word).ToHashSet(StringComparer.Ordinal));
        return found;
    }

    /// <summary>The networks the app's own container is on, from containers already looked at (no call to Docker); null when the app cannot tell which container is its own (decision 224).</summary>
    public IReadOnlySet<string>? OwnNetworks(IEnumerable<ContainerFacts> all) =>
        _selfId.Value is { } id && all.FirstOrDefault(c => Protection.IsSelf(c.FullId, id)) is { } mine ? mine.Networks?.Keys.ToHashSet(StringComparer.Ordinal) : null;

    /// <summary>The names and the project of the app's own container (found once, one call to Docker); null when the app cannot tell which container is its own (fail closed).</summary>
    public Task<IReadOnlySet<string>?> OwnNamesAsync(CancellationToken ct) => OwnAsync(ct);

    private static string? Read(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---- logs

    /// <summary>The container of a name among the shown ones; the log of a protected one (the core's, the app's own) only when <paramref name="trusted"/> (<see cref="Guard.LogRefusal"/>).</summary>
    private async Task<EngineReply<ContainerSummary>> LogTargetAsync(string name, bool trusted, CancellationToken ct)
    {
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return shown.Carry<ContainerSummary>();
        if (shown.Value!.FirstOrDefault(c => c.Name == name) is not { } found) return EngineReply<ContainerSummary>.Failed("not_found");
        if (trusted) return EngineReply<ContainerSummary>.Done(found);
        // the log of a protected container (the core's, the app's own project) may hold setup codes
        if (await OwnAsync(ct) is not { } own) return EngineReply<ContainerSummary>.Failed("self_unknown");
        return Guard.LogRefusal(Guard.StandingOf(Protected, own, found.Name, StackOf(found.Labels)), trusted) is { } code ? EngineReply<ContainerSummary>.Failed(code) : EngineReply<ContainerSummary>.Done(found);
    }

    /// <summary>The last lines (1 to 200) of a shown container's log.</summary>
    public async Task<EngineReply<LogTail>> LogsAsync(string name, int lines, bool trusted, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name) || lines is < 1 or > DockerEngine.MaxLogLines) return EngineReply<LogTail>.Failed("bad_value");
        var target = await LogTargetAsync(name, trusted, ct);
        return target.Ok ? await _engine.LogsAsync(target.Value!.FullId, lines, ct) : target.Carry<LogTail>();
    }

    /// <summary>The recent log (1 to 10000 lines) of a shown container for a file; the rules of <see cref="LogsAsync"/> hold.</summary>
    public async Task<EngineReply<LogTail>> RecentLogsAsync(string name, int lines, bool trusted, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name) || lines is < 1 or > DockerEngine.MaxDownloadLines) return EngineReply<LogTail>.Failed("bad_value");
        var target = await LogTargetAsync(name, trusted, ct);
        return target.Ok ? await _engine.RecentLogsAsync(target.Value!.FullId, lines, ct) : target.Carry<LogTail>();
    }

    /// <summary>A log as it grows (see <see cref="DockerEngine.FollowLogsAsync"/>); the rules of <see cref="LogsAsync"/> hold.</summary>
    public async Task<EngineReply<bool>> FollowAsync(string name, int lines, bool trusted, Action<LogLine> onLine, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name) || lines is < 0 or > DockerEngine.MaxLogLines) return EngineReply<bool>.Failed("bad_value");
        var target = await LogTargetAsync(name, trusted, ct);
        return target.Ok ? await _engine.FollowLogsAsync(target.Value!.FullId, lines, onLine, ct) : target.Carry<bool>();
    }

    // ---- start, stop, restart

    /// <summary>
    /// Starts, stops or restarts one container (<paramref name="scope"/> "container") or every container of a Compose project ("project"); <paramref name="onProgress"/> gets each step. A stop goes in the reverse order
    /// of the dependencies, a start in their order. A restart is the stop of what runs, then the start of all: its second half has a time of its own and does not look at the caller, so a caller that leaves cannot leave a
    /// stack stopped. One at a time (<c>busy</c>). Refused before anything is sent: a name that is no plain name (<c>bad_value</c>), nothing of that name (<c>not_found</c>), an app that does not know which container is its
    /// own (<c>self_unknown</c>), and what the guard says (<see cref="Guard.Refusal"/>): <c>protected</c> for a caller that is no person's click (the default), <c>self_stop</c> and <c>confirm_core</c> for a person.
    /// The app's own container is restarted by Docker itself (it cannot start itself again once it has stopped), after the others.
    /// </summary>
    public async Task<ActResult> ActAsync(string scope, string verb, string target, Action<ActionProgress> onProgress, CancellationToken ct, Asker by = default)
    {
        if (scope is not ("container" or "project") || verb is not ("start" or "stop" or "restart" or "pause" or "unpause") || scope == "project" && verb is "pause" or "unpause" || !EngineNames.IsPlain(target)) return new ActResult("bad_value", []);
        if (!await _write.WaitAsync(0, CancellationToken.None)) return new ActResult("busy", []);
        try
        {
            var shown = await ContainersAsync(ct);
            if (!shown.Ok) return new ActResult(shown.Code, []);
            var chosen = shown.Value!.Where(c => scope == "container" ? c.Name == target : c.Stack == target).ToList();
            if (chosen.Count == 0) return new ActResult("not_found", []);
            if (await OwnAsync(ct) is not { } own) return new ActResult("self_unknown", []);
            var standing = chosen.Max(c => Guard.StandingOf(Protected, own, c.Name, c.Stack));
            if (Guard.Refusal(standing, verb, by) is { } refused) return new ActResult(refused, []);
            if (verb is "pause" or "unpause") return await PauseStepAsync(verb, chosen[0], onProgress, ct);
            var order = Protection.StartOrder(chosen);
            if (verb == "restart" && standing == Standing.Self && _selfId.Value is { } selfId && order.Any(r => Protection.IsSelf(r.FullId, selfId)))
            {
                var others = order.Where(r => !Protection.IsSelf(r.FullId, selfId)).ToList();
                var first = others.Count > 0 ? await RunAsync(true, true, others, onProgress, ct) : new ActResult("ok", []);
                if (!first.Ok) return first;
                var me = order.First(r => Protection.IsSelf(r.FullId, selfId));
                onProgress(new("stop", me.Name, "begin"));
                var again = await _engine.RestartAsync(me.FullId, ct);       // Docker stops and starts it: the app itself ends with this call
                onProgress(new("stop", me.Name, again.Ok ? "done" : "failed"));
                return again.Ok ? new ActResult("ok", []) : new ActResult(again.Code, [me.Name]);
            }
            return await RunAsync(verb != "start", verb != "stop", order, onProgress, ct);
        }
        finally { _write.Release(); }
    }

    /// <summary>
    /// What the guard says about an action, asked before a job is made (a question must not start a job): null when it may go on (or when there is nothing to judge: Docker away, nothing of that name; the action itself says so), else the code of
    /// <see cref="Guard.Refusal"/> or <c>self_unknown</c>. The action asks the same again when it runs.
    /// </summary>
    public async Task<string?> RefusalAsync(string scope, string verb, string target, Asker by, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(target)) return null;
        var shown = await ShownAsync(all: true, ct);
        if (!shown.Ok) return null;
        var chosen = shown.Value!.Where(c => scope == "container" ? c.Name == target : StackOf(c.Labels) == target).ToList();
        if (chosen.Count == 0) return null;
        if (await OwnAsync(ct) is not { } own) return "self_unknown";
        return Guard.Refusal(chosen.Max(c => Guard.StandingOf(Protected, own, c.Name, StackOf(c.Labels))), verb, by);
    }

    /// <summary>
    /// Pauses or unpauses ONE shown, unprotected container (decision 88), with its progress lines. Only a container that runs is paused (a stopped one is <c>not_running</c>; one that is paused already is "unchanged"); only a paused one is
    /// unpaused (a running one is "unchanged", a stopped one <c>not_running</c>). Docker's own refusal is "failed".
    /// </summary>
    private async Task<ActResult> PauseStepAsync(string verb, ContainerFacts row, Action<ActionProgress> onProgress, CancellationToken ct)
    {
        var from = verb == "pause" ? "running" : "paused";
        var already = verb == "pause" ? "paused" : "running";
        if (row.State == already) { onProgress(new(verb, row.Name, "unchanged")); return new ActResult("ok", []); }
        if (row.State != from) return new ActResult("not_running", []);
        onProgress(new(verb, row.Name, "begin"));
        using var command = CancellationTokenSource.CreateLinkedTokenSource(ct);
        command.CancelAfter(WriteDeadline);
        EngineReply<bool> reply;
        try { reply = verb == "pause" ? await _engine.PauseAsync(row.FullId, command.Token) : await _engine.UnpauseAsync(row.FullId, command.Token); }
        catch (OperationCanceledException) { reply = EngineReply<bool>.Failed(ct.IsCancellationRequested ? "cancelled" : "timeout"); }
        if (reply.Ok) { onProgress(new(verb, row.Name, reply.Value ? "done" : "unchanged")); return new ActResult("ok", []); }
        onProgress(new(verb, row.Name, "failed"));
        return reply.Code is "not_found" or "refused" ? new ActResult("ok", [row.Name]) : new ActResult(reply.Code, [row.Name]);
    }

    private async Task<ActResult> RunAsync(bool stop, bool start, List<ContainerFacts> order, Action<ActionProgress> onProgress, CancellationToken ct)
    {
        var failed = new List<string>();
        string? pending = null;
        if (stop)
        {
            using var command = CancellationTokenSource.CreateLinkedTokenSource(ct);
            command.CancelAfter(WriteDeadline);
            foreach (var row in Enumerable.Reverse(order))
            {
                var (state, fault) = await StepAsync("stop", row, softly: false, onProgress, command.Token, ct);
                if (state == "failed") failed.Add(row.Name);
                if (fault is not null) { pending = fault; break; }                  // a deadline, a caller that left, Docker away: what was stopped is still started
            }
            if (pending is not null && !start) return new ActResult(pending, failed);
        }
        if (start)
        {
            foreach (var row in order)
            {
                // the second half of a restart has a call of its own: no deadline of the command, no look at the caller
                using var own = stop ? new CancellationTokenSource(StartDeadline) : CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (!stop) own.CancelAfter(WriteDeadline);
                var (state, fault) = await StepAsync("start", row with { Running = row.Running && !stop }, softly: stop, onProgress, own.Token, ct);
                if (state == "failed") failed.Add(row.Name);
                if (fault is not null) { pending ??= fault; break; }
            }
        }
        return new ActResult(pending ?? "ok", failed);
    }

    /// <summary>
    /// One start or one stop with its progress lines: "done", "unchanged" or "failed", and the code of a fault that ends the command (null for none). Only the full id of a checked, shown container is ever sent. A container
    /// that is gone or that Docker refuses is "failed" and the command goes on; with <paramref name="softly"/> (the second half of a restart) every fault is that.
    /// </summary>
    private async Task<(string State, string? Fault)> StepAsync(string phase, ContainerFacts row, bool softly, Action<ActionProgress> onProgress, CancellationToken token, CancellationToken caller)
    {
        if (row.Running == (phase == "start")) { onProgress(new(phase, row.Name, "unchanged")); return ("unchanged", null); }
        onProgress(new(phase, row.Name, "begin"));
        EngineReply<bool> reply;
        try { reply = phase == "stop" ? await _engine.StopAsync(row.FullId, token) : await _engine.StartAsync(row.FullId, token); }
        catch (OperationCanceledException) { reply = EngineReply<bool>.Failed(caller.IsCancellationRequested ? "cancelled" : "timeout"); }
        if (reply.Ok) { var state = reply.Value ? "done" : "unchanged"; onProgress(new(phase, row.Name, state)); return (state, null); }
        onProgress(new(phase, row.Name, "failed"));
        return ("failed", reply.Code is "not_found" or "refused" || softly ? null : reply.Code);
    }
}
