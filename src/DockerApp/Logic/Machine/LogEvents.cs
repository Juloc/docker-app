namespace DockerApp.Machine;

/// <summary>What a log line is called on the wire and in a file: its level and its file line (pure).</summary>
public static class LogEvents
{
    /// <summary>The level of a line: the error stream is an error; else a word of the line says it ("ERROR", "level=warn"); else info. A plain word in a request line ("/errors") is no level.</summary>
    public static string Level(LogLine l)
    {
        var t = l.Text;
        if (l.Err || t.Contains("ERROR", StringComparison.Ordinal) || t.Contains("FATAL", StringComparison.Ordinal) || t.Contains("FEHLER", StringComparison.Ordinal) || t.Contains("PANIC", StringComparison.Ordinal)
            || t.Contains("level=error", StringComparison.OrdinalIgnoreCase) || t.Contains("[error]", StringComparison.OrdinalIgnoreCase) || t.Contains("[err]", StringComparison.OrdinalIgnoreCase)) return "error";
        if (t.Contains("WARN", StringComparison.Ordinal) || t.Contains("level=warn", StringComparison.OrdinalIgnoreCase) || t.Contains("[warn", StringComparison.OrdinalIgnoreCase)) return "warn";
        return "info";
    }

    /// <summary>A line of the downloaded file: the time Docker wrote, a space, the text (the level is in the text or the stream; the file is for people and for grep).</summary>
    public static string FileLine(LogLine l) => (l.Time.Length == 0 ? "" : l.Time + " ") + (l.Err ? "[stderr] " : "") + l.Text;
}
