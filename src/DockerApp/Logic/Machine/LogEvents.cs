using System.Text.Json;
using System.Text.Json.Serialization;

namespace DockerApp.Machine;

/// <summary>One log line as the live stream sends it: the event <c>log</c> with this record as JSON (base decision 447: <c>{"t":"&lt;ISO UTC&gt;","text":"...","level":"info|warn|error"}</c>).</summary>
public sealed record LogEvent([property: JsonPropertyName("t")] string T, [property: JsonPropertyName("text")] string Text, [property: JsonPropertyName("level")] string Level);

/// <summary>What a log line is called on the wire and in a file: its level and its JSON (pure).</summary>
public static class LogEvents
{
    public const string EventName = "log";

    /// <summary>The level of a line: the error stream is an error; else a word of the line says it ("ERROR", "level=warn"); else info. A plain word in a request line ("/errors") is no level.</summary>
    public static string Level(LogLine l)
    {
        var t = l.Text;
        if (l.Err || t.Contains("ERROR", StringComparison.Ordinal) || t.Contains("FATAL", StringComparison.Ordinal) || t.Contains("FEHLER", StringComparison.Ordinal) || t.Contains("PANIC", StringComparison.Ordinal)
            || t.Contains("level=error", StringComparison.OrdinalIgnoreCase) || t.Contains("[error]", StringComparison.OrdinalIgnoreCase) || t.Contains("[err]", StringComparison.OrdinalIgnoreCase)) return "error";
        if (t.Contains("WARN", StringComparison.Ordinal) || t.Contains("level=warn", StringComparison.OrdinalIgnoreCase) || t.Contains("[warn", StringComparison.OrdinalIgnoreCase)) return "warn";
        return "info";
    }

    /// <summary>The data of the event <c>log</c> for one line. JSON escapes every character that could end the SSE line or start markup, so the script only ever sets it as text (SEC-05).</summary>
    public static string Json(LogLine l) => JsonSerializer.Serialize(new LogEvent(l.Time, l.Text, Level(l)));

    /// <summary>A line of the downloaded file: the time Docker wrote, a space, the text (the level is in the text or the stream; the file is for people and for grep).</summary>
    public static string FileLine(LogLine l) => (l.Time.Length == 0 ? "" : l.Time + " ") + (l.Err ? "[stderr] " : "") + l.Text;
}
