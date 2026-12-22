namespace DockerApp.Machine;

/// <summary>The four series of the load that the overview keeps for a day.</summary>
public enum LoadSeries { Cpu, Memory, DiskIo, Network }

/// <summary>
/// One series as the page shows it: the last value, the lowest, the average and the highest of the day, and the bars (one value per bar, the oldest first, -1 where nothing was looked at). The units are per cent (CPU), bytes (memory)
/// and bytes per second (disk, network).
/// </summary>
public sealed record SeriesView(double Last, double Min, double Avg, double Max, IReadOnlyList<double> Bars, int Samples);

/// <summary>
/// The last 24 hours of the machine's load, one value per minute and series (1440 points): a ring in MEMORY that a restart of the app empties (nothing is written anywhere, as with the ten minutes of a container, DECISIONS 35). A look
/// within the same minute is averaged into that minute. Pure: the caller hands in the clock's value and the numbers, and calls it from one place at a time (the load snapshot holds its lock).
/// </summary>
public sealed class LoadHistory
{
    public const int Capacity = 1440, BarCount = 48, SeriesCount = 4;

    private readonly (long Minute, double[] Values, int Count)[] _ring = new (long, double[], int)[Capacity];
    private int _next, _used;

    private static long MinuteOf(DateTimeOffset at) => at.UtcTicks / TimeSpan.TicksPerMinute;

    /// <summary>Adds one look: processor in per cent, memory in bytes, disk and network in bytes per second.</summary>
    public void Add(DateTimeOffset at, double cpu, double memory, double disk, double network)
    {
        var minute = MinuteOf(at);
        double[] values = [cpu, memory, disk, network];
        if (_used > 0)
        {
            var last = (_next - 1 + Capacity) % Capacity;
            if (_ring[last].Minute == minute)
            {
                var (m, old, n) = _ring[last];
                for (var i = 0; i < SeriesCount; i++) old[i] = (old[i] * n + values[i]) / (n + 1);
                _ring[last] = (m, old, n + 1);
                return;
            }
            if (minute < _ring[last].Minute) return;                    // a clock that went back: nothing to add
        }
        _ring[_next] = (minute, values, 1);
        _next = (_next + 1) % Capacity;
        _used = Math.Min(_used + 1, Capacity);
    }

    /// <summary>The series as the page shows it, for the 24 hours that end at <paramref name="now"/>; null when nothing was looked at in them.</summary>
    public SeriesView? View(LoadSeries series, DateTimeOffset now)
    {
        var end = MinuteOf(now);
        var first = end - Capacity + 1;
        var sum = new double[BarCount];
        var count = new int[BarCount];
        double min = double.MaxValue, max = double.MinValue, total = 0, last = 0;
        long lastMinute = long.MinValue;
        var samples = 0;
        for (var k = 0; k < _used; k++)
        {
            var (minute, values, _) = _ring[(_next - _used + k + Capacity) % Capacity];
            if (minute < first || minute > end) continue;
            var v = values[(int)series];
            var bin = (int)((minute - first) * BarCount / Capacity);
            sum[bin] += v; count[bin]++;
            min = Math.Min(min, v); max = Math.Max(max, v); total += v; samples++;
            if (minute >= lastMinute) { lastMinute = minute; last = v; }
        }
        if (samples == 0) return null;
        return new SeriesView(last, min, total / samples, max, [.. Enumerable.Range(0, BarCount).Select(i => count[i] == 0 ? -1 : sum[i] / count[i])], samples);
    }

    /// <summary>One value per minute of the last <paramref name="minutes"/>, the oldest first; a minute nobody looked in is left out.</summary>
    public IReadOnlyList<double> Recent(LoadSeries series, DateTimeOffset now, int minutes)
    {
        var end = MinuteOf(now);
        var values = new List<double>(minutes);
        for (var k = 0; k < _used; k++)
        {
            var (minute, v, _) = _ring[(_next - _used + k + Capacity) % Capacity];
            if (minute > end - minutes && minute <= end) values.Add(v[(int)series]);
        }
        return values;
    }

    /// <summary>Every series that has a value.</summary>
    public IReadOnlyDictionary<LoadSeries, SeriesView> Views(DateTimeOffset now)
    {
        var all = new Dictionary<LoadSeries, SeriesView>();
        foreach (var s in Enum.GetValues<LoadSeries>())
            if (View(s, now) is { } v) all[s] = v;
        return all;
    }
}
