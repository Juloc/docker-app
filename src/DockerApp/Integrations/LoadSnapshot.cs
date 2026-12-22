using Base.Web;
using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>
/// The last look at the load, the ten minutes before it (DECISIONS 35) and the day before it (one value per minute, <see cref="LoadHistory"/>). Docker gives counters; two looks make rates, and one average per minute of the CPU is kept for the small chart. Everything is in memory: a restart of the app
/// empties the history. A page <see cref="Touch"/>es it, and the worker (<see cref="LoadWatcher"/>) looks every 5 seconds while somebody has looked in the last ten minutes, every minute otherwise.
/// </summary>
public sealed class LoadSnapshot(DockerAccess docker, TimeProvider time, LiveHub hub)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(LoadMath.Minutes + 1);

    private volatile LoadView _current = LoadView.NotRead;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<string, List<(DateTimeOffset At, double Cpu)>> _history = [];
    private readonly LoadHistory _day = new();               // the last 24 hours, one value per minute; in memory only: a restart of the app empties it (docs/V1-BUILD.md)
    private RawLook? _before;
    private long _touched;                                  // ticks of the last page that asked (0: never)

    public LoadView Current => _current;

    /// <summary>A page that shows the load says so: the worker then looks every 5 seconds.</summary>
    public void Touch()
    {
        var wasWatched = Watched;
        Interlocked.Exchange(ref _touched, time.GetUtcNow().UtcTicks);
        if (!wasWatched) { try { _wake.Release(); } catch (SemaphoreFullException) { } }                   // the first look after a quiet time: the worker looks now, not at the end of its minute
    }

    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>The worker's wait: ends after <paramref name="span"/>, or at once when a page starts watching.</summary>
    public async Task WaitAsync(TimeSpan span, CancellationToken ct) => await _wake.WaitAsync(span, ct);

    /// <summary>Whether a page asked within the last ten minutes.</summary>
    public bool Watched => Interlocked.Read(ref _touched) is var t and > 0 && time.GetUtcNow().UtcTicks - t < TimeSpan.FromMinutes(10).Ticks;

    public async Task RefreshAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var answer = await docker.LoadAsync(ct);
            var now = time.GetUtcNow();
            if (!answer.Ok) { _current = _current with { Error = answer.Code }; return; }
            var look = new RawLook(now, answer.Value!.Host, answer.Value.Containers);
            _current = Make(look);
            _before = look;
        }
        finally
        {
            _one.Release();
            LiveNames.MachineChanged(hub);
        }
    }

    /// <summary>The view after a look: the history gets the new CPU values and loses what is older than the window and what no longer runs.</summary>
    private LoadView Make(RawLook look)
    {
        var seconds = _before is null ? 0 : (look.At - _before.At).TotalSeconds;
        var before = _before?.Containers.ToDictionary(c => c.Name) ?? [];
        var containers = new Dictionary<string, ContainerLoad>();
        foreach (var gone in _history.Keys.Where(k => look.Containers.All(c => c.Name != k)).ToList()) _history.Remove(gone);
        foreach (var raw in look.Containers)
        {
            if (!_history.TryGetValue(raw.Name, out var samples)) _history[raw.Name] = samples = [];
            samples.Add((look.At, raw.CpuTenths / 10.0));
            samples.RemoveAll(s => look.At - s.At > Window);
            containers[raw.Name] = LoadMath.Make(raw, before.GetValueOrDefault(raw.Name), seconds, LoadMath.AverageMinutes(samples, look.At));
        }
        var view = new LoadView(null, look.At, look.Host, containers);
        _day.Add(look.At, view.MachineCpu, containers.Values.Sum(c => c.MemUsed), containers.Values.Sum(c => c.DiskRead + c.DiskWrite), containers.Values.Sum(c => c.NetIn + c.NetOut));
        return view with { History = _day.Views(look.At), CpuRecent = _day.Recent(LoadSeries.Cpu, look.At, LoadMath.Minutes), MemRecent = _day.Recent(LoadSeries.Memory, look.At, LoadMath.Minutes) };
    }
}
