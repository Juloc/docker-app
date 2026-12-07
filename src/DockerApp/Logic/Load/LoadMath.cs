namespace DockerApp.Machine;

/// <summary>What Docker says of one container's load: CPU in tenths of a per cent of one core, memory and the counters (which only grow).</summary>
public sealed record RawLoad(string Name, long CpuTenths, long MemUsed, long MemLimit, long NetRx, long NetTx, long IoRead, long IoWrite);

/// <summary>One look: the machine's numbers and every container's raw load, and the moment it was made.</summary>
public sealed record RawLook(DateTimeOffset At, HostLoad Host, IReadOnlyList<RawLoad> Containers);

/// <summary>
/// The load, as pure functions (no socket, no clock): two looks into rates, and the samples of ten minutes into one average per minute. A counter that went back (a container
/// that was restarted) is a rate of nothing, never a negative one.
/// </summary>
public static class LoadMath
{
    public const int Minutes = 10;

    /// <summary>Bytes per second between two counter values; nothing when the time is not positive or the counter went back.</summary>
    public static double Rate(long before, long after, double seconds) => seconds <= 0 || after < before ? 0 : (after - before) / seconds;

    /// <summary>One container's load: its CPU now, and the rates against the look before (none yet: zero).</summary>
    public static ContainerLoad Make(RawLoad now, RawLoad? before, double seconds, IReadOnlyList<double> minutes) =>
        new(now.Name, now.CpuTenths / 10.0, now.MemUsed, now.MemLimit,
            before is null ? 0 : Rate(before.NetRx, now.NetRx, seconds), before is null ? 0 : Rate(before.NetTx, now.NetTx, seconds),
            before is null ? 0 : Rate(before.IoRead, now.IoRead, seconds), before is null ? 0 : Rate(before.IoWrite, now.IoWrite, seconds), minutes);

    /// <summary>
    /// An average per minute of the last <see cref="Minutes"/> minutes, the oldest first and the minute that is running now last. A minute without a sample is zero. Samples older than the window are ignored.
    /// </summary>
    public static IReadOnlyList<double> AverageMinutes(IReadOnlyList<(DateTimeOffset At, double Cpu)> samples, DateTimeOffset now)
    {
        var sum = new double[Minutes];
        var count = new int[Minutes];
        foreach (var (at, cpu) in samples)
        {
            var back = (int)Math.Floor((now - at).TotalMinutes);
            if (back < 0 || back >= Minutes) continue;
            sum[Minutes - 1 - back] += cpu;
            count[Minutes - 1 - back]++;
        }
        return [.. sum.Select((s, i) => count[i] == 0 ? 0 : s / count[i])];
    }
}
