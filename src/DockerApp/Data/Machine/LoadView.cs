namespace DockerApp.Machine;

/// <summary>
/// One container's load as the page shows it. <see cref="Cpu"/> is as the Docker command line shows it (100 is one whole core); the rates are bytes per second between the last two looks; <see cref="CpuMinutes"/> is one average
/// per minute of the last ten minutes, the oldest first (the small chart).
/// </summary>
public sealed record ContainerLoad(string Name, double Cpu, long MemUsed, long MemLimit, double NetIn, double NetOut, double DiskRead, double DiskWrite, IReadOnlyList<double> CpuMinutes);

/// <summary>The machine's own numbers, from Docker: its cores, its memory and the disk Docker lives on.</summary>
public sealed record HostLoad(int Cpus, long MemTotal, long DiskTotal, long DiskFree)
{
    public double DiskPercent => DiskTotal > 0 ? 100.0 * (DiskTotal - DiskFree) / DiskTotal : 0;
}

/// <summary>
/// The last look at the load (kept in memory by <see cref="LoadSnapshot"/>). <see cref="Error"/> is a fixed code when the last look failed; the numbers are then the last good ones, with their own time.
/// </summary>
public sealed record LoadView(string? Error, DateTimeOffset? At, HostLoad? Host, IReadOnlyDictionary<string, ContainerLoad> Containers, IReadOnlyDictionary<LoadSeries, SeriesView>? History = null,
    IReadOnlyList<double>? CpuRecent = null, IReadOnlyList<double>? MemRecent = null)
{
    public static readonly LoadView NotRead = new("not_read", null, null, new Dictionary<string, ContainerLoad>());

    public ContainerLoad? Of(string name) => Containers.GetValueOrDefault(name);

    /// <summary>The sum of the named containers: what a stack takes (a name that has no load, because it is stopped, adds nothing).</summary>
    public ContainerLoad Sum(string name, IEnumerable<string> names)
    {
        var found = names.Select(Of).OfType<ContainerLoad>().ToList();
        var minutes = Enumerable.Range(0, LoadMath.Minutes).Select(i => found.Sum(c => c.CpuMinutes.Count > i ? c.CpuMinutes[i] : 0)).ToList();
        return new ContainerLoad(name, found.Sum(c => c.Cpu), found.Sum(c => c.MemUsed), found.Sum(c => c.MemLimit), found.Sum(c => c.NetIn), found.Sum(c => c.NetOut), found.Sum(c => c.DiskRead), found.Sum(c => c.DiskWrite), minutes);
    }

    /// <summary>CPU of the whole machine in per cent: what the containers take of all its cores.</summary>
    public double MachineCpu => Host is { Cpus: > 0 } h ? Math.Min(100, Containers.Values.Sum(c => c.Cpu) / h.Cpus) : 0;
}
