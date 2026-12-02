using DockerApp.Machine;

namespace DockerApp;

/// <summary>
/// The last look at the machine. The page must answer in milliseconds, and a look takes a handful of requests through the filter to Docker, so a worker (<see cref="MachineWatcher"/>) keeps this fresh
/// and the page only reads it. A failed look keeps the last good stacks and says why it failed.
/// </summary>
public sealed class MachineSnapshot(FilterClient filter, CatalogFile catalog, TimeProvider time)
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
        finally { _one.Release(); }
    }
}
