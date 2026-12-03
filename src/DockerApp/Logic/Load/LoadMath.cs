using System.Text.Json;

namespace DockerApp.Machine;

/// <summary>What the filter says of one container's load: CPU in tenths of a per cent of one core, memory and the counters (which only grow).</summary>
public sealed record RawLoad(string Name, long CpuTenths, long MemUsed, long MemLimit, long NetRx, long NetTx, long IoRead, long IoWrite);

/// <summary>One look: the machine's numbers and every container's raw load, and the moment it was made.</summary>
public sealed record RawLook(DateTimeOffset At, HostLoad Host, IReadOnlyList<RawLoad> Containers);

/// <summary>
/// The load, as pure functions (no socket, no clock): the filter's answer into raw numbers, two looks into rates, and the samples of ten minutes into one average per minute. A counter that went back (a container
/// that was restarted) is a rate of nothing, never a negative one.
/// </summary>
public static class LoadMath
{
    public const int Minutes = 10;

    /// <summary>The filter's answer to <c>stats</c>; null when it is not one. A field of the wrong kind counts as zero.</summary>
    public static RawLook? Parse(FilterAnswer answer, DateTimeOffset now)
    {
        if (!answer.Ok || answer.Data.ValueKind != JsonValueKind.Object) return null;
        var host = answer.Data.TryGetProperty("host", out var h) ? h : default;
        var rows = new List<RawLoad>();
        if (answer.Data.TryGetProperty("containers", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var c in list.EnumerateArray())
                if (Text(c, "name") is { } name)
                    rows.Add(new RawLoad(name, Number(c, "cpu_tenths"), Number(c, "mem_used"), Number(c, "mem_limit"), Number(c, "net_rx"), Number(c, "net_tx"), Number(c, "io_read"), Number(c, "io_write")));
        return new RawLook(now, new HostLoad((int)Math.Clamp(Number(host, "cpus"), 0, 4096), Number(host, "mem_total"), Number(host, "disk_total"), Number(host, "disk_free")), rows);
    }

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

    private static string? Text(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    private static long Number(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n) && n >= 0 ? n : 0;
}
