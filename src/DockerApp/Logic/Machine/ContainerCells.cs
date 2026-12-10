namespace DockerApp.Machine;

/// <summary>The small rules behind the cells of the containers list (pure: no clock of its own, no socket).</summary>
public static class ContainerCells
{
    /// <summary>How long a container has run, as a text key of the <c>uptime.*</c> family and a number: the biggest unit that is at least one (seconds under a minute). Null when it does not run or has no start.</summary>
    public static (string Key, long N)? Uptime(bool running, DateTimeOffset? startedAt, DateTimeOffset now)
    {
        if (!running || startedAt is not { } at) return null;
        var span = now - at;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return span.TotalDays >= 1 ? ("uptime.d", (long)span.TotalDays) : span.TotalHours >= 1 ? ("uptime.h", (long)span.TotalHours) : span.TotalMinutes >= 1 ? ("uptime.m", (long)span.TotalMinutes) : ("uptime.s", (long)span.TotalSeconds);
    }

    /// <summary>A byte count scaled for a narrow cell: the value and its unit (<c>B</c>, <c>kB</c>, <c>MB</c>, <c>GB</c>, 1024 steps); the page writes the number in the person's language.</summary>
    public static (double Value, string Unit) Scale(double bytes)
    {
        if (bytes < 0) bytes = 0;
        const double k = 1024;
        return bytes >= k * k * k ? (bytes / (k * k * k), "GB") : bytes >= k * k ? (bytes / (k * k), "MB") : bytes >= k ? (bytes / k, "kB") : (bytes, "B");
    }

    /// <summary>The published host ports, each once (a port that is published on IPv4 and IPv6 is one port): the TCP ones first (only they can be opened in a browser), the lowest first.</summary>
    public static IReadOnlyList<PortMap> Published(IReadOnlyList<PortMap>? ports) =>
        ports is null ? [] : [.. ports.Where(p => p.HostPort > 0).DistinctBy(p => (p.HostPort, p.Proto)).OrderBy(p => p.Proto == "tcp" ? 0 : 1).ThenBy(p => p.HostPort)];

    /// <summary>The memory limit of a container: what the engine's own limit says, or none (0 means the container may take the whole machine).</summary>
    public static bool HasMemoryLimit(ContainerRow c) => c.MemLimit > 0;
}
