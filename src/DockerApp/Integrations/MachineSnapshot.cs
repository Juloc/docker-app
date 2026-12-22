using Base.Web;
using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>The names of the live topics and regions (DECISIONS 36): the pages that follow the machine hold a <c>LiveRegion</c> on the stream of <see cref="Machine"/> and name the region they redraw.</summary>
public static class LiveNames
{
    public const string StreamTerminal = "/api/live/terminal/{id}";
    public const string Machine = "machine", StreamMachine = "/api/live/machine", StreamContainerCells = "/api/live/cells/containers", StreamStackCells = "/api/live/cells/stacks", StreamLogs = "/api/live/logs/{name}", StreamLogsAll = "/api/live/logs-all/{name}", StreamAction = "/api/live/action/{id}", StreamBatch = "/api/live/batch/{id}", StreamInstall = "/api/live/install/{id}", StreamUpdate = "/api/live/update/{id}";
    public const string RegionMachine = "machine", RegionStack = "stack", RegionContainer = "cload", RegionContainerLoad = "cmain", RegionAction = "action", RegionBatch = "batch", RegionInstall = "install", RegionUpdate = "update";

    /// <summary>The topic of the live cells of a list (base decision 446): one per list and language, because the words of a cell are written in the person's language and a listener keeps at most 64 events (<see cref="LiveHub"/>).</summary>
    public static string CellsTopic(string list, string language) => "cells:" + list + ":" + language;
    public static readonly string[] Languages = ["de", "en"];

    public static string TerminalTopic(string id) => "terminal:" + id;
    public static string TerminalStream(string id) => "/api/live/terminal/" + id;
    /// <summary>The topic of a container's log lines. A person who may read protected logs listens on a topic of their own: what Docker gave them is never sent to another (the same rule as the feed's key).</summary>
    public static string LogsTopic(string container, bool trusted = false) => (trusted ? "logs+:" : "logs:") + container;
    public static string ActionTopic(string id) => "action:" + id;
    public static string BatchTopic(string id) => "batch:" + id;
    /// <summary>The live lines of one image build (decision 208).</summary>
    public const string StreamImageBuild = "/api/live/imagebuild/{id}";
    public static string ImageBuildTopic(string id) => "imagebuild:" + id;
    public static string ImageBuildStream(long build) => "/api/live/imagebuild/" + build.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string InstallTopic(string id) => "install:" + id;
    public static string InstallStream(string id) => "/api/live/install/" + id;
    public static string UpdateTopic(string id) => "update:" + id;
    public static string UpdateStream(string id) => "/api/live/update/" + id;
    public static string BatchStream(string id) => "/api/live/batch/" + id;
    public static string LogsStream(string container, bool trusted = false) => (trusted ? "/api/live/logs-all/" : "/api/live/logs/") + container;
    public static string ActionStream(string id) => "/api/live/action/" + id;

    /// <summary>Tells the pages that follow the machine that the numbers or the states changed.</summary>
    public static void MachineChanged(LiveHub hub)
    {
        if (hub.Subscribers(Machine) == 0) return;
        hub.PublishRegion(Machine, RegionMachine);
        hub.PublishRegion(Machine, RegionStack);
        hub.PublishRegion(Machine, RegionContainer);
        hub.PublishRegion(Machine, RegionContainerLoad);
    }
}

/// <summary>
/// The last look at the machine. The page must answer in milliseconds, and a look takes a handful of requests to Docker, so a worker (<see cref="MachineWatcher"/>) keeps this fresh
/// and the page only reads it. A failed look keeps the last good stacks and says why it failed. A look that is done tells the live pages (<see cref="LiveNames"/>).
/// </summary>
public sealed class MachineSnapshot(DockerAccess docker, CatalogFile catalog, TimeProvider time, LiveHub hub)
{
    /// <summary>How often the images and volumes are counted again (Docker's disk count is slow).</summary>
    private static readonly TimeSpan StorageEvery = TimeSpan.FromMinutes(5);

    private volatile MachineView _current = MachineView.NotRead;
    private readonly SemaphoreSlim _one = new(1, 1);
    private StorageView? _storage;
    private DateTimeOffset _storageAt = DateTimeOffset.MinValue;

    public MachineView Current => _current;

    private volatile bool _recount;

    /// <summary>The next look counts the images and the volumes again (after something that changes them: a volume deleted or restored), not in five minutes.</summary>
    public void RecountStorage() => _recount = true;

    public async Task RefreshAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var list = await docker.ContainersAsync(ct);
            // one more try before the page says "Docker does not answer": a single slow answer of a busy machine is no outage (user test F20)
            if (!list.Ok && list.Code is "unreachable" or "busy") { await Task.Delay(700, ct); list = await docker.ContainersAsync(ct); }
            if (!list.Ok) { _current = _current with { Error = list.Code }; return; }
            var version = await docker.VersionAsync(ct);
            _current = MachineBuild.Build(list.Value!, version.Value, catalog.Read(), time.GetUtcNow()) with { Storage = _storage };
            LiveNames.MachineChanged(hub);
            if (_recount || time.GetUtcNow() - _storageAt >= StorageEvery)
            {
                _recount = false;
                _storageAt = time.GetUtcNow();                  // also after a failure: it is tried again in five minutes, not at every look
                var storage = await docker.StorageAsync(ct);
                if (storage.Ok) { _storage = storage.Value! with { At = time.GetUtcNow() }; _current = _current with { Storage = _storage }; }
            }
        }
        finally
        {
            _one.Release();
            LiveNames.MachineChanged(hub);
        }
    }
}
