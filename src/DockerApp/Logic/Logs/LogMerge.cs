using DockerApp.Machine;

namespace DockerApp;

/// <summary>
/// Several containers' logs as one (decision 90): the lines of each are put in the order of the time Docker wrote them (equal times keep the container's order by name, then the order in its own log), each line starts with
/// "name │ " so a reader sees where it came from, and only the newest <see cref="Max"/> stay. Pure: no socket, no clock.
/// </summary>
public static class LogMerge
{
    public const int Max = 300, MaxContainers = 8;
    public const string Bar = " │ ";

    public static List<LogLine> Merge(IEnumerable<(string Name, IReadOnlyList<LogLine> Lines)> logs)
    {
        var all = new List<(string Time, string Name, int Index, LogLine Line)>();
        foreach (var (name, lines) in logs)
            for (var i = 0; i < lines.Count; i++) all.Add((lines[i].Time, name, i, lines[i] with { Text = name + Bar + lines[i].Text }));
        all.Sort(static (a, b) => { var t = string.CompareOrdinal(a.Time, b.Time); if (t != 0) return t; var n = string.CompareOrdinal(a.Name, b.Name); return n != 0 ? n : a.Index.CompareTo(b.Index); });
        return [.. all.Skip(Math.Max(0, all.Count - Max)).Select(a => a.Line)];
    }

    /// <summary>The names of the query (<c>?c=a&amp;c=b</c> arrives as "a,b"): plain names only, each once, in the order given, at most <see cref="MaxContainers"/>.</summary>
    public static List<string> Names(string? query) =>
        [.. (query ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(EngineNames.IsPlain).Distinct(StringComparer.Ordinal).Take(MaxContainers)];
}
