namespace DockerApp.Stacks;

/// <summary>
/// A file shown as text with its secrets as dots, and the way back (PURE): a line that still has its dots gets its secret again byte for byte. A line that has dots but is no longer the one that was shown keeps the secret when what stands in front of
/// the dots is the same (another comment behind it, another indent); otherwise nothing is saved and the line is named.
/// </summary>
public static class TextDots
{
    public const string Dots = "••••";

    private static IEnumerable<string> Secrets(string text) => SecretMask.ComposeSecretValues(text).Where(v => v.Length >= 3).OrderByDescending(v => v.Length);

    private static string Hidden(string line, IReadOnlyList<string> secrets)
    {
        foreach (var secret in secrets) line = line.Replace(secret, Dots, StringComparison.Ordinal);
        return line;
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    public static string Hide(string text)
    {
        var secrets = Secrets(text).ToList();
        var eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return string.Join(eol, Lines(text).Select(l => Hidden(l, secrets)));
    }

    /// <summary>The submitted text with the secrets of <paramref name="basis"/> back; <c>Line</c> (1-based) names the first line whose dots belong to no value.</summary>
    public static (string? Text, int Line) Restore(string basis, string typed)
    {
        var secrets = Secrets(basis).ToList();
        var shown = Lines(basis).Select(l => (Line: l, Masked: Hidden(l, secrets).TrimEnd())).Where(l => l.Masked.Contains(Dots, StringComparison.Ordinal)).ToList();
        var lines = Lines(typed);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!line.Contains(Dots, StringComparison.Ordinal)) continue;
            var at = shown.FindIndex(s => s.Masked == line.TrimEnd());
            if (at >= 0) { lines[i] = shown[at].Line; shown.RemoveAt(at); continue; }
            var head = line[..line.IndexOf(Dots, StringComparison.Ordinal)].Trim().Trim('"', '\'');
            at = head.Length == 0 ? -1 : shown.FindIndex(s => s.Masked[..s.Masked.IndexOf(Dots, StringComparison.Ordinal)].Trim().Trim('"', '\'') == head);
            if (at < 0) return (null, i + 1);
            var secret = secrets.First(v => shown[at].Line.Contains(v, StringComparison.Ordinal));
            var start = line.IndexOf(Dots, StringComparison.Ordinal);
            lines[i] = line[..start] + secret + line[(start + Dots.Length)..];
            shown.RemoveAt(at);
            if (lines[i].Contains(Dots, StringComparison.Ordinal)) return (null, i + 1);
        }
        var eol = basis.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return (string.Join(eol, lines), 0);
    }
}
