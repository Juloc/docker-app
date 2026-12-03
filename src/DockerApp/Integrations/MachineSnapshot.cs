using Base.Web;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>The names of the live topics and regions (DECISIONS 36): the pages that follow the machine hold a <c>LiveRegion</c> on the stream of <see cref="Machine"/> and name the region they redraw.</summary>
public static class LiveNames
{
    public const string Machine = "machine", StreamMachine = "/api/live/machine", StreamLogs = "/api/live/logs/{name}", StreamAction = "/api/live/action/{id}";
    public const string RegionMachine = "machine", RegionStack = "stack", RegionContainer = "cload", RegionLogs = "clogs", RegionAction = "action";

    public static string LogsTopic(string container) => "logs:" + container;
    public static string ActionTopic(string id) => "action:" + id;
    public static string LogsStream(string container) => "/api/live/logs/" + container;
    public static string ActionStream(string id) => "/api/live/action/" + id;

    /// <summary>Tells the pages that follow the machine that the numbers or the states changed.</summary>
    public static void MachineChanged(LiveHub hub)
    {
        if (hub.Subscribers(Machine) == 0) return;
        hub.PublishRegion(Machine, RegionMachine);
        hub.PublishRegion(Machine, RegionStack);
        hub.PublishRegion(Machine, RegionContainer);
    }
}

/// <summary>
/// The last look at the machine. The page must answer in milliseconds, and a look takes a handful of requests through the filter to Docker, so a worker (<see cref="MachineWatcher"/>) keeps this fresh
/// and the page only reads it. A failed look keeps the last good stacks and says why it failed. A look that is done tells the live pages (<see cref="LiveNames"/>).
/// </summary>
public sealed class MachineSnapshot(FilterClient filter, CatalogFile catalog, TimeProvider time, LiveHub hub)
{
    private volatile MachineView _current = MachineView.NotRead;
    private readonly SemaphoreSlim _one = new(1, 1);

    public MachineView Current => _current;

    public async Task RefreshAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var list = await filter.AskAsync(FilterCommand.List, ct);
            if (!list.Ok) { _current = _current with { Error = list.Code }; return; }
            var versions = await filter.AskAsync(FilterCommand.Versions, ct);
            _current = MachineBuild.Build(list, versions, catalog.Read(), time.GetUtcNow());
        }
        finally
        {
            _one.Release();
            LiveNames.MachineChanged(hub);
        }
    }
}
